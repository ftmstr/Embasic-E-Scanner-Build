package com.embasic.escanner.android

import java.io.File
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

class CrossPlatformCaptureExportParityContractTest {
    private fun findGolden(): File {
        val candidates = listOf(
            File("tests/golden/capture-exif-export-parity-v1.tsv"),
            File("../tests/golden/capture-exif-export-parity-v1.tsv"),
            File("../../tests/golden/capture-exif-export-parity-v1.tsv")
        )
        return candidates.first { it.isFile }
    }

    @Test
    fun allSixteenGoldenCaptureExifExportCasesMatchContractAndFailClosed() {
        var count = 0
        findGolden().readLines().forEach { line ->
            val trimmed = line.trim()
            if (trimmed.isEmpty() || trimmed.startsWith("#")) return@forEach
            val fields = trimmed.split('\t')
            assertEquals(12, fields.size)
            val result = CrossPlatformCaptureExportParityContract.evaluateCase(
                CrossPlatformCaptureExportParityContract.ParityCaseInput(
                    domain = CrossPlatformCaptureExportParityContract.Domain.parse(fields[1]),
                    platform = CrossPlatformCaptureExportParityContract.Platform.parse(fields[2]),
                    exifTag = fields[3].toInt(),
                    width = fields[4].toInt(),
                    height = fields[5].toInt(),
                    rotationDegrees = fields[6].toInt(),
                    format = CrossPlatformCaptureExportParityContract.OutputFormat.parse(fields[7]),
                    payloadValid = fields[8].toBooleanStrict(),
                    mimeOk = fields[9].toBooleanStrict()
                )
            )
            assertEquals(fields[0], fields[10].toBooleanStrict(), result.admitted)
            assertEquals(fields[0], CrossPlatformCaptureExportParityContract.ParityVerdict.parse(fields[11]), result.verdict)
            assertTrue(result.originalShaPreserved)
            assertFalse(result.releaseApproved)
            count++
        }
        assertEquals(16, count)
    }

    @Test
    fun liveExif8OrientationsPngAlphaJpegWhiteMatteAndStagedPdfReopenVerify() {
        val summary = CrossPlatformCaptureExportParityContract.runLiveCrossPlatformMatrixCheck()
        assertEquals(8, summary.exifTagsVerified)
        assertTrue(summary.originalShasPreserved)
        assertTrue(summary.pngAlphaPreserved)
        assertTrue(summary.jpegWhiteMatteMatched)
        assertTrue(summary.stagedPdfReopenAccepted)
        assertTrue(summary.corruptPdfReopenRejected)
        assertFalse(summary.releaseApproved)
    }
}
