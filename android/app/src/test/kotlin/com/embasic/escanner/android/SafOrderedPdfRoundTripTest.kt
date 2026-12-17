package com.embasic.escanner.android

import java.io.File
import java.nio.file.Files
import java.security.MessageDigest
import org.junit.Assert.assertArrayEquals
import org.junit.Assert.assertEquals
import org.junit.Test

/** JVM file-backed provider simulation with real PDF syntax and distinct page content. */
class SafOrderedPdfRoundTripTest {
    private fun document(count: Int): ByteArray {
        val pdf = StringBuilder("%PDF-1.4\n")
        val offsets = mutableListOf<Int>()
        fun obj(body: String) {
            offsets.add(pdf.length)
            pdf.append("${offsets.size} 0 obj\n$body\nendobj\n")
        }
        obj("<< /Type /Catalog /Pages 2 0 R >>")
        val kids = (0 until count).joinToString(" ") { "${3 + 2 * it} 0 R" }
        obj("<< /Type /Pages /Kids [$kids] /Count $count >>")
        repeat(count) { index ->
            val content = "0 0 0 rg\n${index + 10} 20 40 50 re f\n"
            obj("<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Resources << >> /Contents ${4 + 2 * index} 0 R >>")
            obj("<< /Length ${content.length} >>\nstream\n${content}endstream")
        }
        val xref = pdf.length
        pdf.append("xref\n0 ${offsets.size + 1}\n0000000000 65535 f \n")
        offsets.forEach { pdf.append(it.toString().padStart(10, '0')).append(" 00000 n \n") }
        pdf.append("trailer\n<< /Size ${offsets.size + 1} /Root 1 0 R >>\nstartxref\n$xref\n%%EOF\n")
        return pdf.toString().toByteArray(Charsets.US_ASCII)
    }

    @Test fun realPdfSyntaxSurvivesFileBackedProviderRoundTrip() {
        val directory = Files.createTempDirectory("ordered-pdf").toFile()
        try {
            for (count in listOf(1, 20, 100)) {
                val staged = File(directory, "source.pdf")
                val target = File(directory, "target.pdf")
                val original = document(count)
                staged.writeBytes(original)
                target.writeBytes(ByteArray(original.size + 100))
                val receipt = VerifiedSafPdfTransfer.copyAndVerify(staged,
                    { target.outputStream() }, { target.inputStream() })
                val reopened = target.readBytes()
                assertEquals(original.size.toLong(), receipt.bytes)
                assertArrayEquals(original, reopened)
                val expectedSha = MessageDigest.getInstance("SHA-256").digest(original)
                    .joinToString("") { "%02x".format(it.toInt() and 255) }
                assertEquals(expectedSha, receipt.sha256)
                val pdf = reopened.toString(Charsets.US_ASCII)
                val kids = (0 until count).joinToString(" ") { "${3 + 2 * it} 0 R" }
                assertEquals(kids, pdf.substringAfter("/Kids [").substringBefore("]"))
                assertEquals(count, Regex("/MediaBox \\[0 0 595 842\\]").findAll(pdf).count())
                val contents = Regex("(?m)^(\\d+) 20 40 50 re f$").findAll(pdf)
                    .map { it.groupValues[1].toInt() }.toList()
                assertEquals((10 until 10 + count).toList(), contents)
            }
        } finally {
            directory.deleteRecursively()
        }
    }
}
