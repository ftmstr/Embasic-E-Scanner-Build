package com.embasic.escanner.android

/**
 * Clean-room physical Android & Windows device acceptance protocol and
 * machine-verifiable evidence schema contract (REL-02).
 *
 * Fail-closed: emulator/CI runs cannot impersonate physical hardware QA, and
 * even a 10/10 physical suite keeps releaseApproved=false until 85 NOTICE,
 * 42 POM legal closure, and signed binary verification complete.
 */
object PhysicalDeviceAcceptanceContract {

    private val SHA256_HEX = Regex("^[0-9a-f]{64}$")

    enum class DevicePlatform {
        ANDROID,
        WINDOWS
    }

    enum class PhysicalProbeId(val platform: DevicePlatform, val targetGateId: String, val defaultLimit: Long) {
        AND_CAMERAX_CAPTURE(DevicePlatform.ANDROID, "AND-01", 500L),
        AND_SAF_ATOMIC_REPLACE(DevicePlatform.ANDROID, "AND-04", 1000L),
        AND_PDF_1000P_MEMORY(DevicePlatform.ANDROID, "IMG-04", 256L),
        AND_OFFLINE_OCR_LATENCY(DevicePlatform.ANDROID, "IMG-03", 2500L),
        AND_LAN_QR_TLS_CLIENT(DevicePlatform.ANDROID, "NET-02", 1500L),
        WIN_WINUI3_WORKSPACE_UI(DevicePlatform.WINDOWS, "WIN-01", 300L),
        WIN_WINRT_PDF_REOPEN(DevicePlatform.WINDOWS, "WIN-03", 1500L),
        WIN_HOSTILE_RENAME_OWNER_KILL(DevicePlatform.WINDOWS, "WIN-04", 2000L),
        WIN_PDF_1000P_MEMORY(DevicePlatform.WINDOWS, "IMG-04", 512L),
        WIN_LAN_QR_TLS_HOST(DevicePlatform.WINDOWS, "NET-03", 1500L)
    }

    enum class ProbeVerdict {
        ACCEPTED_PHYSICAL_PROBE,
        OPEN_NOT_EXECUTED_IN_SANDBOX,
        REJECTED_EMULATOR_OR_VIRTUAL,
        REJECTED_INVALID_EVIDENCE_OR_BUDGET,
        REJECTED_PROBE_FAILED
    }

    data class PhysicalProbeEvidence(
        val platform: DevicePlatform,
        val probeId: PhysicalProbeId,
        val deviceModelPresent: Boolean,
        val osBuildPresent: Boolean,
        val isPhysicalHardware: Boolean,
        val targetGateId: String,
        val probePassed: Boolean,
        val evidenceSha256: String,
        val metricValue: Long,
        val metricLimit: Long
    )

    data class ProbeEvaluation(
        val accepted: Boolean,
        val verdict: ProbeVerdict,
        val releaseApproved: Boolean
    )

    data class SuiteEvaluation(
        val mandatoryProbeCount: Int,
        val acceptedProbeCount: Int,
        val physicalQaComplete: Boolean,
        val releaseApproved: Boolean,
        val missingProbes: List<PhysicalProbeId>
    )

    fun evaluateProbe(evidence: PhysicalProbeEvidence): ProbeEvaluation {
        val normalizedSha = evidence.evidenceSha256.trim().lowercase()
        val hasSha = SHA256_HEX.matches(normalizedSha)
        val hasAnyExecutionAttempt = evidence.probePassed ||
            normalizedSha.isNotEmpty() ||
            evidence.deviceModelPresent ||
            evidence.osBuildPresent

        val verdict = when {
            !evidence.isPhysicalHardware && !hasAnyExecutionAttempt ->
                ProbeVerdict.OPEN_NOT_EXECUTED_IN_SANDBOX
            !evidence.isPhysicalHardware ->
                ProbeVerdict.REJECTED_EMULATOR_OR_VIRTUAL
            !evidence.probePassed ->
                ProbeVerdict.REJECTED_PROBE_FAILED
            evidence.platform != evidence.probeId.platform ||
                !evidence.deviceModelPresent ||
                !evidence.osBuildPresent ||
                !hasSha ||
                evidence.metricLimit <= 0L ||
                evidence.metricValue < 0L ||
                evidence.metricValue > evidence.metricLimit ||
                evidence.targetGateId.isBlank() ->
                ProbeVerdict.REJECTED_INVALID_EVIDENCE_OR_BUDGET
            else ->
                ProbeVerdict.ACCEPTED_PHYSICAL_PROBE
        }

        return ProbeEvaluation(
            accepted = (verdict == ProbeVerdict.ACCEPTED_PHYSICAL_PROBE),
            verdict = verdict,
            releaseApproved = false
        )
    }

    fun evaluateSuite(evidences: List<PhysicalProbeEvidence>): SuiteEvaluation {
        val mandatory = PhysicalProbeId.entries
        val acceptedIds = mutableSetOf<PhysicalProbeId>()
        for (item in evidences) {
            val res = evaluateProbe(item)
            if (res.accepted) {
                acceptedIds.add(item.probeId)
            }
        }
        val missing = mandatory.filter { it !in acceptedIds }
        return SuiteEvaluation(
            mandatoryProbeCount = mandatory.size,
            acceptedProbeCount = acceptedIds.size,
            physicalQaComplete = missing.isEmpty(),
            releaseApproved = false,
            missingProbes = missing
        )
    }
}
