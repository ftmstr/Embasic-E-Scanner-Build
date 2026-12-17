using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace Embasic.EScanner.Desktop;

public enum ReleasePlatform
{
    ANDROID_AAB,
    ANDROID_APK,
    WINDOWS_MSIX
}

public enum ReleaseGateVerdict
{
    READY_FOR_HUMAN_RELEASE_REVIEW,
    OPEN_UNSIGNED_OR_PRE_RELEASE,
    REJECTED_AD_PRIVACY_LEAK,
    REJECTED_INVALID_SIGNING_CONFIG
}

public sealed record ReleaseGateInput(
    ReleasePlatform Platform,
    bool IsReleaseVariant,
    bool IsDebuggable,
    bool AllowBackup,
    bool AdSdkInCoreGraph,
    bool DocPayloadSharedWithAdContext,
    bool TelemetryInOfflineCore,
    bool InternetPermissionInOfflineCore,
    bool SignatureSchemeV2V3OrAuthenticode,
    bool NonTestSigningCertificate,
    string SigningCertSha256,
    bool PublisherMatched
);

public sealed record ReleaseGateEvaluation(
    bool IsolatedOfflineCore,
    bool SignedPackageValid,
    ReleaseGateVerdict Verdict,
    bool ReleaseApproved,
    string SbomBomFormat,
    string SbomSpecVersion
);

public static class ReleaseIsolationAndSigningContract
{
    private static readonly Regex Sha256Hex = new("^[0-9a-f]{64}$", RegexOptions.Compiled);

    public static readonly IReadOnlyList<string> ForbiddenCoreAdTelemetryTokens = new[]
    {
        "com.google.android.gms.ads",
        "play-services-ads",
        "applovin",
        "ironsource",
        "facebook.ads",
        "unity3d.ads",
        "firebase-analytics",
        "mixpanel",
        "amplitude",
        "appsflyer",
        "microsoft.advertising",
        "appcenter.analytics"
    };

    public static bool HasForbiddenAdOrTelemetryToken(string dependencyOrManifestText)
    {
        if (string.IsNullOrEmpty(dependencyOrManifestText))
        {
            return false;
        }
        string lowered = dependencyOrManifestText.ToLowerInvariant();
        foreach (string token in ForbiddenCoreAdTelemetryTokens)
        {
            if (lowered.Contains(token, StringComparison.Ordinal))
            {
                return true;
            }
        }
        return false;
    }

    public static bool TryParsePlatform(string raw, out ReleasePlatform platform)
        => Enum.TryParse(raw, ignoreCase: false, out platform);

    public static bool TryParseVerdict(string raw, out ReleaseGateVerdict verdict)
        => Enum.TryParse(raw, ignoreCase: false, out verdict);

    public static ReleaseGateEvaluation EvaluateGate(ReleaseGateInput input)
    {
        bool isolated = !input.AdSdkInCoreGraph &&
            !input.DocPayloadSharedWithAdContext &&
            !input.TelemetryInOfflineCore &&
            !input.InternetPermissionInOfflineCore;

        string normalizedSha = (input.SigningCertSha256 ?? string.Empty).Trim().ToLowerInvariant();
        bool certFormatOk = Sha256Hex.IsMatch(normalizedSha);
        bool androidHardeningOk = input.Platform == ReleasePlatform.WINDOWS_MSIX
            ? true
            : (!input.IsDebuggable && !input.AllowBackup);
        bool windowsPublisherOk = input.Platform == ReleasePlatform.WINDOWS_MSIX
            ? input.PublisherMatched
            : true;

        bool signedValid = input.IsReleaseVariant &&
            androidHardeningOk &&
            windowsPublisherOk &&
            input.SignatureSchemeV2V3OrAuthenticode &&
            input.NonTestSigningCertificate &&
            certFormatOk;

        ReleaseGateVerdict verdict;
        if (!isolated)
        {
            verdict = ReleaseGateVerdict.REJECTED_AD_PRIVACY_LEAK;
        }
        else if (!input.IsReleaseVariant)
        {
            verdict = ReleaseGateVerdict.OPEN_UNSIGNED_OR_PRE_RELEASE;
        }
        else if (!signedValid)
        {
            verdict = ReleaseGateVerdict.REJECTED_INVALID_SIGNING_CONFIG;
        }
        else
        {
            verdict = ReleaseGateVerdict.READY_FOR_HUMAN_RELEASE_REVIEW;
        }

        return new ReleaseGateEvaluation(
            IsolatedOfflineCore: isolated,
            SignedPackageValid: signedValid,
            Verdict: verdict,
            ReleaseApproved: false,
            SbomBomFormat: "CycloneDX",
            SbomSpecVersion: "1.5"
        );
    }
}
