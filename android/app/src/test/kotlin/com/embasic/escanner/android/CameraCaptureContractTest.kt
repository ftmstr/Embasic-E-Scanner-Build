package com.embasic.escanner.android

import java.io.File
import java.io.IOException
import java.nio.file.Files
import java.security.MessageDigest
import org.junit.Assert.assertArrayEquals
import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Test

class CameraCaptureContractTest {
    private fun decodeHex(hex: String): ByteArray {
        val clean = hex.trim()
        val out = ByteArray(clean.length / 2)
        for (i in out.indices) {
            out[i] = clean.substring(i * 2, i * 2 + 2).toInt(16).toByte()
        }
        return out
    }

    @Test fun sharedGoldenFixtureMatchesAllAdmissionCases() {
        val input = javaClass.classLoader!!.getResourceAsStream("camera-capture-v1.tsv")
            ?: error("Missing shared golden fixture camera-capture-v1.tsv")
        var rows = 0
        input.bufferedReader().useLines { lines ->
            for (line in lines.filter { it.isNotBlank() && !it.startsWith("#") }) {
                val p = line.split('\t')
                assertEquals("Golden columns: $line", 10, p.size)
                val caseId = p[0]
                val format = CameraCaptureContract.CaptureFormat.parse(p[1])
                    ?: error("Unknown format: ${p[1]}")
                val flash = CameraCaptureContract.CaptureFlashMode.parse(p[2])
                    ?: error("Unknown flash: ${p[2]}")
                val nonce = p[3]
                val width = p[4].toInt()
                val height = p[5].toInt()
                val rotation = p[6].toInt()
                val byteLen = p[7].toInt()
                val header = decodeHex(p[8])
                val expected = p[9]

                val spec = CameraCaptureContract.CaptureRequestSpec(
                    captureNonce = nonce,
                    targetFormat = format,
                    flashMode = flash,
                    requestedRotationDegrees = rotation
                )
                if (expected == "ALLOW") {
                    val admitted = CameraCaptureContract.admitMetadataAndHeader(
                        spec = spec,
                        headerBytes = header,
                        declaredByteCount = byteLen,
                        widthPx = width,
                        heightPx = height
                    )
                    assertEquals(caseId, format, admitted.format)
                    assertEquals(caseId, byteLen, admitted.byteCount)
                } else {
                    try {
                        CameraCaptureContract.admitMetadataAndHeader(
                            spec = spec,
                            headerBytes = header,
                            declaredByteCount = byteLen,
                            widthPx = width,
                            heightPx = height
                        )
                        throw AssertionError("Rejected case $caseId was admitted")
                    } catch (_: IOException) {
                    }
                }
                rows++
            }
        }
        assertEquals(12, rows)
    }

    @Test fun bridgeCommitsValidatedCaptureAndCleansStage() {
        val root = Files.createTempDirectory("escanner-cap-bridge-").toFile()
        try {
            val cache = File(root, "cache").apply { mkdirs() }
            val originals = File(root, "originals")
            val payload = byteArrayOf(0xFF.toByte(), 0xD8.toByte(), 0xFF.toByte(), 0xE0.toByte(), 1, 2, 3, 4)
            val spec = CameraCaptureContract.CaptureRequestSpec(
                captureNonce = "cap-bridge-01",
                targetFormat = CameraCaptureContract.CaptureFormat.JPEG,
                flashMode = CameraCaptureContract.CaptureFlashMode.AUTO,
                requestedRotationDegrees = 90
            )

            val receipt = CapturePrivateStageBridge.commitCapturedBytes(
                cacheDir = cache,
                originalsDir = originals,
                spec = spec,
                payload = payload,
                widthPx = 1200,
                heightPx = 1600
            )

            assertTrue(receipt.originalFile.exists())
            assertTrue(receipt.originalFile.name.endsWith(".jpg"))
            assertArrayEquals(payload, Files.readAllBytes(receipt.originalFile.toPath()))
            val expectedSha = MessageDigest.getInstance("SHA-256").digest(payload)
                .joinToString("") { "%02x".format(it) }
            assertEquals(expectedSha, receipt.sha256Hex)
            val leftoverStages = File(cache, "escanner-image-stages").listFiles()?.toList().orEmpty()
            assertTrue("Stage files leaked: $leftoverStages", leftoverStages.isEmpty())
        } finally {
            root.walkBottomUp().forEach { it.delete() }
        }
    }

    @Test fun bridgeRejectsCorruptPayloadWithoutLeavingFiles() {
        val root = Files.createTempDirectory("escanner-cap-reject-").toFile()
        try {
            val cache = File(root, "cache").apply { mkdirs() }
            val originals = File(root, "originals").apply { mkdirs() }
            val badPayload = byteArrayOf(0x00, 0x01, 0x02, 0x03)
            val spec = CameraCaptureContract.CaptureRequestSpec(
                captureNonce = "cap-reject-01",
                targetFormat = CameraCaptureContract.CaptureFormat.PNG
            )
            try {
                CapturePrivateStageBridge.commitCapturedBytes(cache, originals, spec, badPayload, 640, 480)
                throw AssertionError("Corrupt PNG payload committed")
            } catch (_: IOException) {
            }
            assertEquals(0, originals.listFiles()?.size ?: 0)
            assertEquals(0, File(cache, "escanner-image-stages").listFiles()?.size ?: 0)
        } finally {
            root.walkBottomUp().forEach { it.delete() }
        }
    }
}
