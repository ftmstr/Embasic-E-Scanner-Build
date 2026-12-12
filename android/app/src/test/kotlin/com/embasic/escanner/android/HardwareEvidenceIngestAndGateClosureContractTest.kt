package com.embasic.escanner.android

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test
import java.io.File

class HardwareEvidenceIngestAndGateClosureContractTest {

    @Test
    fun `all 16 golden hardware evidence ingest and gate closure cases match`() {
        val candidates = listOf(
            File("../tests/golden/hardware-evidence-ingest-v1.tsv"),
            File("../../tests/golden/hardware-evidence-ingest-v1.tsv"),
            File("tests/golden/hardware-evidence-ingest-v1.tsv")
        )
        val fixture = candidates.firstOrNull { it.isFile }
            ?: error("Missing tests/golden/hardware-evidence-ingest-v1.tsv")

        var count = 0
        fixture.readLines().forEach { line ->
            val trimmed = line.trim()
            if (trimmed.isEmpty() || trimmed.startsWith("#")) return@forEach
            val fields = trimmed.split("\t")
            assertEquals(11, fields.size)
            val outcome = HardwareEvidenceIngestAndGateClosureContract.evaluateCase(
                HardwareEvidenceIngestAndGateClosureContract.IngestCaseInput(
                    domain = HardwareEvidenceIngestAndGateClosureContract.Domain.parse(fields[1]),
                    probesCollected = fields[2].toInt(),
                    digestAndSymlinkState = fields[3],
                    timestampState = fields[4],
                    logSecurityState = fields[5],
                    externalPillarsCsv = fields[6]
                )
            )
            assertEquals("admitted ${fields[0]}", fields[7].toBooleanStrict(), outcome.admitted)
            assertEquals("bundleSealed ${fields[0]}", fields[8].toBooleanStrict(), outcome.bundleSealed)
            assertEquals("gatesClosed ${fields[0]}", fields[9].toInt(), outcome.gatesClosedCount)
            assertEquals("verdict ${fields[0]}", HardwareEvidenceIngestAndGateClosureContract.Verdict.parse(fields[10]), outcome.verdict)
            assertFalse(outcome.liveRepoReleaseApproved)
            count++
        }
        assertEquals(16, count)
    }

    @Test
    fun `monotonic clock PII scrub and live repo fail-closed invariants hold`() {
        val monotonic = List(10) { idx -> 1_764_672_000L + idx * 90L }
        assertTrue(HardwareEvidenceIngestAndGateClosureContract.isMonotonicEpochSequence(monotonic))

        val reversed = monotonic.toMutableList().apply { this[7] = this[6] - 10L }
        assertFalse(HardwareEvidenceIngestAndGateClosureContract.isMonotonicEpochSequence(reversed))

        assertTrue(HardwareEvidenceIngestAndGateClosureContract.hasLogSecretOrPii("Authorization: Bearer abc"))
        assertTrue(HardwareEvidenceIngestAndGateClosureContract.hasLogSecretOrPii("user=qa@gmail.com"))
        assertFalse(HardwareEvidenceIngestAndGateClosureContract.hasLogSecretOrPii("probe=AND-CAM-01 status=PASS ms=412"))

        val base = HardwareEvidenceIngestAndGateClosureContract.evaluateLiveRepoBaseline()
        assertEquals(10, base.mandatoryProbes)
        assertEquals(0, base.probesCollected)
        assertEquals(11, base.hardGateCount)
        assertEquals(0, base.gatesClosedCount)
        assertFalse(base.hashPinsVerified)
        assertFalse(base.releaseApproved)
    }
}
