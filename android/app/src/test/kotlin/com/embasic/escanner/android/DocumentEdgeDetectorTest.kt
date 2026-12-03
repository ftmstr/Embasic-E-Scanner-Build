package com.embasic.escanner.android

import java.io.IOException
import kotlin.math.min
import org.junit.Assert.assertEquals
import org.junit.Test

class DocumentEdgeDetectorTest {
    private fun makeFrame(w: Int, h: Int, pattern: String): ByteArray {
        val buf = ByteArray(w * h * 4)
        for (y in 0 until h) {
            for (x in 0 until w) {
                val rgb = when (pattern) {
                    "CRISP_DOC" -> {
                        val inDoc = x in 4..(w - 5) && y in 4..(h - 5)
                        val isText = inDoc &&
                            (y == 9 || y == 10 || y == 14 || y == 15 || y == 19 || y == 20) &&
                            x in 8..(w - 9) &&
                            (x % 3 != 0)
                        when {
                            isText -> intArrayOf(30, 32, 36)
                            inDoc -> intArrayOf(238, 238, 240)
                            else -> intArrayOf(24, 28, 34)
                        }
                    }
                    "BLURRY_DOC" -> {
                        val dx = if (x in 3..(w - 4)) min(x - 3, (w - 4) - x) else -1
                        val dy = if (y in 3..(h - 4)) min(y - 3, (h - 4) - y) else -1
                        val d = min(dx, dy)
                        val v = when {
                            d < 0 -> 40
                            d == 0 -> 80
                            d == 1 -> 120
                            d == 2 -> 160
                            else -> 200
                        }
                        intArrayOf(v, v, v)
                    }
                    "CLIPPED_GLARE" -> {
                        if (x in 10..21 && y in 10..21) intArrayOf(210, 210, 210)
                        else intArrayOf(252, 252, 252)
                    }
                    "FLAT_GRAY" -> intArrayOf(128, 128, 128)
                    "SMALL_INSET" -> {
                        val inDoc = x in 6..(w - 7) && y in 7..(h - 6)
                        val isText = inDoc && (y % 4 == 0) && x in 9..(w - 10)
                        when {
                            isText -> intArrayOf(25, 25, 25)
                            inDoc -> intArrayOf(240, 240, 240)
                            else -> intArrayOf(30, 35, 40)
                        }
                    }
                    else -> error("Unknown pattern: $pattern")
                }
                val idx = (y * w + x) * 4
                buf[idx] = rgb[0].toByte()
                buf[idx + 1] = rgb[1].toByte()
                buf[idx + 2] = rgb[2].toByte()
                buf[idx + 3] = 255.toByte()
            }
        }
        return buf
    }

    @Test fun sharedGoldenFixtureMatchesAllEdgeAndQualityCases() {
        val input = javaClass.classLoader!!.getResourceAsStream("document-edge-v1.tsv")
            ?: error("Missing shared edge golden fixture document-edge-v1.tsv")
        var rows = 0
        input.bufferedReader().useLines { lines ->
            for (line in lines.filter { it.isNotBlank() && !it.startsWith("#") }) {
                val p = line.split('\t')
                assertEquals("Golden columns: $line", 11, p.size)
                val caseId = p[0]
                val w = p[1].toInt()
                val h = p[2].toInt()
                val pattern = p[3]
                val expectedDetected = p[4].toBoolean()
                val expectedQuad = p[5]
                val expectedSharp = p[6].toInt()
                val expectedContrast = p[7].toInt()
                val expectedClip = p[8].toInt()
                val expectedQuality = p[9].toInt()
                val expectedVerdict = DocumentEdgeDetector.QualityVerdict.parse(p[10])
                    ?: error("Unknown verdict: ${p[10]}")

                val result = DocumentEdgeDetector.analyzeRgba(makeFrame(w, h, pattern), w, h)
                assertEquals(caseId, expectedDetected, result.detected)
                assertEquals(caseId, expectedQuad, result.proposedQuad.encode())
                assertEquals(caseId, expectedSharp, result.sharpnessScore)
                assertEquals(caseId, expectedContrast, result.edgeContrastScore)
                assertEquals(caseId, expectedClip, result.highlightClipPercent)
                assertEquals(caseId, expectedQuality, result.qualityScore)
                assertEquals(caseId, expectedVerdict, result.verdict)
                rows++
            }
        }
        assertEquals(6, rows)
    }

    @Test fun invalidGeometryOrBufferRejected() {
        val bad = listOf(
            Triple(ByteArray(4), 0, 1),
            Triple(ByteArray(4), 1, 0),
            Triple(ByteArray(4), 8001, 1),
            Triple(ByteArray(3), 1, 1)
        )
        for ((buf, w, h) in bad) {
            try {
                DocumentEdgeDetector.analyzeRgba(buf, w, h)
                throw AssertionError("Invalid edge buffer accepted")
            } catch (_: IOException) {
            }
        }
    }
}
