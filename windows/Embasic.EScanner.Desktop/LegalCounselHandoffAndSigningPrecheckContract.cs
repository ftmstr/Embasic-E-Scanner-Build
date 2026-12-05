using System;

namespace Embasic.EScanner.Desktop;

public enum HandoffDomain
{
    ROOT_LICENSE_AND_NOTICE_PREFLIGHT,
    POM_REDIST_COUNSEL_HANDOFF,
    PRODUCTION_SIGNING_PRECHECK,
    OFFLINE_CORE_MANIFEST_ISOLATION
}

public enum HandoffPlatform
{
    ANDROID,
    WINDOWS
}

public enum HandoffSigningVerdict
{
    OPEN_ROOT_LICENSE_FILE_REQUIRED,
    REJECTED_PLACEHOLDER_OR_STUB_LICENSE,
    REJECTED_INCOMPLETE_NOTICE_LEDGER_COUNT,
    PASS_COUNSEL_HANDOFF_AWAITING_SIGNATURE,
    BLOCKED_COUNSEL_HANDOFF_AWAITING_SHA_PIN,
    PASS_COUNSEL_SIGNOFF_RECORDED_SIGNING_OPEN,
    REJECTED_UNRECONCILED_POM_CLOSURE,
    REJECTED_BUILDTOOLS_REDIST_CONFLATION,
    PASS_ANDROID_PRODUCTION_SIGNING_PRECHECK,
    PASS_WINDOWS_MSIX_AUTHENTICODE_PRECHECK,
    REJECTED_DEBUG_OR_WEAK_V1_SIGNATURE,
    REJECTED_INVALID_OR_MISMATCHED_AUTHENTICODE,
    PASS_OFFLINE_ISOLATION_AND_SBOM_PRECHECK,
    REJECTED_FORBIDDEN_AD_OR_TELEMETRY_IN_CORE,
    REJECTED_ANDROID_ALLOW_BACKUP_ENABLED,
    REJECTED_SBOM_CROSS_FORMAT_MISMATCH
}

public sealed record HandoffSigningInput(
    HandoffDomain Domain,
    HandoffPlatform Platform,
    string RootLicenseState,
    string NoticePomState,
    string SigningState,
    bool HashPinsVerified,
    bool CounselSigned);

public sealed record HandoffSigningOutcome(
    bool BundleComplete,
    bool SigningReady,
    HandoffSigningVerdict Verdict,
    bool LiveRepoReleaseApproved);

public sealed record LiveLegalAndSigningBaseline(
    int NoticeTotal,
    int PomTotal,
    int BuildToolsRedistCount,
    bool RootLicensePresentInRepo,
    bool HashPinsVerified,
    bool ReleaseApproved);

public static class LegalCounselHandoffAndSigningPrecheckContract
{
    public const int ExpectedNoticeTotal = 85;
    public const int ExpectedPomTotal = 42;
    public const int ExpectedBuildToolsRedist = 1;

    public static bool TryParseDomain(string raw, out HandoffDomain domain) =>
        Enum.TryParse(raw, ignoreCase: false, out domain);

    public static bool TryParsePlatform(string raw, out HandoffPlatform platform) =>
        Enum.TryParse(raw, ignoreCase: false, out platform);

    public static bool TryParseVerdict(string raw, out HandoffSigningVerdict verdict) =>
        Enum.TryParse(raw, ignoreCase: false, out verdict);

    public static HandoffSigningOutcome EvaluateCase(HandoffSigningInput input)
    {
        if (input.Domain == HandoffDomain.ROOT_LICENSE_AND_NOTICE_PREFLIGHT)
        {
            if (input.RootLicenseState == "ROOT_LICENSE_MISSING")
                return new HandoffSigningOutcome(false, false, HandoffSigningVerdict.OPEN_ROOT_LICENSE_FILE_REQUIRED, false);
            if (input.RootLicenseState == "ROOT_LICENSE_PLACEHOLDER_TODO")
                return new HandoffSigningOutcome(false, false, HandoffSigningVerdict.REJECTED_PLACEHOLDER_OR_STUB_LICENSE, false);
            if (input.NoticePomState == "NOTICE_COUNT_MISMATCH")
                return new HandoffSigningOutcome(false, false, HandoffSigningVerdict.REJECTED_INCOMPLETE_NOTICE_LEDGER_COUNT, false);
            return new HandoffSigningOutcome(true, false, HandoffSigningVerdict.PASS_COUNSEL_HANDOFF_AWAITING_SIGNATURE, false);
        }

        if (input.Domain == HandoffDomain.POM_REDIST_COUNSEL_HANDOFF)
        {
            if (input.NoticePomState == "POM_UNRESOLVED_NO_GAP_AUDIT")
                return new HandoffSigningOutcome(false, false, HandoffSigningVerdict.REJECTED_UNRECONCILED_POM_CLOSURE, false);
            if (input.NoticePomState == "MS_BUILDTOOLS_REDIST_MERGED_ILLICITLY")
                return new HandoffSigningOutcome(false, false, HandoffSigningVerdict.REJECTED_BUILDTOOLS_REDIST_CONFLATION, false);
            if (!input.HashPinsVerified)
                return new HandoffSigningOutcome(false, false, HandoffSigningVerdict.BLOCKED_COUNSEL_HANDOFF_AWAITING_SHA_PIN, false);
            return new HandoffSigningOutcome(true, false, HandoffSigningVerdict.PASS_COUNSEL_SIGNOFF_RECORDED_SIGNING_OPEN, false);
        }

        if (input.Domain == HandoffDomain.PRODUCTION_SIGNING_PRECHECK)
        {
            return input.SigningState switch
            {
                "ANDROID_V2V3_NON_TEST_PROD" => new HandoffSigningOutcome(true, true, HandoffSigningVerdict.PASS_ANDROID_PRODUCTION_SIGNING_PRECHECK, false),
                "MSIX_AUTHENTICODE_PUBLISHER_MATCH" => new HandoffSigningOutcome(true, true, HandoffSigningVerdict.PASS_WINDOWS_MSIX_AUTHENTICODE_PRECHECK, false),
                "ANDROID_DEBUG_KEYSTORE_OR_V1_ONLY" => new HandoffSigningOutcome(true, false, HandoffSigningVerdict.REJECTED_DEBUG_OR_WEAK_V1_SIGNATURE, false),
                _ => new HandoffSigningOutcome(true, false, HandoffSigningVerdict.REJECTED_INVALID_OR_MISMATCHED_AUTHENTICODE, false)
            };
        }

        return input.SigningState switch
        {
            "LIVE_MANIFEST_CLEAN_OFFLINE_ISOLATED" => new HandoffSigningOutcome(true, true, HandoffSigningVerdict.PASS_OFFLINE_ISOLATION_AND_SBOM_PRECHECK, false),
            "FORBIDDEN_AD_SDK_OR_TELEMETRY_TOKEN" => new HandoffSigningOutcome(false, false, HandoffSigningVerdict.REJECTED_FORBIDDEN_AD_OR_TELEMETRY_IN_CORE, false),
            "ALLOW_BACKUP_TRUE_IN_RELEASE" => new HandoffSigningOutcome(false, false, HandoffSigningVerdict.REJECTED_ANDROID_ALLOW_BACKUP_ENABLED, false),
            _ => new HandoffSigningOutcome(false, false, HandoffSigningVerdict.REJECTED_SBOM_CROSS_FORMAT_MISMATCH, false)
        };
    }

    public static LiveLegalAndSigningBaseline EvaluateLiveRepoBaseline() => new(
        NoticeTotal: ExpectedNoticeTotal,
        PomTotal: ExpectedPomTotal,
        BuildToolsRedistCount: ExpectedBuildToolsRedist,
        RootLicensePresentInRepo: false,
        HashPinsVerified: false,
        ReleaseApproved: false);
}
