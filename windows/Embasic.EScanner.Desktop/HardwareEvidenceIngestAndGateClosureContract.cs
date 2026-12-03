using System;
using System.Collections.Generic;
using System.Linq;

namespace Embasic.EScanner.Desktop;

public enum HardwareIngestDomain
{
    PROBE_MANIFEST_INGEST,
    TIMESTAMP_CONTINUITY,
    SECURITY_PII_SCRUB,
    ELEVEN_GATE_CLOSURE_ENGINE
}

public enum HardwareIngestVerdict
{
    PASS_10_PROBE_MANIFEST_INGESTED,
    REJECTED_INCOMPLETE_PROBE_SET,
    REJECTED_PROBE_DIGEST_OR_SYMLINK,
    OPEN_SANDBOX_0_OF_10_PROBES,
    PASS_MONOTONIC_TIMESTAMP_CONTINUITY,
    REJECTED_NON_MONOTONIC_CLOCK,
    REJECTED_STALE_COMMIT_PROVENANCE,
    REJECTED_EXCESSIVE_RUN_WINDOW_SKEW,
    PASS_LOG_PII_SECRET_SCRUB_CLEAN,
    REJECTED_SECRET_LEAK_IN_HARDWARE_LOG,
    REJECTED_UNREDACTED_PII_IN_HARDWARE_LOG,
    REJECTED_BOUNDED_LOG_SIZE_VIOLATION,
    OPEN_RELEASE_HARD_NO_GO_11_GATES,
    PARTIAL_CLOSURE_COUNSEL_AND_KEYS_OPEN,
    PARTIAL_CLOSURE_PRODUCTION_KEYS_OPEN,
    SYNTHETIC_CANDIDATE_11_OF_11_READY
}

public sealed record HardwareIngestCaseInput(
    HardwareIngestDomain Domain,
    int ProbesCollected,
    string DigestAndSymlinkState,
    string TimestampState,
    string LogSecurityState,
    string ExternalPillarsCsv);

public sealed record HardwareIngestCaseOutcome(
    bool Admitted,
    bool BundleSealed,
    int GatesClosedCount,
    HardwareIngestVerdict Verdict,
    bool LiveRepoReleaseApproved);

public sealed record HardwareLiveRepoBaseline(
    int MandatoryProbes,
    int ProbesCollected,
    int HardGateCount,
    int GatesClosedCount,
    bool HashPinsVerified,
    bool ReleaseApproved);

public static class HardwareEvidenceIngestAndGateClosureContract
{
    public const int MandatoryProbeCount = 10;
    public const int MandatoryHardGates = 11;
    public const long MaxRunWindowSeconds = 86_400L;
    public const int MaxProbeLogBytes = 2 * 1024 * 1024;

    private static readonly string[] SecretTokens =
    {
        "bearer ", "authorization:", "-----begin private key-----", "token=", "x-api-key:"
    };

    private static readonly string[] PiiTokens =
    {
        "ssid=", "device_serial=", "@gmail.com", "@outlook.com", "ssn:"
    };

    public static bool TryParseDomain(string raw, out HardwareIngestDomain domain) =>
        Enum.TryParse(raw, ignoreCase: false, out domain);

    public static bool TryParseVerdict(string raw, out HardwareIngestVerdict verdict) =>
        Enum.TryParse(raw, ignoreCase: false, out verdict);

    public static bool HasLogSecretOrPii(string message)
    {
        string lower = (message ?? string.Empty).ToLowerInvariant();
        return SecretTokens.Any(t => lower.Contains(t, StringComparison.Ordinal))
            || PiiTokens.Any(t => lower.Contains(t, StringComparison.Ordinal));
    }

    public static bool IsMonotonicEpochSequence(IReadOnlyList<long> epochsSeconds)
    {
        if (epochsSeconds is null || epochsSeconds.Count != MandatoryProbeCount)
        {
            return false;
        }
        for (int i = 1; i < epochsSeconds.Count; i++)
        {
            if (epochsSeconds[i] < epochsSeconds[i - 1])
            {
                return false;
            }
        }
        return (epochsSeconds[^1] - epochsSeconds[0]) <= MaxRunWindowSeconds;
    }

    public static HardwareIngestCaseOutcome EvaluateCase(HardwareIngestCaseInput input)
    {
        var pillars = (input.ExternalPillarsCsv ?? string.Empty)
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(static p => p != "NONE")
            .ToHashSet(StringComparer.Ordinal);

        if (input.Domain == HardwareIngestDomain.PROBE_MANIFEST_INGEST)
        {
            if (input.ProbesCollected == 0 && input.DigestAndSymlinkState == "SANDBOX_DRY_RUN_ONLY")
            {
                return new HardwareIngestCaseOutcome(false, false, 0, HardwareIngestVerdict.OPEN_SANDBOX_0_OF_10_PROBES, false);
            }
            if (input.DigestAndSymlinkState != "ALL_10_SHA256_REGULAR_FILES")
            {
                return input.DigestAndSymlinkState == "SYMLINK_OR_SHA256_MISMATCH"
                    ? new HardwareIngestCaseOutcome(false, false, 0, HardwareIngestVerdict.REJECTED_PROBE_DIGEST_OR_SYMLINK, false)
                    : new HardwareIngestCaseOutcome(false, false, 0, HardwareIngestVerdict.REJECTED_INCOMPLETE_PROBE_SET, false);
            }
            if (input.ProbesCollected != MandatoryProbeCount)
            {
                return new HardwareIngestCaseOutcome(false, false, 0, HardwareIngestVerdict.REJECTED_INCOMPLETE_PROBE_SET, false);
            }
            return new HardwareIngestCaseOutcome(true, true, 1, HardwareIngestVerdict.PASS_10_PROBE_MANIFEST_INGESTED, false);
        }

        if (input.Domain == HardwareIngestDomain.TIMESTAMP_CONTINUITY)
        {
            return input.TimestampState switch
            {
                "MONOTONIC_UTC_WITHIN_30M" => new HardwareIngestCaseOutcome(true, true, 1, HardwareIngestVerdict.PASS_MONOTONIC_TIMESTAMP_CONTINUITY, false),
                "NON_MONOTONIC_BACKWARDS" => new HardwareIngestCaseOutcome(false, false, 0, HardwareIngestVerdict.REJECTED_NON_MONOTONIC_CLOCK, false),
                "STALE_HEAD_PRE_TUR060" => new HardwareIngestCaseOutcome(false, false, 0, HardwareIngestVerdict.REJECTED_STALE_COMMIT_PROVENANCE, false),
                _ => new HardwareIngestCaseOutcome(false, false, 0, HardwareIngestVerdict.REJECTED_EXCESSIVE_RUN_WINDOW_SKEW, false),
            };
        }

        if (input.Domain == HardwareIngestDomain.SECURITY_PII_SCRUB)
        {
            return input.LogSecurityState switch
            {
                "CLEAN_SANITIZED" => new HardwareIngestCaseOutcome(true, true, 1, HardwareIngestVerdict.PASS_LOG_PII_SECRET_SCRUB_CLEAN, false),
                "SECRET_BEARER_OR_PRIVKEY" => new HardwareIngestCaseOutcome(false, false, 0, HardwareIngestVerdict.REJECTED_SECRET_LEAK_IN_HARDWARE_LOG, false),
                "RAW_EMAIL_SERIAL_OR_SSID" => new HardwareIngestCaseOutcome(false, false, 0, HardwareIngestVerdict.REJECTED_UNREDACTED_PII_IN_HARDWARE_LOG, false),
                _ => new HardwareIngestCaseOutcome(false, false, 0, HardwareIngestVerdict.REJECTED_BOUNDED_LOG_SIZE_VIOLATION, false),
            };
        }

        bool hwOk = input.ProbesCollected == MandatoryProbeCount
            && input.DigestAndSymlinkState == "ALL_10_SHA256_REGULAR_FILES"
            && input.TimestampState == "MONOTONIC_UTC_WITHIN_30M"
            && input.LogSecurityState == "CLEAN_SANITIZED"
            && pillars.Contains("HW_10");
        bool shaPinOk = pillars.Contains("SHA_PIN");
        bool counselOk = pillars.Contains("COUNSEL");
        bool prodKeyOk = pillars.Contains("PROD_KEY");

        if (!hwOk || !shaPinOk)
        {
            return new HardwareIngestCaseOutcome(false, false, 0, HardwareIngestVerdict.OPEN_RELEASE_HARD_NO_GO_11_GATES, false);
        }
        if (!counselOk)
        {
            return new HardwareIngestCaseOutcome(true, true, 9, HardwareIngestVerdict.PARTIAL_CLOSURE_COUNSEL_AND_KEYS_OPEN, false);
        }
        if (!prodKeyOk)
        {
            return new HardwareIngestCaseOutcome(true, true, 10, HardwareIngestVerdict.PARTIAL_CLOSURE_PRODUCTION_KEYS_OPEN, false);
        }
        return new HardwareIngestCaseOutcome(true, true, MandatoryHardGates, HardwareIngestVerdict.SYNTHETIC_CANDIDATE_11_OF_11_READY, false);
    }

    public static HardwareLiveRepoBaseline EvaluateLiveRepoBaseline() =>
        new HardwareLiveRepoBaseline(
            MandatoryProbes: MandatoryProbeCount,
            ProbesCollected: 0,
            HardGateCount: MandatoryHardGates,
            GatesClosedCount: 0,
            HashPinsVerified: false,
            ReleaseApproved: false);
}
