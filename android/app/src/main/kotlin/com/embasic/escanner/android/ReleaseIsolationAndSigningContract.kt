package com.embasic.escanner.android

/**
 * Clean-room deterministic SBOM descriptor, offline-core privacy/ad-isolation boundary,
 * and signed release pre-acceptance gate contract (REL-03).
 *
 * Fail-closed: automated checks NEVER grant commercial distribution rights or bypass
 * 85 NOTICE / 42 POM / physical device QA / human release sign-off.
 */
object ReleaseIsolationAndSigningContract {
    private val SHA256_HEX = Regex("^[0-9a-f]{64}$")

    val FORBIDDEN_CORE_AD_TELEMETRY_TOKENS: List<String> = listOf(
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
    )

    enum class ReleasePlatform {
        ANDROID_AAB,
        ANDROID_APK,
        WINDOWS_MSIX
    }

    enum class ReleaseGateVerdict {
        READY_FOR_HUMAN_RELEASE_REVIEW,
        OPEN_UNSIGNED_OR_PRE_RELEASE,
        REJECTED_AD_PRIVACY_LEAK,
        REJECTED_INVALID_SIGNING_CONFIG
    }

    data class ReleaseGateInput(
        val platform: ReleasePlatform,
        val isReleaseVariant: Boolean,
        val isDebuggable: Boolean,
        val allowBackup: Boolean,
        val adSdkInCoreGraph: Boolean,
        val docPayloadSharedWithAdContext: Boolean,
        val telemetryInOfflineCore: Boolean,
        val internetPermissionInOfflineCore: Boolean,
        val signatureSchemeV2V3OrAuthenticode: Boolean,
        val nonTestSigningCertificate: Boolean,
        val signingCertSha256: String,
        val publisherMatched: Boolean
    )

    data class ReleaseGateEvaluation(
        val isolatedOfflineCore: Boolean,
        val signedPackageValid: Boolean,
        val verdict: ReleaseGateVerdict,
        val releaseApproved: Boolean,
        val sbomBomFormat: String,
        val sbomSpecVersion: String
    )

    fun hasForbiddenAdOrTelemetryToken(dependencyOrManifestText: String): Boolean {
        val lowered = dependencyOrManifestText.lowercase()
        return FORBIDDEN_CORE_AD_TELEMETRY_TOKENS.any { token -> lowered.contains(token) }
    }

    fun evaluateGate(input: ReleaseGateInput): ReleaseGateEvaluation {
        val isolated = !input.adSdkInCoreGraph &&
            !input.docPayloadSharedWithAdContext &&
            !input.telemetryInOfflineCore &&
            !input.internetPermissionInOfflineCore

        val normalizedSha = input.signingCertSha256.trim().lowercase()
        val certFormatOk = SHA256_HEX.matches(normalizedSha)
        val androidHardeningOk = if (input.platform == ReleasePlatform.WINDOWS_MSIX) {
            true
        } else {
            !input.isDebuggable && !input.allowBackup
        }
        val windowsPublisherOk = if (input.platform == ReleasePlatform.WINDOWS_MSIX) {
            input.publisherMatched
        } else {
            true
        }

        val signedValid = input.isReleaseVariant &&
            androidHardeningOk &&
            windowsPublisherOk &&
            input.signatureSchemeV2V3OrAuthenticode &&
            input.nonTestSigningCertificate &&
            certFormatOk

        val verdict = when {
            !isolated -> ReleaseGateVerdict.REJECTED_AD_PRIVACY_LEAK
            !input.isReleaseVariant -> ReleaseGateVerdict.OPEN_UNSIGNED_OR_PRE_RELEASE
            !signedValid -> ReleaseGateVerdict.REJECTED_INVALID_SIGNING_CONFIG
            else -> ReleaseGateVerdict.READY_FOR_HUMAN_RELEASE_REVIEW
        }

        // Fail-closed: human sign-off, 85 NOTICE, 42 POM, and physical QA remain external gates.
        return ReleaseGateEvaluation(
            isolatedOfflineCore = isolated,
            signedPackageValid = signedValid,
            verdict = verdict,
            releaseApproved = false,
            sbomBomFormat = "CycloneDX",
            sbomSpecVersion = "1.5"
        )
    }
}
