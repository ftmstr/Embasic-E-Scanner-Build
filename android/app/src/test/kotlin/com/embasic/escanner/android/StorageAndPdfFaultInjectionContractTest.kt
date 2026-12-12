package com.embasic.escanner.android

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Assert.fail
import org.junit.Test
import java.io.ByteArrayInputStream
import java.io.ByteArrayOutputStream
import java.io.File
import java.io.IOException
import java.io.InputStream
import java.io.OutputStream
import java.nio.file.Files

class StorageAndPdfFaultInjectionContractTest {

    private fun loadGoldenRows(): List<List<String>> {
        val stream = checkNotNull(
            javaClass.classLoader?.getResourceAsStream("storage-pdf-fault-injection-v1.tsv")
        ) { "Missing golden resource storage-pdf-fault-injection-v1.tsv" }
        return stream.bufferedReader().readLines()
            .filter { it.isNotBlank() && !it.startsWith("#") }
            .map { it.split("\t") }
    }

    @Test
    fun goldenFaultInjectionMatrixMatchesContract() {
        val rows = loadGoldenRows()
        assertEquals(14, rows.size)
        for (cols in rows) {
            assertEquals(13, cols.size)
            val input = StorageAndPdfFaultInjectionContract.FaultSimulationInput(
                domain = StorageAndPdfFaultInjectionContract.FaultDomain.valueOf(cols[1]),
                platform = StorageAndPdfFaultInjectionContract.TargetPlatform.valueOf(cols[2]),
                pageCount = cols[3].toInt(),
                peakHeapMb = cols[4].toInt(),
                heapLimitMb = cols[5].toInt(),
                injectedFault = StorageAndPdfFaultInjectionContract.InjectedFault.valueOf(cols[6]),
                stageShaMatched = cols[7].toBooleanStrict(),
                orphanSwept = cols[8].toBooleanStrict()
            )
            val actual = StorageAndPdfFaultInjectionContract.evaluateFaultSimulation(input)
            assertEquals(
                cols[0],
                StorageAndPdfFaultInjectionContract.RecoveryVerdict.valueOf(cols[9]),
                actual.verdict
            )
            assertEquals(cols[0], cols[10].toBooleanStrict(), actual.targetPreserved)
            assertEquals(cols[0], cols[11].toBooleanStrict(), actual.tokenRegrantBlocked)
            assertEquals(cols[0], cols[12].toBooleanStrict(), actual.releaseApproved)
            assertFalse(actual.releaseApproved)
        }
    }

    @Test
    fun verifiedSafPdfTransferRejectsCloseFailureAndStaleReadbackWithoutClaimingSuccess() {
        val tempDir = Files.createTempDirectory("saf-fault-sim").toFile()
        try {
            val staged = File(tempDir, "staged-100p.pdf")
            staged.writeBytes("%PDF-1.4\n%100p-synthetic-payload\n%%EOF\n".toByteArray())
            val outBuffer = ByteArrayOutputStream()

            // Close failure fault injection
            try {
                VerifiedSafPdfTransfer.copyAndVerify(
                    staged = staged,
                    openTarget = {
                        object : OutputStream() {
                            override fun write(b: Int) { outBuffer.write(b) }
                            override fun close() { throw IOException("injected close fault") }
                        }
                    },
                    reopenTarget = { ByteArrayInputStream(outBuffer.toByteArray()) }
                )
                fail("Expected IOException on output close fault")
            } catch (expected: IOException) {
                assertTrue(expected.message?.contains("injected close fault") == true)
            }

            // Stale readback fault injection (previous shorter destination content returned)
            val sink = ByteArrayOutputStream()
            try {
                VerifiedSafPdfTransfer.copyAndVerify(
                    staged = staged,
                    openTarget = { sink },
                    reopenTarget = { ByteArrayInputStream("STALE_OLD_TARGET".toByteArray()) }
                )
                fail("Expected IOException on stale SAF readback")
            } catch (expected: IOException) {
                assertTrue(expected.message?.contains("SHA-256") == true)
            }
        } finally {
            tempDir.deleteRecursively()
        }
    }
}
