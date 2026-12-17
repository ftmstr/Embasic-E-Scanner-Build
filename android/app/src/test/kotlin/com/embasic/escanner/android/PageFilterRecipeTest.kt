package com.embasic.escanner.android

import java.io.IOException
import org.junit.Assert.assertArrayEquals
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Test

class PageFilterRecipeTest {
    @Test fun sharedGoldenFixtureMatchesAllSevenFilterModes() {
        val input = javaClass.classLoader!!.getResourceAsStream("page-filter-v1.tsv")
            ?: error("Missing shared filter golden fixture page-filter-v1.tsv")
        var rows = 0
        input.bufferedReader().useLines { lines ->
            for (line in lines.filter { it.isNotBlank() && !it.startsWith("#") }) {
                val p = line.split('\t')
                assertEquals("Golden columns: $line", 10, p.size)
                val mode = PageFilterRecipe.parse(p[1]) ?: error("Unknown mode: ${p[1]}")
                val src = byteArrayOf(
                    p[2].toInt().toByte(),
                    p[3].toInt().toByte(),
                    p[4].toInt().toByte(),
                    p[5].toInt().toByte()
                )
                val expected = byteArrayOf(
                    p[6].toInt().toByte(),
                    p[7].toInt().toByte(),
                    p[8].toInt().toByte(),
                    p[9].toInt().toByte()
                )
                val actual = PageFilterRecipe.applyRgba(src, 1, 1, mode)
                assertArrayEquals("Mismatch for ${p[0]} / ${p[1]}", expected, actual)
                rows++
            }
        }
        assertEquals(42, rows)
    }

    @Test fun originalPreservesSourceBytesImmutably() {
        val src = byteArrayOf(12, 34, 56, 78, 90.toByte(), 120, 200.toByte(), 255.toByte())
        val out = PageFilterRecipe.applyRgba(src, 2, 1, PageFilterRecipe.Mode.ORIGINAL)
        assertArrayEquals(src, out)
        out[0] = 99
        assertEquals(12, src[0].toInt() and 0xFF)
    }

    @Test fun parseHandlesNullAndRejectsUnknownWireMode() {
        assertEquals(PageFilterRecipe.Mode.ORIGINAL, PageFilterRecipe.parse(null))
        assertEquals(PageFilterRecipe.Mode.RECEIPT, PageFilterRecipe.parse(" receipt "))
        assertNull(PageFilterRecipe.parse("SEPIA"))
    }

    @Test fun invalidGeometryOrCorruptBufferRejected() {
        val badCases = listOf(
            Triple(byteArrayOf(0, 0, 0, 0), 0, 1),
            Triple(byteArrayOf(0, 0, 0, 0), 1, 0),
            Triple(byteArrayOf(0, 0, 0, 0), 8001, 1),
            Triple(byteArrayOf(0, 0, 0), 1, 1)
        )
        for ((buf, w, h) in badCases) {
            try {
                PageFilterRecipe.applyRgba(buf, w, h, PageFilterRecipe.Mode.DOCUMENT)
                throw AssertionError("Rejected filter buffer accepted")
            } catch (_: IOException) {
            }
        }
    }
}
