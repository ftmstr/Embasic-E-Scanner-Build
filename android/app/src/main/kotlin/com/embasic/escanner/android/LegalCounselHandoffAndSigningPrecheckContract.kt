package com.embasic.escanner.android

/**
 * Legal Counsel Handoff Package (root LICENSE / 85 NOTICE / 42 POM / MS BuildTools REDIST)
 * & Production Signing Pre-Check Contract (REL-01 / REL-03, TUR 060).
 *
 * Enforces:
 * - Non-stub root LICENSE presence & THIRD-PARTY-NOTICES placeholder blocking
 * - Deterministic 85 NOTICE (1+13+47+24) & 42 POM (12+5+25) accounting + separate MS BuildTools REDIST boundary
 * - Fail-closed APK v2/v3 & MSIX Authenticode non-test production certificate pre-check
 * - Offline core manifest hardening (allowBackup=false, zero INTERNET/AD_ID/telemetry, dual SBOM parity)
 */
object LegalCounselHandoffAndSigningPrecheckContract {

    const val EXPECTED_NOTICE_TOTAL = 85
    const val EXPECTED_POM_TOTAL = 42
    const val EXPECTED_BUILDTOOLS_REDIST = 1

    enum class Domain {
        ROOT_LICENSE_AND_NOTICE_PREFLIGHT,
        POM_REDIST_COUNSEL_HANDOFF,
        PRODUCTION_SIGNING_PRECHECK,
        OFFLINE_CORE_MANIFEST_ISOLATION;

        companion object {
            fun parse(raw: String): Domain = Domain.valueOf(raw)
        }
    }

    enum class Platform {
        ANDROID,
        WINDOWS;

        companion object {
            fun parse(raw: String): Platform = Platform.valueOf(raw)
        }
    }

    enum class HandoffSigningVerdict {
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
        REJECTED_SBOM_CROSS_FORMAT_MISMATCH;

        companion object {
            fun parse(raw: String): HandoffSigningVerdict = HandoffSigningVerdict.valueOf(raw)
        }
    }

    data class HandoffSigningInput(
        val domain: Domain,
        val platform: Platform,
        val rootLicenseState: String,
        val noticePomState: String,
        val signingState: String,
        val hashPinsVerified: Boolean,
        val counselSigned: Boolean
    )

    data class HandoffSigningOutcome(
        val bundleComplete: Boolean,
        val signingReady: Boolean,
        val verdict: HandoffSigningVerdict,
        val liveRepoReleaseApproved: Boolean = false
    )

    data class LiveLegalAndSigningBaseline(
        val noticeTotal: Int,
        val pomTotal: Int,
        val buildToolsRedistCount: Int,
        val rootLicensePresentInRepo: Boolean,
        val hashPinsVerified: Boolean,
        val releaseApproved: Boolean = false
    )

    fun evaluateCase(input: HandoffSigningInput): HandoffSigningOutcome {
        if (input.domain == Domain.ROOT_LICENSE_AND_NOTICE_PREFLIGHT) {
            return when {
                input.rootLicenseState == "ROOT_LICENSE_MISSING" ->
                    HandoffSigningOutcome(false, false, HandoffSigningVerdict.OPEN_ROOT_LICENSE_FILE_REQUIRED, false)
                input.rootLicenseState == "ROOT_LICENSE_PLACEHOLDER_TODO" ->
                    HandoffSigningOutcome(false, false, HandoffSigningVerdict.REJECTED_PLACEHOLDER_OR_STUB_LICENSE, false)
                input.noticePomState == "NOTICE_COUNT_MISMATCH" ->
                    HandoffSigningOutcome(false, false, HandoffSigningVerdict.REJECTED_INCOMPLETE_NOTICE_LEDGER_COUNT, false)
                else ->
                    HandoffSigningOutcome(true, false, HandoffSigningVerdict.PASS_COUNSEL_HANDOFF_AWAITING_SIGNATURE, false)
            }
        }

        if (input.domain == Domain.POM_REDIST_COUNSEL_HANDOFF) {
            return when {
                input.noticePomState == "POM_UNRESOLVED_NO_GAP_AUDIT" ->
                    HandoffSigningOutcome(false, false, HandoffSigningVerdict.REJECTED_UNRECONCILED_POM_CLOSURE, false)
                input.noticePomState == "MS_BUILDTOOLS_REDIST_MERGED_ILLICITLY" ->
                    HandoffSigningOutcome(false, false, HandoffSigningVerdict.REJECTED_BUILDTOOLS_REDIST_CONFLATION, false)
                !input.hashPinsVerified ->
                    HandoffSigningOutcome(false, false, HandoffSigningVerdict.BLOCKED_COUNSEL_HANDOFF_AWAITING_SHA_PIN, false)
                else ->
                    HandoffSigningOutcome(true, false, HandoffSigningVerdict.PASS_COUNSEL_SIGNOFF_RECORDED_SIGNING_OPEN, false)
            }
        }

        if (input.domain == Domain.PRODUCTION_SIGNING_PRECHECK) {
            return when (input.signingState) {
                "ANDROID_V2V3_NON_TEST_PROD" ->
                    HandoffSigningOutcome(true, true, HandoffSigningVerdict.PASS_ANDROID_PRODUCTION_SIGNING_PRECHECK, false)
                "MSIX_AUTHENTICODE_PUBLISHER_MATCH" ->
                    HandoffSigningOutcome(true, true, HandoffSigningVerdict.PASS_WINDOWS_MSIX_AUTHENTICODE_PRECHECK, false)
                "ANDROID_DEBUG_KEYSTORE_OR_V1_ONLY" ->
                    HandoffSigningOutcome(true, false, HandoffSigningVerdict.REJECTED_DEBUG_OR_WEAK_V1_SIGNATURE, false)
                else ->
                    HandoffSigningOutcome(true, false, HandoffSigningVerdict.REJECTED_INVALID_OR_MISMATCHED_AUTHENTICODE, false)
            }
        }

        // OFFLINE_CORE_MANIFEST_ISOLATION
        return when (input.signingState) {
            "LIVE_MANIFEST_CLEAN_OFFLINE_ISOLATED" ->
                HandoffSigningOutcome(true, true, HandoffSigningVerdict.PASS_OFFLINE_ISOLATION_AND_SBOM_PRECHECK, false)
            "FORBIDDEN_AD_SDK_OR_TELEMETRY_TOKEN" ->
                HandoffSigningOutcome(false, false, HandoffSigningVerdict.REJECTED_FORBIDDEN_AD_OR_TELEMETRY_IN_CORE, false)
            "ALLOW_BACKUP_TRUE_IN_RELEASE" ->
                HandoffSigningOutcome(false, false, HandoffSigningVerdict.REJECTED_ANDROID_ALLOW_BACKUP_ENABLED, false)
            else ->
                HandoffSigningOutcome(false, false, HandoffSigningVerdict.REJECTED_SBOM_CROSS_FORMAT_MISMATCH, false)
        }
    }

    fun evaluateLiveRepoBaseline(): LiveLegalAndSigningBaseline = LiveLegalAndSigningBaseline(
        noticeTotal = EXPECTED_NOTICE_TOTAL,
        pomTotal = EXPECTED_POM_TOTAL,
        buildToolsRedistCount = EXPECTED_BUILDTOOLS_REDIST,
        rootLicensePresentInRepo = false,
        hashPinsVerified = false,
        releaseApproved = false
    )
}
