package com.embasic.escanner.android

/**
 * Clean-room combined validator for REL-01 (85 NOTICE / 42 POM + BuildTools REDIST),
 * REL-02 (10-probe physical hardware evidence bundle + anti-emulator guard), and
 * REL-03 (CycloneDX 1.5 + SPDX 2.3 SBOM parity, offline manifest isolation & signing precheck).
 *
 * Fail-closed: NEVER grants commercial release approval without verified live hardware,
 * hosted SHA pins, counsel sign-off, and non-test production signing keys.
 */
object ReleaseClosureAndBundleValidatorContract {
    const val EXPECTED_NOTICE_COUNT: Int = 85 // 1 + 13 + 47 + 24
    const val EXPECTED_POM_COUNT: Int = 42    // 12 + 5 + 25
    const val EXPECTED_DEVICE_PROBES: Int = 10

    private val EMULATOR_SPOOF_TOKENS = listOf(
        "ranchu",
        "goldfish",
        "qemu",
        "sdk_gphone",
        "emulator",
        "vbox86",
        "generic_x86"
    )

    private val PRIVACY_LEAK_TOKENS = listOf(
        "android.permission.internet",
        "ad_id",
        "gms.ads",
        "internetclient",
        "firebase-analytics",
        "microsoft.advertising"
    )

    enum class Domain {
        LEGAL_CLUSTER_TRIAGE,
        DEVICE_EVIDENCE_BUNDLE,
        SBOM_MANIFEST_ISOLATION,
        SIGNED_RELEASE_PRECHECK;

        companion object {
            fun parse(wire: String): Domain = valueOf(wire.trim())
        }
    }

    enum class Platform {
        ANDROID,
        WINDOWS,
        CROSS_PLATFORM;

        companion object {
            fun parse(wire: String): Platform = valueOf(wire.trim())
        }
    }

    enum class BundleVerdict {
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
        REJECTED_TEST_OR_EXPIRED_SIGNING_CERT;

        companion object {
            fun parse(wire: String): BundleVerdict = valueOf(wire.trim())
        }
    }

    data class BundleCaseInput(
        val domain: Domain,
        val platform: Platform,
        val noticeCount: Int,
        val pomCount: Int,
        val redistSeparate: Boolean,
        val hashPinsAndCounselComplete: Boolean,
        val probeCount: Int,
        val deviceFingerprint: String,
        val manifestToken: String,
        val certOk: Boolean
    )

    data class BundleCaseResult(
        val admitted: Boolean,
        val verdict: BundleVerdict,
        val releaseApproved: Boolean = false
    )

    fun isEmulatorOrSpoofFingerprint(fingerprint: String): Boolean {
        val lowered = fingerprint.trim().lowercase()
        return EMULATOR_SPOOF_TOKENS.any { lowered.contains(it) }
    }

    fun hasOfflinePrivacyLeakToken(manifestText: String): Boolean {
        val lowered = manifestText.trim().lowercase()
        return PRIVACY_LEAK_TOKENS.any { lowered.contains(it) } ||
            ReleaseIsolationAndSigningContract.hasForbiddenAdOrTelemetryToken(lowered)
    }

    fun evaluateCase(input: BundleCaseInput): BundleCaseResult {
        val manifestLower = input.manifestToken.trim().lowercase()
        return when (input.domain) {
            Domain.LEGAL_CLUSTER_TRIAGE -> when {
                !input.redistSeparate ->
                    BundleCaseResult(false, BundleVerdict.REJECTED_BUILDTOOLS_REDIST_VIOLATION, false)
                input.noticeCount != EXPECTED_NOTICE_COUNT || input.pomCount != EXPECTED_POM_COUNT ->
                    BundleCaseResult(false, BundleVerdict.REJECTED_INCOMPLETE_NOTICE_OR_POM, false)
                !input.hashPinsAndCounselComplete ->
                    BundleCaseResult(false, BundleVerdict.OPEN_HOSTED_SHA_OR_COUNSEL_PENDING, false)
                else ->
                    BundleCaseResult(true, BundleVerdict.ACCEPTED_LEGAL_CLOSURE_COMPLETE, false)
            }

            Domain.DEVICE_EVIDENCE_BUNDLE -> when {
                isEmulatorOrSpoofFingerprint(input.deviceFingerprint) ->
                    BundleCaseResult(false, BundleVerdict.REJECTED_EMULATOR_OR_SPOOF_DETECTED, false)
                input.probeCount != EXPECTED_DEVICE_PROBES ||
                    !input.certOk ||
                    input.deviceFingerprint.lowercase().contains("rollback") ->
                    BundleCaseResult(false, BundleVerdict.REJECTED_TAMPERED_OR_INCOMPLETE_BUNDLE, false)
                else ->
                    BundleCaseResult(true, BundleVerdict.ACCEPTED_HARDWARE_EVIDENCE_BUNDLE, false)
            }

            Domain.SBOM_MANIFEST_ISOLATION -> when {
                hasOfflinePrivacyLeakToken(input.manifestToken) ->
                    BundleCaseResult(false, BundleVerdict.REJECTED_OFFLINE_MANIFEST_PRIVACY_LEAK, false)
                manifestLower.contains("allowbackup=true") || manifestLower.contains("debuggable=true") ->
                    BundleCaseResult(false, BundleVerdict.REJECTED_UNHARDENED_RELEASE_MANIFEST, false)
                manifestLower.contains("sbom_spdx_mismatch") ||
                    input.noticeCount != EXPECTED_NOTICE_COUNT ||
                    input.pomCount != EXPECTED_POM_COUNT ->
                    BundleCaseResult(false, BundleVerdict.REJECTED_SBOM_PARITY_MISMATCH, false)
                else ->
                    BundleCaseResult(true, BundleVerdict.ACCEPTED_SBOM_AND_OFFLINE_ISOLATION, false)
            }

            Domain.SIGNED_RELEASE_PRECHECK -> when {
                hasOfflinePrivacyLeakToken(input.manifestToken) ->
                    BundleCaseResult(false, BundleVerdict.REJECTED_OFFLINE_MANIFEST_PRIVACY_LEAK, false)
                !input.certOk ||
                    manifestLower.contains("android_debug") ||
                    manifestLower.contains("expired") ->
                    BundleCaseResult(false, BundleVerdict.REJECTED_TEST_OR_EXPIRED_SIGNING_CERT, false)
                isEmulatorOrSpoofFingerprint(input.deviceFingerprint) ||
                    input.probeCount != EXPECTED_DEVICE_PROBES ->
                    BundleCaseResult(false, BundleVerdict.REJECTED_TAMPERED_OR_INCOMPLETE_BUNDLE, false)
                else ->
                    BundleCaseResult(true, BundleVerdict.ACCEPTED_SIGNED_PACKAGE_PRECHECK, false)
            }
        }
    }
}
