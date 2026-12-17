package com.embasic.escanner.android

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test
import java.io.IOException

class OfflineOcrContractTest {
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

    private fun makeBandFrame(w: Int, h: Int, pattern: String): ByteArray {
        val out = ByteArray(w * h * 4)
        for (y in 0 until h) {
            for (x in 0 until w) {
                val (r, g, b) = when (pattern) {
                    "BLANK_WHITE" -> Triple(248, 248, 248)
                    "SOLID_DARK" -> Triple(22, 22, 22)
                    "TWO_TEXT_LINES" -> {
                        val inInk = (x in 4..27) && ((y in 6..9) || (y in 18..21))
                        if (inInk) Triple(20, 20, 20) else Triple(245, 245, 245)
                    }
                    "SINGLE_HEADER_LINE" -> {
                        val inInk = (x in 4..27) && (y in 4..7)
                        if (inInk) Triple(20, 20, 20) else Triple(245, 245, 245)
                    }
                    else -> error("Unknown band pattern: $pattern")
                }
                val idx = (y * w + x) * 4
                out[idx] = r.toByte()
                out[idx + 1] = g.toByte()
                out[idx + 2] = b.toByte()
                out[idx + 3] = 255.toByte()
            }
        }
        return out
    }

    @Test fun sharedOcrGoldenCasesMatchStatusConfidenceAndReadingOrder() {
        val stream = javaClass.classLoader!!.getResourceAsStream("offline-ocr-v1.tsv")
            ?: error("Missing offline-ocr-v1.tsv golden fixture")
        var rows = 0
        stream.bufferedReader().useLines { lines ->
            for (line in lines.filter { it.isNotBlank() && !it.startsWith("#") }) {
                val cols = line.split('\t')
                assertEquals("Expected 11 columns: $line", 11, cols.size)
                val caseId = cols[0]
                val pageId = cols[1]
                val lang = OfflineOcrContract.OcrLanguageHint.parse(cols[2])!!
                val verdict = DocumentEdgeDetector.QualityVerdict.parse(cols[3])!!
                val strict = cols[4].toBoolean()
                val words = parseWords(cols[5])
                val expStatus = OfflineOcrContract.OcrAdmissionStatus.parse(cols[6])!!
                val expMean = cols[7].toInt()
                val expAdmitted = cols[8].toInt()
                val expRejected = cols[9].toInt()
                val expPlain = cols[10].replace("\\n", "\n")

                val actual = OfflineOcrContract.evaluatePageOcr(pageId, lang, verdict, words, strict)
                assertEquals(caseId, expStatus, actual.status)
                assertEquals(caseId, expMean, actual.meanConfidencePercent)
                assertEquals(caseId, expAdmitted, actual.admittedWordCount)
                assertEquals(caseId, expRejected, actual.rejectedWordCount)
                assertEquals(caseId, expPlain, actual.plainText)
                rows++
            }
        }
        assertEquals(8, rows)
    }

    @Test fun sharedTextBandGoldenMatchesAllFourSyntheticFrames() {
        val stream = javaClass.classLoader!!.getResourceAsStream("ocr-text-bands-v1.tsv")
            ?: error("Missing ocr-text-bands-v1.tsv golden fixture")
        var rows = 0
        stream.bufferedReader().useLines { lines ->
            for (line in lines.filter { it.isNotBlank() && !it.startsWith("#") }) {
                val cols = line.split('\t')
                assertEquals(6, cols.size)
                val w = cols[1].toInt()
                val h = cols[2].toInt()
                val bands = OfflineOcrContract.estimateCandidateTextBands(makeBandFrame(w, h, cols[3]), w, h)
                assertEquals(cols[0], cols[4].toInt(), bands.size)
                val encoded = bands.joinToString(";") {
                    "${it.topRow}-${it.bottomRow}:${it.topNorm}-${it.bottomNorm}:${it.inkDensityPercent}"
                }
                assertEquals(cols[0], cols[5], encoded)
                rows++
            }
        }
        assertEquals(4, rows)
    }

    @Test(expected = IOException::class)
    fun rejectsOutOfBoundsWordCoordinates() {
        OfflineOcrContract.OcrWord("bad", 500, 100, 400, 140, 90)
    }
}
