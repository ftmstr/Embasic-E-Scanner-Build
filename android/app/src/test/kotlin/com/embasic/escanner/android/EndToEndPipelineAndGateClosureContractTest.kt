package com.embasic.escanner.android

import java.io.File
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

class EndToEndPipelineAndGateClosureContractTest {

    private fun findGolden(): File {
        val candidates = listOf(
            File("tests/golden/e2e-pipeline-gate-closure-v1.tsv"),
            File("../tests/golden/e2e-pipeline-gate-closure-v1.tsv"),
            File("../../tests/golden/e2e-pipeline-gate-closure-v1.tsv")
        )
        return candidates.first { it.isFile }
    }

    @Test
    fun allSixteenE2ePipelineAndGateClosureTracesVerifyFailClosed() {
        var rows = 0
        findGolden().readLines().forEach { raw ->
            val line = raw.trim()
            if (line.isEmpty() || line.startsWith("#")) return@forEach
            val fields = line.split('\t')
            assertEquals(12, fields.size)
            val outcome = EndToEndPipelineAndGateClosureContract.evaluateCase(
                EndToEndPipelineAndGateClosureContract.E2eScenarioInput(
                    domain = EndToEndPipelineAndGateClosureContract.Domain.parse(fields[1]),
                    platform = EndToEndPipelineAndGateClosureContract.Platform.parse(fields[2]),
                    pageCount = fields[3].toInt(),
                    exifTag = fields[4].toInt(),
                    filterName = fields[5],
                    ocrLang = fields[6],
                    pinOk = fields[7].toBooleanStrict(),
                    safOrJournalOk = fields[8].toBooleanStrict(),
                    externalPillarsCsv = fields[9]
                )
            )
            assertEquals(fields[0], fields[10].toBooleanStrict(), outcome.pipelinePassed)
            assertEquals(fields[0], EndToEndPipelineAndGateClosureContract.E2eGateVerdict.parse(fields[11]), outcome.verdict)
            assertFalse(outcome.liveRepoReleaseApproved)
            rows++
        }
        assertEquals(16, rows)
    }

    @Test
    fun liveRepoBaselineRemainsHardNoGoWithAllElevenGatesAndZeroPillars() {
        val summary = EndToEndPipelineAndGateClosureContract.evaluateLiveRepoBaseline()
        assertEquals(11, summary.hardGateCount)
        assertTrue(summary.pipelineSoftwareVerified)
        assertEquals(0, summary.externalPillarsSatisfied)
        assertFalse(summary.candidateForReview)
        assertFalse(summary.releaseApproved)
    }
}
