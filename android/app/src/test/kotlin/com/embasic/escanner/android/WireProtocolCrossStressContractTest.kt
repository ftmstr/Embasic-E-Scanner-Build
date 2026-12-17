package com.embasic.escanner.android

import java.io.File
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

class WireProtocolCrossStressContractTest {

    private fun findGolden(): File {
        val candidates = listOf(
            File("tests/golden/wire-protocol-cross-stress-v1.tsv"),
            File("../tests/golden/wire-protocol-cross-stress-v1.tsv"),
            File("../../tests/golden/wire-protocol-cross-stress-v1.tsv")
        )
        return candidates.first { it.isFile }
    }

    @Test
    fun allSixteenWireProtocolCrossStressTracesVerifyFailClosed() {
        var rows = 0
        findGolden().readLines().forEach { raw ->
            val line = raw.trim()
            if (line.isEmpty() || line.startsWith("#")) return@forEach
            val fields = line.split('\t')
            assertEquals(10, fields.size)
            val result = WireProtocolCrossStressContract.evaluateCase(
                WireProtocolCrossStressContract.WireStressInput(
                    domain = WireProtocolCrossStressContract.Domain.parse(fields[1]),
                    platform = WireProtocolCrossStressContract.Platform.parse(fields[2]),
                    mutationMode = fields[3],
                    payloadMode = fields[4],
                    pageCount = fields[5].toInt(),
                    nowOffsetMillis = fields[6].toLong()
                )
            )
            assertEquals(fields[0], fields[7].toBooleanStrict(), result.admitted)
            assertEquals(fields[0], fields[8].toInt(), result.confirmedPages)
            assertEquals(fields[0], WireProtocolCrossStressContract.WireStressVerdict.parse(fields[9]), result.verdict)
            assertFalse(result.releaseApproved)
            rows++
        }
        assertEquals(16, rows)
    }

    @Test
    fun liveThousandPageBatchAndPartialRereadRecoveryStressPasses() {
        val summary = WireProtocolCrossStressContract.runLiveBenchmark()
        assertEquals(16, summary.casesEvaluated)
        assertTrue(summary.sequential1000Committed)
        assertTrue(summary.page1001Rejected)
        assertTrue(summary.partialRereadRecovered)
        assertEquals(3, summary.malformedFramesRejected)
        assertFalse(summary.releaseApproved)
    }
}
