package com.embasic.escanner.android

import com.embasic.escanner.android.PhysicalDeviceAcceptanceContract.DevicePlatform
import com.embasic.escanner.android.PhysicalDeviceAcceptanceContract.PhysicalProbeId

/**
 * Clean-room physical Android & Windows 10-probe evidence generator,
 * prerequisite preflight gate & sanitized failure-log schema contract (REL-02).
 *
 * Covers:
 * - Android CameraX/SAF & Windows WinUI3/WinRT prerequisite preflight checks
 * - 10-probe evidence manifest packager (seals only when 10/10 hardware probes pass)
 * - Fail-closed sandbox dry-run template emission (0/10 probes, releaseApproved=false)
 * - Sanitized failure-log schema rejecting PII/secret leaks & malformed digests
 * - Handoff gating requiring hosted SHA pinning + human counsel + signing keys
 */
object PhysicalDeviceEvidenceGeneratorContract {

    const val MANDATORY_PROBE_COUNT = 10
    const val ANDROID_PROBE_COUNT = 5
    const val WINDOWS_PROBE_COUNT = 5
    const val MIN_FREE_STORAGE_MB = 2048L
    const val MIN_ANDROID_BATTERY_PCT = 30

    enum class Domain {
        PREFLIGHT_CHECKLIST,
        EVIDENCE_PACKAGER_MANIFEST,
        FAILURE_LOG_SCHEMA,
        RELEASE_CLOSURE_HANDOFF;

        companion object {
            fun parse(raw: String): Domain = Domain.valueOf(raw)
        }
    }

    enum class PackagerVerdict {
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
        REJECTED_STALE_HEAD_COMMIT_EVIDENCE;

        companion object {
            fun parse(raw: String): PackagerVerdict = PackagerVerdict.valueOf(raw)
        }
    }

    data class PackagerCaseInput(
        val domain: Domain,
        val platform: DevicePlatform,
        val probesCollected: Int,
        val preflightFlags: String,
        val failureSeverity: String,
        val manifestShaOk: Boolean,
        val emulatorDetected: Boolean
    )

    data class PackagerCaseOutcome(
        val admitted: Boolean,
        val bundleReady: Boolean,
        val verdict: PackagerVerdict,
        val releaseApproved: Boolean = false
    )

    data class DryRunTemplateSummary(
        val schemaVersion: Int,
        val mandatoryProbeCount: Int,
        val probesExecuted: Int,
        val physicalHardwareExecuted: Boolean,
        val failureSchemaSlots: Int,
        val releaseApproved: Boolean = false
    )

    private val SECRET_PATTERNS = listOf("bearer ", "token=", "authorization:", "private_key", "ssn:")

    fun containsSensitiveSecretToken(logMessage: String): Boolean {
        val lower = logMessage.lowercase()
        return SECRET_PATTERNS.any { lower.contains(it) }
    }

    fun evaluateCase(input: PackagerCaseInput): PackagerCaseOutcome {
        val flags = input.preflightFlags.split('|').filter { it.isNotBlank() }.toSet()

        if (input.domain == Domain.PREFLIGHT_CHECKLIST) {
            if (input.emulatorDetected || "EMULATOR_FLAG" in flags) {
                return PackagerCaseOutcome(false, false, PackagerVerdict.REJECTED_EMULATOR_OR_VM_ENVIRONMENT, false)
            }
            if (input.platform == DevicePlatform.ANDROID) {
                val ok = "USB_DEBUG_OK" in flags && "STORAGE_FREE_OK" in flags && "BATTERY_OK" in flags
                return if (ok) {
                    PackagerCaseOutcome(true, true, PackagerVerdict.PASS_ANDROID_PREFLIGHT_READY, false)
                } else {
                    PackagerCaseOutcome(false, false, PackagerVerdict.REJECTED_PREFLIGHT_PREREQUISITE_MISSING, false)
                }
            }
            val winOk = "WINUI3_OK" in flags && "NTFS_FREE_OK" in flags && "CERT_TRUST_OK" in flags
            return if (winOk) {
                PackagerCaseOutcome(true, true, PackagerVerdict.PASS_WINDOWS_PREFLIGHT_READY, false)
            } else {
                PackagerCaseOutcome(false, false, PackagerVerdict.REJECTED_PREFLIGHT_PREREQUISITE_MISSING, false)
            }
        }

        if (input.domain == Domain.EVIDENCE_PACKAGER_MANIFEST) {
            if (input.probesCollected == 0 && "SANDBOX_TEMPLATE_ONLY" in flags) {
                return PackagerCaseOutcome(false, false, PackagerVerdict.OPEN_SANDBOX_DRY_RUN_ONLY, false)
            }
            if (!input.manifestShaOk || "TAMPERED_BUNDLE_SHA" in flags) {
                return PackagerCaseOutcome(false, false, PackagerVerdict.REJECTED_BUNDLE_MANIFEST_SHA_MISMATCH, false)
            }
            if (input.probesCollected != MANDATORY_PROBE_COUNT || "MISSING_ONE_PROBE" in flags) {
                return PackagerCaseOutcome(false, false, PackagerVerdict.REJECTED_INCOMPLETE_10_PROBE_BUNDLE, false)
            }
            return PackagerCaseOutcome(true, true, PackagerVerdict.PASS_10_PROBE_BUNDLE_SEALED, false)
        }

        if (input.domain == Domain.FAILURE_LOG_SCHEMA) {
            if (input.failureSeverity == "SECURITY_LEAK" || "PII_OR_SECRET_LEAK_IN_LOG" in flags) {
                return PackagerCaseOutcome(false, false, PackagerVerdict.REJECTED_UNSANITIZED_FAILURE_LOG_SECRET, false)
            }
            if (input.failureSeverity == "MALFORMED_LOG" || "MISSING_STACK_DIGEST" in flags) {
                return PackagerCaseOutcome(false, false, PackagerVerdict.REJECTED_MALFORMED_FAILURE_LOG_SCHEMA, false)
            }
            return PackagerCaseOutcome(true, false, PackagerVerdict.PASS_FAILURE_LOG_CAPTURED_FAIL_CLOSED, false)
        }

        // RELEASE_CLOSURE_HANDOFF
        if ("CLOCK_SKEW_IN_BUNDLE" in flags || input.failureSeverity == "TIMESTAMP_BACKWARD") {
            return PackagerCaseOutcome(false, false, PackagerVerdict.REJECTED_NON_MONOTONIC_PROBE_CLOCK, false)
        }
        if ("REUSED_STALE_RUN_ID" in flags || input.failureSeverity == "STALE_COMMIT_SHA") {
            return PackagerCaseOutcome(false, false, PackagerVerdict.REJECTED_STALE_HEAD_COMMIT_EVIDENCE, false)
        }
        if (input.platform == DevicePlatform.ANDROID) {
            return PackagerCaseOutcome(true, false, PackagerVerdict.PASS_HARDWARE_EVIDENCE_READY_COUNSEL_PENDING, false)
        }
        return PackagerCaseOutcome(true, false, PackagerVerdict.PASS_HARDWARE_EVIDENCE_READY_SIGNING_PENDING, false)
    }

    fun buildDryRunTemplateSummary(): DryRunTemplateSummary = DryRunTemplateSummary(
        schemaVersion = 1,
        mandatoryProbeCount = PhysicalProbeId.entries.size,
        probesExecuted = 0,
        physicalHardwareExecuted = false,
        failureSchemaSlots = PhysicalProbeId.entries.size,
        releaseApproved = false
    )
}
