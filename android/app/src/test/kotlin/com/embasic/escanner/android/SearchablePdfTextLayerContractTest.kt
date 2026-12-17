package com.embasic.escanner.android

import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Test

class SearchablePdfTextLayerContractTest {
    private fun parseWords(spec: String): List<OfflineOcrContract.OcrWord> {
        if (spec.isBlank()) return emptyList()
        return spec.split(';').map { entry ->
            val atIdx = entry.lastIndexOf('@')
            val text = entry.substring(0, atIdx)
            val rest = entry.substring(atIdx + 1)
            val colonIdx = rest.lastIndexOf(':')
            val coords = rest.substring(0, colonIdx).split(',').map { it.toInt() }
            val conf = rest.substring(colonIdx + 1).toInt()
            OfflineOcrContract.OcrWord(text, coords[0], coords[1], coords[2], coords[3], conf)
        }
    }

    @Test fun sharedSearchablePdfGoldenMatchesAllTextLayerCases() {
        val stream = javaClass.classLoader!!.getResourceAsStream("searchable-pdf-v1.tsv")
            ?: error("Missing searchable-pdf-v1.tsv fixture")
        var rows = 0
        stream.bufferedReader().useLines { lines ->
            for (line in lines.filter { it.isNotBlank() && !it.startsWith("#") }) {
                val cols = line.split('\t')
                assertEquals(11, cols.size)
                val caseId = cols[0]
                val eval = OfflineOcrContract.evaluatePageOcr(
                    pageId = cols[1],
                    languageHint = OfflineOcrContract.OcrLanguageHint.parse(cols[2])!!,
                    edgeQualityVerdict = DocumentEdgeDetector.QualityVerdict.parse(cols[3])!!,
                    words = parseWords(cols[5]),
                    strictMode = cols[4].toBoolean()
                )
                val layer = SearchablePdfTextLayerContract.buildInvisibleTextContentStream(eval)
                assertEquals(caseId, cols[6].toBoolean(), layer.emitted)
                assertEquals(caseId, cols[7].toInt(), layer.emittedWordCount)
                if (cols[6].toBoolean()) {
                    assertTrue(caseId, layer.contentStreamAscii.startsWith("BT\n3 Tr\n"))
                    assertTrue(caseId, layer.contentStreamAscii.endsWith("ET\n"))
                    if (cols[8].isNotEmpty()) assertTrue(caseId, layer.contentStreamAscii.contains(cols[8]))
                    if (cols[9].isNotEmpty()) assertTrue(caseId, layer.contentStreamAscii.contains(cols[9]))
                    if (cols[10].isNotEmpty()) assertTrue(caseId, layer.contentStreamAscii.contains(cols[10]))
                } else {
                    assertEquals(caseId, "", layer.contentStreamAscii)
                }
                rows++
            }
        }
        assertEquals(5, rows)
    }

    @Test fun sharedStreamingBudgetGoldenMatchesAllPageCounts() {
        val stream = javaClass.classLoader!!.getResourceAsStream("searchable-pdf-budget-v1.tsv")
            ?: error("Missing searchable-pdf-budget-v1.tsv fixture")
        var rows = 0
        stream.bufferedReader().useLines { lines ->
            for (line in lines.filter { it.isNotBlank() && !it.startsWith("#") }) {
                val cols = line.split('\t')
                assertEquals(8, cols.size)
                val caseId = cols[0]
                val actual = SearchablePdfTextLayerContract.planStreamingExportBudget(
                    pageCount = cols[1].toInt(),
                    compressedImageBytesPerPage = cols[2].toLong(),
                    ocrWordsPerPage = cols[3].toInt()
                )
                assertEquals(caseId, cols[4].toBoolean(), actual.admitted)
                assertEquals(caseId, SearchablePdfTextLayerContract.BudgetVerdict.parse(cols[5]), actual.verdict)
                assertEquals(caseId, cols[6].toLong(), actual.estimatedPdfBytes)
                assertEquals(caseId, cols[7].toLong(), actual.estimatedPeakMemoryBytes)
                rows++
            }
        }
        assertEquals(7, rows)
    }
}
