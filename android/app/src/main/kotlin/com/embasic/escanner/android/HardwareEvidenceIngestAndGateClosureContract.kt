package com.embasic.escanner.android

/**
 * Clean-room REL-02 10-probe hardware evidence ingest, monotonic timestamp continuity,
 * PII/secret log scrubbing & 11-hard-gate closure automation contract (TUR 061).
 */
object HardwareEvidenceIngestAndGateClosureContract {
    const val MANDATORY_PROBE_COUNT = 10
    const val MANDATORY_HARD_GATES = 11
    const val MAX_RUN_WINDOW_SECONDS = 86_400L
    const val MAX_PROBE_LOG_BYTES = 2 * 1024 * 1024

    enum class Domain {
        PROBE_MANIFEST_INGEST,
        TIMESTAMP_CONTINUITY,
        SECURITY_PII_SCRUB,
        ELEVEN_GATE_CLOSURE_ENGINE;

        companion object {
            fun parse(raw: String): Domain = valueOf(raw)
        }
    }

    enum class Verdict {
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
        SYNTHETIC_CANDIDATE_11_OF_11_READY;

        companion object {
            fun parse(raw: String): Verdict = valueOf(raw)
        }
    }

    data class IngestCaseInput(
        val domain: Domain,
        val probesCollected: Int,
        val digestAndSymlinkState: String,
        val timestampState: String,
        val logSecurityState: String,
        val externalPillarsCsv: String
    )

    data class IngestCaseOutcome(
        val admitted: Boolean,
        val bundleSealed: Boolean,
        val gatesClosedCount: Int,
        val verdict: Verdict,
        val liveRepoReleaseApproved: Boolean = false
    )

    data class LiveRepoBaseline(
        val mandatoryProbes: Int,
        val probesCollected: Int,
        val hardGateCount: Int,
        val gatesClosedCount: Int,
        val hashPinsVerified: Boolean,
        val releaseApproved: Boolean
    )

    private val SECRET_TOKENS = listOf(
        "bearer ",
        "authorization:",
        "-----begin private key-----",
        "token=",
        "x-api-key:"
    )

    private val PII_TOKENS = listOf(
        "ssid=",
        "device_serial=",
        "@gmail.com",
        "@outlook.com",
        "ssn:"
    )

    fun hasLogSecretOrPii(message: String): Boolean {
        val lower = message.lowercase()
        return SECRET_TOKENS.any { lower.contains(it) } || PII_TOKENS.any { lower.contains(it) }
    }

    fun isMonotonicEpochSequence(epochsSeconds: List<Long>): Boolean {
        if (epochsSeconds.size != MANDATORY_PROBE_COUNT) return false
        for (i in 1 until epochsSeconds.size) {
            if (epochsSeconds[i] < epochsSeconds[i - 1]) return false
        }
        return (epochsSeconds.last() - epochsSeconds.first()) <= MAX_RUN_WINDOW_SECONDS
    }

    fun evaluateCase(input: IngestCaseInput): IngestCaseOutcome {
        val pillars = input.externalPillarsCsv
            .split(',')
            .map { it.trim() }
            .filter { it.isNotEmpty() && it != "NONE" }
            .toSet()

        if (input.domain == Domain.PROBE_MANIFEST_INGEST) {
            if (input.probesCollected == 0 && input.digestAndSymlinkState == "SANDBOX_DRY_RUN_ONLY") {
                return IngestCaseOutcome(false, false, 0, Verdict.OPEN_SANDBOX_0_OF_10_PROBES, false)
            }
            if (input.digestAndSymlinkState != "ALL_10_SHA256_REGULAR_FILES") {
                return if (input.digestAndSymlinkState == "SYMLINK_OR_SHA256_MISMATCH") {
                    IngestCaseOutcome(false, false, 0, Verdict.REJECTED_PROBE_DIGEST_OR_SYMLINK, false)
                } else {
                    IngestCaseOutcome(false, false, 0, Verdict.REJECTED_INCOMPLETE_PROBE_SET, false)
                }
            }
            if (input.probesCollected != MANDATORY_PROBE_COUNT) {
                return IngestCaseOutcome(false, false, 0, Verdict.REJECTED_INCOMPLETE_PROBE_SET, false)
            }
            return IngestCaseOutcome(true, true, 1, Verdict.PASS_10_PROBE_MANIFEST_INGESTED, false)
        }

        if (input.domain == Domain.TIMESTAMP_CONTINUITY) {
            return when (input.timestampState) {
                "MONOTONIC_UTC_WITHIN_30M" -> IngestCaseOutcome(
                    true, true, 1, Verdict.PASS_MONOTONIC_TIMESTAMP_CONTINUITY, false
                )
                "NON_MONOTONIC_BACKWARDS" -> IngestCaseOutcome(
                    false, false, 0, Verdict.REJECTED_NON_MONOTONIC_CLOCK, false
                )
                "STALE_HEAD_PRE_TUR060" -> IngestCaseOutcome(
                    false, false, 0, Verdict.REJECTED_STALE_COMMIT_PROVENANCE, false
                )
                else -> IngestCaseOutcome(
                    false, false, 0, Verdict.REJECTED_EXCESSIVE_RUN_WINDOW_SKEW, false
                )
            }
        }

        if (input.domain == Domain.SECURITY_PII_SCRUB) {
            return when (input.logSecurityState) {
                "CLEAN_SANITIZED" -> IngestCaseOutcome(
                    true, true, 1, Verdict.PASS_LOG_PII_SECRET_SCRUB_CLEAN, false
                )
                "SECRET_BEARER_OR_PRIVKEY" -> IngestCaseOutcome(
                    false, false, 0, Verdict.REJECTED_SECRET_LEAK_IN_HARDWARE_LOG, false
                )
                "RAW_EMAIL_SERIAL_OR_SSID" -> IngestCaseOutcome(
                    false, false, 0, Verdict.REJECTED_UNREDACTED_PII_IN_HARDWARE_LOG, false
                )
                else -> IngestCaseOutcome(
                    false, false, 0, Verdict.REJECTED_BOUNDED_LOG_SIZE_VIOLATION, false
                )
            }
        }

        val hwOk = input.probesCollected == MANDATORY_PROBE_COUNT &&
            input.digestAndSymlinkState == "ALL_10_SHA256_REGULAR_FILES" &&
            input.timestampState == "MONOTONIC_UTC_WITHIN_30M" &&
            input.logSecurityState == "CLEAN_SANITIZED" &&
            "HW_10" in pillars
        val shaPinOk = "SHA_PIN" in pillars
        val counselOk = "COUNSEL" in pillars
        val prodKeyOk = "PROD_KEY" in pillars

        if (!hwOk || !shaPinOk) {
            return IngestCaseOutcome(false, false, 0, Verdict.OPEN_RELEASE_HARD_NO_GO_11_GATES, false)
        }
        if (!counselOk) {
            return IngestCaseOutcome(true, true, 9, Verdict.PARTIAL_CLOSURE_COUNSEL_AND_KEYS_OPEN, false)
        }
        if (!prodKeyOk) {
            return IngestCaseOutcome(true, true, 10, Verdict.PARTIAL_CLOSURE_PRODUCTION_KEYS_OPEN, false)
        }
        return IngestCaseOutcome(true, true, MANDATORY_HARD_GATES, Verdict.SYNTHETIC_CANDIDATE_11_OF_11_READY, false)
    }

    fun evaluateLiveRepoBaseline(): LiveRepoBaseline = LiveRepoBaseline(
        mandatoryProbes = MANDATORY_PROBE_COUNT,
        probesCollected = 0,
        hardGateCount = MANDATORY_HARD_GATES,
        gatesClosedCount = 0,
        hashPinsVerified = false,
        releaseApproved = false
    )
}
