using System;
using System.Collections.Generic;
using System.Linq;

namespace Embasic.EScanner.Desktop;

public enum PackagerDomain
{
    PREFLIGHT_CHECKLIST,
    EVIDENCE_PACKAGER_MANIFEST,
    FAILURE_LOG_SCHEMA,
    RELEASE_CLOSURE_HANDOFF
}

public enum PackagerVerdict
{
    PASS_ANDROID_PREFLIGHT_READY,
    PASS_WINDOWS_PREFLIGHT_READY,
    REJECTED_PREFLIGHT_PREREQUISITE_MISSING,
    REJECTED_EMULATOR_OR_VM_ENVIRONMENT,
    PASS_10_PROBE_BUNDLE_SEALED,
    REJECTED_INCOMPLETE_10_PROBE_BUNDLE,
    REJECTED_BUNDLE_MANIFEST_SHA_MISMATCH,
    OPEN_SANDBOX_DRY_RUN_ONLY,
    PASS_FAILURE_LOG_CAPTURED_FAIL_CLOSED,
    REJECTED_UNSANITIZED_FAILURE_LOG_SECRET,
    REJECTED_MALFORMED_FAILURE_LOG_SCHEMA,
    PASS_HARDWARE_EVIDENCE_READY_COUNSEL_PENDING,
    PASS_HARDWARE_EVIDENCE_READY_SIGNING_PENDING,
    REJECTED_NON_MONOTONIC_PROBE_CLOCK,
    REJECTED_STALE_HEAD_COMMIT_EVIDENCE
}

public sealed record PackagerCaseInput(
    PackagerDomain Domain,
    DevicePlatform Platform,
    int ProbesCollected,
    string PreflightFlags,
    string FailureSeverity,
    bool ManifestShaOk,
    bool EmulatorDetected);

public sealed record PackagerCaseOutcome(
    bool Admitted,
    bool BundleReady,
    PackagerVerdict Verdict,
    bool ReleaseApproved);

public sealed record DryRunTemplateSummary(
    int SchemaVersion,
    int MandatoryProbeCount,
    int ProbesExecuted,
    bool PhysicalHardwareExecuted,
    int FailureSchemaSlots,
    bool ReleaseApproved);

public static class PhysicalDeviceEvidenceGeneratorContract
{
    public const int MandatoryProbeCount = 10;
    public const int AndroidProbeCount = 5;
    public const int WindowsProbeCount = 5;
    public const long MinFreeStorageMb = 2048L;
    public const int MinAndroidBatteryPct = 30;

    private static readonly string[] SecretPatterns =
    {
        "bearer ", "token=", "authorization:", "private_key", "ssn:"
    };

    public static bool TryParseDomain(string raw, out PackagerDomain domain) =>
        Enum.TryParse(raw, ignoreCase: false, out domain);

    public static bool TryParseVerdict(string raw, out PackagerVerdict verdict) =>
        Enum.TryParse(raw, ignoreCase: false, out verdict);

    public static bool ContainsSensitiveSecretToken(string logMessage)
    {
        string lower = (logMessage ?? string.Empty).ToLowerInvariant();
        return SecretPatterns.Any(p => lower.Contains(p, StringComparison.Ordinal));
    }

    public static PackagerCaseOutcome EvaluateCase(PackagerCaseInput input)
    {
        var flags = (input.PreflightFlags ?? string.Empty)
            .Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToHashSet(StringComparer.Ordinal);

        if (input.Domain == PackagerDomain.PREFLIGHT_CHECKLIST)
        {
            if (input.EmulatorDetected || flags.Contains("EMULATOR_FLAG"))
            {
                return new PackagerCaseOutcome(false, false, PackagerVerdict.REJECTED_EMULATOR_OR_VM_ENVIRONMENT, false);
            }
            if (input.Platform == DevicePlatform.ANDROID)
            {
                bool ok = flags.Contains("USB_DEBUG_OK") && flags.Contains("STORAGE_FREE_OK") && flags.Contains("BATTERY_OK");
                return ok
                    ? new PackagerCaseOutcome(true, true, PackagerVerdict.PASS_ANDROID_PREFLIGHT_READY, false)
                    : new PackagerCaseOutcome(false, false, PackagerVerdict.REJECTED_PREFLIGHT_PREREQUISITE_MISSING, false);
            }
            bool winOk = flags.Contains("WINUI3_OK") && flags.Contains("NTFS_FREE_OK") && flags.Contains("CERT_TRUST_OK");
            return winOk
                ? new PackagerCaseOutcome(true, true, PackagerVerdict.PASS_WINDOWS_PREFLIGHT_READY, false)
                : new PackagerCaseOutcome(false, false, PackagerVerdict.REJECTED_PREFLIGHT_PREREQUISITE_MISSING, false);
        }

        if (input.Domain == PackagerDomain.EVIDENCE_PACKAGER_MANIFEST)
        {
            if (input.ProbesCollected == 0 && flags.Contains("SANDBOX_TEMPLATE_ONLY"))
            {
                return new PackagerCaseOutcome(false, false, PackagerVerdict.OPEN_SANDBOX_DRY_RUN_ONLY, false);
            }
            if (!input.ManifestShaOk || flags.Contains("TAMPERED_BUNDLE_SHA"))
            {
                return new PackagerCaseOutcome(false, false, PackagerVerdict.REJECTED_BUNDLE_MANIFEST_SHA_MISMATCH, false);
            }
            if (input.ProbesCollected != MandatoryProbeCount || flags.Contains("MISSING_ONE_PROBE"))
            {
                return new PackagerCaseOutcome(false, false, PackagerVerdict.REJECTED_INCOMPLETE_10_PROBE_BUNDLE, false);
            }
            return new PackagerCaseOutcome(true, true, PackagerVerdict.PASS_10_PROBE_BUNDLE_SEALED, false);
        }

        if (input.Domain == PackagerDomain.FAILURE_LOG_SCHEMA)
        {
            if (input.FailureSeverity == "SECURITY_LEAK" || flags.Contains("PII_OR_SECRET_LEAK_IN_LOG"))
            {
                return new PackagerCaseOutcome(false, false, PackagerVerdict.REJECTED_UNSANITIZED_FAILURE_LOG_SECRET, false);
            }
            if (input.FailureSeverity == "MALFORMED_LOG" || flags.Contains("MISSING_STACK_DIGEST"))
            {
                return new PackagerCaseOutcome(false, false, PackagerVerdict.REJECTED_MALFORMED_FAILURE_LOG_SCHEMA, false);
            }
            return new PackagerCaseOutcome(true, false, PackagerVerdict.PASS_FAILURE_LOG_CAPTURED_FAIL_CLOSED, false);
        }

        if (flags.Contains("CLOCK_SKEW_IN_BUNDLE") || input.FailureSeverity == "TIMESTAMP_BACKWARD")
        {
            return new PackagerCaseOutcome(false, false, PackagerVerdict.REJECTED_NON_MONOTONIC_PROBE_CLOCK, false);
        }
        if (flags.Contains("REUSED_STALE_RUN_ID") || input.FailureSeverity == "STALE_COMMIT_SHA")
        {
            return new PackagerCaseOutcome(false, false, PackagerVerdict.REJECTED_STALE_HEAD_COMMIT_EVIDENCE, false);
        }
        return input.Platform == DevicePlatform.ANDROID
            ? new PackagerCaseOutcome(true, false, PackagerVerdict.PASS_HARDWARE_EVIDENCE_READY_COUNSEL_PENDING, false)
            : new PackagerCaseOutcome(true, false, PackagerVerdict.PASS_HARDWARE_EVIDENCE_READY_SIGNING_PENDING, false);
    }

    public static DryRunTemplateSummary BuildDryRunTemplateSummary() => new(
        SchemaVersion: 1,
        MandatoryProbeCount: Enum.GetValues(typeof(PhysicalProbeId)).Length,
        ProbesExecuted: 0,
        PhysicalHardwareExecuted: false,
        FailureSchemaSlots: Enum.GetValues(typeof(PhysicalProbeId)).Length,
        ReleaseApproved: false);
}
