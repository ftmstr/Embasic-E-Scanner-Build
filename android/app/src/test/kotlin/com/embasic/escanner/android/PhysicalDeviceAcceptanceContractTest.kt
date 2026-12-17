package com.embasic.escanner.android

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

class PhysicalDeviceAcceptanceContractTest {

    private fun loadGoldenRows(): List<List<String>> {
        val stream = checkNotNull(
            javaClass.classLoader?.getResourceAsStream("physical-device-acceptance-v1.tsv")
        ) { "Missing golden resource physical-device-acceptance-v1.tsv" }
        return stream.bufferedReader().readLines()
            .filter { it.isNotBlank() && !it.startsWith("#") }
            .map { it.split("\t") }
    }

    @Test
    fun goldenTracesMatchPhysicalAcceptanceContract() {
        val rows = loadGoldenRows()
        assertEquals(12, rows.size)
        for (cols in rows) {
            assertEquals(13, cols.size)
            val evidence = PhysicalDeviceAcceptanceContract.PhysicalProbeEvidence(
                platform = PhysicalDeviceAcceptanceContract.DevicePlatform.valueOf(cols[1]),
                probeId = PhysicalDeviceAcceptanceContract.PhysicalProbeId.valueOf(cols[2]),
                deviceModelPresent = cols[3].toBooleanStrict(),
                osBuildPresent = cols[4].toBooleanStrict(),
                isPhysicalHardware = cols[5].toBooleanStrict(),
                targetGateId = cols[6],
                probePassed = cols[7].toBooleanStrict(),
                evidenceSha256 = cols[8],
                metricValue = cols[9].toLong(),
                metricLimit = cols[10].toLong()
            )
            val actual = PhysicalDeviceAcceptanceContract.evaluateProbe(evidence)
            assertEquals(
                cols[0],
                PhysicalDeviceAcceptanceContract.ProbeVerdict.valueOf(cols[11]),
                actual.verdict
            )
            assertEquals(cols[0], cols[12].toBooleanStrict(), actual.releaseApproved)
            assertFalse(actual.releaseApproved)
        }
    }

    @Test
    fun completeTenProbeSuiteRequiresAllMandatoryHardwareProbesAndStaysFailClosed() {
        val sha = "a".repeat(64)
        val fullSuite = PhysicalDeviceAcceptanceContract.PhysicalProbeId.entries.map { probe ->
            PhysicalDeviceAcceptanceContract.PhysicalProbeEvidence(
                platform = probe.platform,
                probeId = probe,
                deviceModelPresent = true,
                osBuildPresent = true,
                isPhysicalHardware = true,
                targetGateId = probe.targetGateId,
                probePassed = true,
                evidenceSha256 = sha,
                metricValue = probe.defaultLimit / 2L,
                metricLimit = probe.defaultLimit
            )
        }
        val complete = PhysicalDeviceAcceptanceContract.evaluateSuite(fullSuite)
        assertEquals(10, complete.mandatoryProbeCount)
        assertEquals(10, complete.acceptedProbeCount)
        assertTrue(complete.physicalQaComplete)
        assertTrue(complete.missingProbes.isEmpty())
        assertFalse(complete.releaseApproved)

        val partial = PhysicalDeviceAcceptanceContract.evaluateSuite(fullSuite.dropLast(1))
        assertEquals(9, partial.acceptedProbeCount)
        assertFalse(partial.physicalQaComplete)
        assertEquals(1, partial.missingProbes.size)
        assertFalse(partial.releaseApproved)
    }
}
