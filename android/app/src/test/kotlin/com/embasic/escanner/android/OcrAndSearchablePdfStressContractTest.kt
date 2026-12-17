package com.embasic.escanner.android

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

class OcrAndSearchablePdfStressContractTest {

    private fun loadGoldenRows(): List<List<String>> {
        val stream = checkNotNull(
            javaClass.classLoader?.getResourceAsStream("ocr-searchable-pdf-stress-v1.tsv")
        ) { "Missing golden resource ocr-searchable-pdf-stress-v1.tsv" }
        return stream.bufferedReader().readLines()
            .filter { it.isNotBlank() && !it.startsWith("#") }
            .map { it.split("\t") }
    }

    @Test
    fun goldenWinAnsiLowConfidenceAnd1000pMemoryMatrixMatchesContract() {
        val rows = loadGoldenRows()
        assertEquals(15, rows.size)
        for (cols in rows) {
            assertEquals(13, cols.size)
            val confs = cols[8].split(',').map { it.trim().toInt() }
            val input = OcrAndSearchablePdfStressContract.OcrPdfStressInput(
                domain = OcrAndSearchablePdfStressContract.OcrPdfStressDomain.valueOf(cols[1]),
                platform = OcrAndSearchablePdfStressContract.OcrPdfStressPlatform.valueOf(cols[2]),
                pageCount = cols[3].toInt(),
                imgBytesPerPage = cols[4].toLong(),
                wordsPerPage = cols[5].toInt(),
                rawText = cols[6],
                expectedAscii = cols[7],
                wordConfidences = confs,
                strictMode = cols[9].toBooleanStrict()
            )
            val actual = OcrAndSearchablePdfStressContract.evaluateCase(input)
            assertEquals(cols[0], cols[10].toBooleanStrict(), actual.admitted)
            assertEquals(
                cols[0],
                OcrAndSearchablePdfStressContract.OcrPdfStressVerdict.valueOf(cols[11]),
                actual.verdict
            )
            assertEquals(cols[0], cols[12].toBooleanStrict(), actual.releaseApproved)
            assertFalse(actual.releaseApproved)
        }
    }

    @Test
    fun live1000PageStreamingEmissionMaintainsConstantO1WorkingSetAndCleanAscii() {
        val summary = OcrAndSearchablePdfStressContract.runLive1000PageStreamBenchmark()
        assertEquals(1000, summary.pagesStreamed)
        assertEquals(6000, summary.totalWordsEmitted)
        assertTrue(summary.allPagesInvisibleTr3)
        assertTrue(summary.allPagesAsciiClean)
        assertEquals(SearchablePdfTextLayerContract.PER_PAGE_INDEX_OVERHEAD_BYTES, summary.workingSetSlopeBytesPerPage)
        assertTrue(summary.peakMemoryUnder128Mb)
    }
}
