package com.embasic.escanner.android

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

class ImagingQuadAndWorkspaceStressContractTest {

    private fun loadGoldenRows(): List<List<String>> {
        val stream = checkNotNull(
            javaClass.classLoader?.getResourceAsStream("imaging-quad-workspace-stress-v1.tsv")
        ) { "Missing golden resource imaging-quad-workspace-stress-v1.tsv" }
        return stream.bufferedReader().readLines()
            .filter { it.isNotBlank() && !it.startsWith("#") }
            .map { it.split("\t") }
    }

    @Test
    fun goldenImagingQuadAndWorkspaceStressMatrixMatchesContract() {
        val rows = loadGoldenRows()
        assertEquals(15, rows.size)
        for (cols in rows) {
            assertEquals(12, cols.size)
            val input = ImagingQuadAndWorkspaceStressContract.StressCaseInput(
                domain = ImagingQuadAndWorkspaceStressContract.StressDomain.valueOf(cols[1]),
                platform = ImagingQuadAndWorkspaceStressContract.StressPlatform.valueOf(cols[2]),
                quadSpec = cols[3],
                inputWidth = cols[4].toInt(),
                inputHeight = cols[5].toInt(),
                filterMode = cols[6],
                edgeVerdict = DocumentEdgeDetector.QualityVerdict.valueOf(cols[7]),
                mutationCount = cols[8].toInt()
            )
            val actual = ImagingQuadAndWorkspaceStressContract.evaluateStressCase(input)
            assertEquals(cols[0], cols[9].toBooleanStrict(), actual.valid)
            assertEquals(
                cols[0],
                ImagingQuadAndWorkspaceStressContract.StressVerdict.valueOf(cols[10]),
                actual.verdict
            )
            assertEquals(cols[0], cols[11].toBooleanStrict(), actual.releaseApproved)
            assertFalse(actual.releaseApproved)
        }
    }

    @Test
    fun live65MutationHistoryStressRespectsMaxDepth50AndRoundtrips() {
        val summary = ImagingQuadAndWorkspaceStressContract.runLiveHistoryStress(
            pageCount = 20,
            mutations = 65
        )
        assertEquals(65, summary.mutationCount)
        assertEquals(50, summary.maxObservedUndoDepth)
        assertEquals(50, summary.undoStepsExecuted)
        assertEquals(50, summary.redoStepsExecuted)
        assertTrue(summary.allPagesIntactAfterRoundtrip)
        assertTrue(summary.outOfRangeDragRejected)
    }

    @Test
    fun allSixFiltersPreserveAlphaAndEdgeQuadBoundsAreEnforced() {
        // Invalid bowtie, tiny <5%, and out-of-bounds quads must return null from PageQuadRecipe.parse
        assertNull(PageQuadRecipe.parse("100,100;900,900;900,100;100,900"))
        assertNull(PageQuadRecipe.parse("100,100;250,100;250,250;100,250"))
        assertNull(PageQuadRecipe.parse("0,0;1005,0;1000,1000;0,1000"))

        val validQuad = PageQuadRecipe.parse("60,80;940,50;960,920;40,940")
        assertNotNull(validQuad)
        val downsampled = CropOutputPlan.measure(8000, 6000, PageQuadRecipe.FULL)
        assertTrue(downsampled.width <= 6000 && downsampled.height <= 6000)
        assertTrue(downsampled.width.toLong() * downsampled.height <= 12_000_000L)

        // Check all 6 enhancement modes preserve alpha channel and buffer length
        val sample = byteArrayOf(
            32, 48, 90, 200.toByte(),
            210.toByte(), 212.toByte(), 215.toByte(), 155.toByte(),
            120, 125, 130.toByte(), 255.toByte(),
            245.toByte(), 246.toByte(), 248.toByte(), 88
        )
        for (mode in ImagingQuadAndWorkspaceStressContract.ENHANCEMENT_MODES) {
            val filtered = PageFilterRecipe.applyRgba(sample, 2, 2, mode)
            assertEquals(sample.size, filtered.size)
            for (p in 0 until 4) {
                assertEquals(sample[p * 4 + 3], filtered[p * 4 + 3])
            }
        }
    }
}
