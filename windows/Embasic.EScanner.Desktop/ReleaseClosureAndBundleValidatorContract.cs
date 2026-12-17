namespace Embasic.EScanner.Desktop;

internal enum ReleaseClosureDomain
{
    LEGAL_CLUSTER_TRIAGE,
    DEVICE_EVIDENCE_BUNDLE,
    SBOM_MANIFEST_ISOLATION,
    SIGNED_RELEASE_PRECHECK
}

internal enum ReleaseClosurePlatform
{
    ANDROID,
    WINDOWS,
    CROSS_PLATFORM
}

internal enum ReleaseClosureVerdict
{
    ACCEPTED_LEGAL_CLOSURE_COMPLETE,
    OPEN_HOSTED_SHA_OR_COUNSEL_PENDING,
    REJECTED_INCOMPLETE_NOTICE_OR_POM,
    REJECTED_BUILDTOOLS_REDIST_VIOLATION,
    ACCEPTED_HARDWARE_EVIDENCE_BUNDLE,
    REJECTED_EMULATOR_OR_SPOOF_DETECTED,
    REJECTED_TAMPERED_OR_INCOMPLETE_BUNDLE,
    ACCEPTED_SBOM_AND_OFFLINE_ISOLATION,
    REJECTED_OFFLINE_MANIFEST_PRIVACY_LEAK,
    REJECTED_UNHARDENED_RELEASE_MANIFEST,
    REJECTED_SBOM_PARITY_MISMATCH,
    ACCEPTED_SIGNED_PACKAGE_PRECHECK,
    REJECTED_TEST_OR_EXPIRED_SIGNING_CERT
}

internal readonly record struct BundleCaseInput(
    ReleaseClosureDomain Domain,
    ReleaseClosurePlatform Platform,
    int NoticeCount,
    int PomCount,
    bool RedistSeparate,
    bool HashPinsAndCounselComplete,
    int ProbeCount,
    string DeviceFingerprint,
    string ManifestToken,
    bool CertOk
);

internal readonly record struct BundleCaseResult(
    bool Admitted,
    ReleaseClosureVerdict Verdict,
    bool ReleaseApproved
);

/// <summary>
/// Clean-room REL-01 / REL-02 / REL-03 combined closure & hardware evidence bundle validator.
/// Verifies 85 NOTICE (1+13+47+24), 42 POM (12+5+25), BuildTools REDIST boundary,
/// anti-emulator hardware proof verification, dual CycloneDX+SPDX SBOM parity, and signing precheck.
/// </summary>
internal static class ReleaseClosureAndBundleValidatorContract
{
    internal const int ExpectedNoticeCount = 85;
    internal const int ExpectedPomCount = 42;
    internal const int ExpectedDeviceProbes = 10;

    private static readonly string[] EmulatorSpoofTokens =
    {
        "ranchu", "goldfish", "qemu", "sdk_gphone", "emulator", "vbox86", "generic_x86"
    };

    private static readonly string[] PrivacyLeakTokens =
    {
        "android.permission.internet", "ad_id", "gms.ads", "internetclient",
        "firebase-analytics", "microsoft.advertising"
    };

    internal static bool TryParseDomain(string wire, out ReleaseClosureDomain domain) =>
        Enum.TryParse(wire.Trim(), out domain);

    internal static bool TryParsePlatform(string wire, out ReleaseClosurePlatform platform) =>
        Enum.TryParse(wire.Trim(), out platform);

    internal static bool TryParseVerdict(string wire, out ReleaseClosureVerdict verdict) =>
        Enum.TryParse(wire.Trim(), out verdict);

    internal static bool IsEmulatorOrSpoofFingerprint(string fingerprint)
    {
        string lowered = fingerprint.Trim().ToLowerInvariant();
        return EmulatorSpoofTokens.Any(lowered.Contains);
    }

    internal static bool HasOfflinePrivacyLeakToken(string manifestText)
    {
        string lowered = manifestText.Trim().ToLowerInvariant();
        return PrivacyLeakTokens.Any(lowered.Contains) ||
               ReleaseIsolationAndSigningContract.HasForbiddenAdOrTelemetryToken(lowered);
    }

    internal static BundleCaseResult EvaluateCase(BundleCaseInput input)
    {
        string manifestLower = input.ManifestToken.Trim().ToLowerInvariant();
        return input.Domain switch
        {
            ReleaseClosureDomain.LEGAL_CLUSTER_TRIAGE => input switch
            {
                { RedistSeparate: false } =>
                    new BundleCaseResult(false, ReleaseClosureVerdict.REJECTED_BUILDTOOLS_REDIST_VIOLATION, false),
                _ when input.NoticeCount != ExpectedNoticeCount || input.PomCount != ExpectedPomCount =>
                    new BundleCaseResult(false, ReleaseClosureVerdict.REJECTED_INCOMPLETE_NOTICE_OR_POM, false),
                { HashPinsAndCounselComplete: false } =>
                    new BundleCaseResult(false, ReleaseClosureVerdict.OPEN_HOSTED_SHA_OR_COUNSEL_PENDING, false),
                _ =>
                    new BundleCaseResult(true, ReleaseClosureVerdict.ACCEPTED_LEGAL_CLOSURE_COMPLETE, false),
            },
            ReleaseClosureDomain.DEVICE_EVIDENCE_BUNDLE => input switch
            {
                _ when IsEmulatorOrSpoofFingerprint(input.DeviceFingerprint) =>
                    new BundleCaseResult(false, ReleaseClosureVerdict.REJECTED_EMULATOR_OR_SPOOF_DETECTED, false),
                _ when input.ProbeCount != ExpectedDeviceProbes ||
                       !input.CertOk ||
                       input.DeviceFingerprint.Contains("rollback", StringComparison.OrdinalIgnoreCase) =>
                    new BundleCaseResult(false, ReleaseClosureVerdict.REJECTED_TAMPERED_OR_INCOMPLETE_BUNDLE, false),
                _ =>
                    new BundleCaseResult(true, ReleaseClosureVerdict.ACCEPTED_HARDWARE_EVIDENCE_BUNDLE, false),
            },
            ReleaseClosureDomain.SBOM_MANIFEST_ISOLATION => input switch
            {
                _ when HasOfflinePrivacyLeakToken(input.ManifestToken) =>
                    new BundleCaseResult(false, ReleaseClosureVerdict.REJECTED_OFFLINE_MANIFEST_PRIVACY_LEAK, false),
                _ when manifestLower.Contains("allowbackup=true") || manifestLower.Contains("debuggable=true") =>
                    new BundleCaseResult(false, ReleaseClosureVerdict.REJECTED_UNHARDENED_RELEASE_MANIFEST, false),
                _ when manifestLower.Contains("sbom_spdx_mismatch") ||
                       input.NoticeCount != ExpectedNoticeCount ||
                       input.PomCount != ExpectedPomCount =>
                    new BundleCaseResult(false, ReleaseClosureVerdict.REJECTED_SBOM_PARITY_MISMATCH, false),
                _ =>
                    new BundleCaseResult(true, ReleaseClosureVerdict.ACCEPTED_SBOM_AND_OFFLINE_ISOLATION, false),
            },
            ReleaseClosureDomain.SIGNED_RELEASE_PRECHECK => input switch
            {
                _ when HasOfflinePrivacyLeakToken(input.ManifestToken) =>
                    new BundleCaseResult(false, ReleaseClosureVerdict.REJECTED_OFFLINE_MANIFEST_PRIVACY_LEAK, false),
                _ when !input.CertOk || manifestLower.Contains("android_debug") || manifestLower.Contains("expired") =>
                    new BundleCaseResult(false, ReleaseClosureVerdict.REJECTED_TEST_OR_EXPIRED_SIGNING_CERT, false),
                _ when IsEmulatorOrSpoofFingerprint(input.DeviceFingerprint) ||
                       input.ProbeCount != ExpectedDeviceProbes =>
                    new BundleCaseResult(false, ReleaseClosureVerdict.REJECTED_TAMPERED_OR_INCOMPLETE_BUNDLE, false),
                _ =>
                    new BundleCaseResult(true, ReleaseClosureVerdict.ACCEPTED_SIGNED_PACKAGE_PRECHECK, false),
            },
            _ => throw new InvalidDataException("Unknown domain")
        };
    }
}
