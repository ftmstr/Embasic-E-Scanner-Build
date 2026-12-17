package com.embasic.escanner.android

import java.io.File
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Test

class LegalCounselHandoffAndSigningPrecheckContractTest {

    private fun findGolden(): File {
        val candidates = listOf(
            File("tests/golden/legal-handoff-signing-precheck-v1.tsv"),
            File("../tests/golden/legal-handoff-signing-precheck-v1.tsv"),
            File("../../tests/golden/legal-handoff-signing-precheck-v1.tsv")
        )
        return candidates.first { it.isFile }
    }

    @Test
    fun allSixteenLegalHandoffAndSigningPrecheckTracesVerifyFailClosed() {
        var rows = 0
        findGolden().readLines().forEach { raw ->
            val line = raw.trim()
            if (line.isEmpty() || line.startsWith("#")) return@forEach
            val fields = line.split('\t')
            assertEquals(11, fields.size)
            val actual = LegalCounselHandoffAndSigningPrecheckContract.evaluateCase(
                LegalCounselHandoffAndSigningPrecheckContract.HandoffSigningInput(
                    domain = LegalCounselHandoffAndSigningPrecheckContract.Domain.parse(fields[1]),
                    platform = LegalCounselHandoffAndSigningPrecheckContract.Platform.parse(fields[2]),
                    rootLicenseState = fields[3],
                    noticePomState = fields[4],
                    signingState = fields[5],
                    hashPinsVerified = fields[6].toBooleanStrict(),
                    counselSigned = fields[7].toBooleanStrict()
                )
            )
            assertEquals(fields[0], fields[8].toBooleanStrict(), actual.bundleComplete)
            assertEquals(fields[0], fields[9].toBooleanStrict(), actual.signingReady)
            assertEquals(fields[0], LegalCounselHandoffAndSigningPrecheckContract.HandoffSigningVerdict.parse(fields[10]), actual.verdict)
            assertFalse(actual.liveRepoReleaseApproved)
            rows++
        }
        assertEquals(16, rows)
    }

    @Test
    fun liveRepoLegalAndSigningBaselineStaysNonApprovedWithoutRootLicenseOrPins() {
        val base = LegalCounselHandoffAndSigningPrecheckContract.evaluateLiveRepoBaseline()
        assertEquals(85, base.noticeTotal)
        assertEquals(42, base.pomTotal)
        assertEquals(1, base.buildToolsRedistCount)
        assertFalse(base.rootLicensePresentInRepo)
        assertFalse(base.hashPinsVerified)
        assertFalse(base.releaseApproved)
    }
}
