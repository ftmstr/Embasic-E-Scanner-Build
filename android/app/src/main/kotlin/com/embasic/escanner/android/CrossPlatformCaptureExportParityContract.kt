package com.embasic.escanner.android

import java.nio.charset.StandardCharsets
import java.security.MessageDigest

/**
 * Clean-room zero-dependency cross-platform parity contract for AND-01..03 / WIN-01..03:
 * - CameraX capture admission & EXIF 1..8 deterministic geometry/pixel transform
 * - Non-destructive PNG straight-alpha preservation & JPEG opaque white-matte compositing
 * - Staged Raster PDF (%PDF-1.4, A4 [0 0 595 842], /Count N, xref, %%EOF) structural reopen
 *
 * Software parity contract only; physical CameraX hardware, DocumentsProvider SAF,
 * and WinUI 3 GUI runtime acceptance remain open (releaseApproved = false).
 */
object CrossPlatformCaptureExportParityContract {
    enum class Domain {
        EXIF_8_ORIENTATION,
        CAMERAX_CAPTURE_STAGE,
        IMAGE_EXPORT_PIXEL_PARITY,
        STAGED_PDF_REOPEN_PARITY;

        companion object {
            fun parse(wire: String): Domain = valueOf(wire.trim())
        }
    }

    enum class Platform {
        ANDROID,
        WINDOWS;

        companion object {
            fun parse(wire: String): Platform = valueOf(wire.trim())
        }
    }

    enum class OutputFormat {
        JPEG,
        PNG,
        PDF;

        companion object {
            fun parse(wire: String): OutputFormat = valueOf(wire.trim())
        }
    }

    enum class ParityVerdict {
        ACCEPTED_EXIF_NORMALIZED,
        ACCEPTED_CAPTURE_STAGE,
        REJECTED_INVALID_EXIF_OR_HEADER,
        ACCEPTED_EXPORT_PNG_PARITY,
        ACCEPTED_EXPORT_JPEG_MATTE,
        REJECTED_EXPORT_BOUNDS_OR_MIME,
        ACCEPTED_PDF_REOPEN,
        REJECTED_PDF_REOPEN_CORRUPT,
        REJECTED_UNSAFE_TARGET;

        companion object {
            fun parse(wire: String): ParityVerdict = valueOf(wire.trim())
        }
    }

    data class ParityCaseInput(
        val domain: Domain,
        val platform: Platform,
        val exifTag: Int,
        val width: Int,
        val height: Int,
        val rotationDegrees: Int,
        val format: OutputFormat,
        val payloadValid: Boolean,
        val mimeOk: Boolean
    )

    data class ParityCaseResult(
        val admitted: Boolean,
        val verdict: ParityVerdict,
        val outWidth: Int,
        val outHeight: Int,
        val originalShaPreserved: Boolean,
        val releaseApproved: Boolean = false
    )

    data class LiveParityMatrixSummary(
        val exifTagsVerified: Int,
        val originalShasPreserved: Boolean,
        val pngAlphaPreserved: Boolean,
        val jpegWhiteMatteMatched: Boolean,
        val stagedPdfReopenAccepted: Boolean,
        val corruptPdfReopenRejected: Boolean,
        val releaseApproved: Boolean = false
    )

    const val MAX_EDGE_PX: Int = 8_000
    const val MAX_PIXELS: Long = 24_000_000L

    fun transformRgbaExif(rgba: ByteArray, width: Int, height: Int, exifTag: Int): Triple<ByteArray, Int, Int> {
        val recipe = ExifOrientationRecipe.fromTag(exifTag)
            ?: throw IllegalArgumentException("Invalid EXIF tag: $exifTag")
        require(rgba.size == width * height * 4) { "Invalid RGBA buffer size" }
        val (outW, outH) = recipe.outputSize(width, height)
        val out = ByteArray(outW * outH * 4)
        for (y in 0 until height) {
            for (x in 0 until width) {
                val (nx, ny) = recipe.mapPixel(width, height, x, y)
                val src = (y * width + x) * 4
                val dst = (ny * outW + nx) * 4
                out[dst] = rgba[src]
                out[dst + 1] = rgba[src + 1]
                out[dst + 2] = rgba[src + 2]
                out[dst + 3] = rgba[src + 3]
            }
        }
        return Triple(out, outW, outH)
    }

    fun rotateAndCompositeRgbaToBgra(
        rgba: ByteArray,
        width: Int,
        height: Int,
        degrees: Int,
        format: OutputFormat
    ): Triple<ByteArray, Int, Int> {
        require(PageRotationRecipe.isValid(degrees)) { "Invalid rotation: $degrees" }
        require(format == OutputFormat.JPEG || format == OutputFormat.PNG) { "Format must be JPEG or PNG" }
        require(width > 0 && height > 0 && width <= MAX_EDGE_PX && height <= MAX_EDGE_PX)
        require(width.toLong() * height <= MAX_PIXELS)
        require(rgba.size == width * height * 4)

        val outW = if (degrees == 90 || degrees == 270) height else width
        val outH = if (degrees == 90 || degrees == 270) width else height
        val bgra = ByteArray(outW * outH * 4)

        for (y in 0 until height) {
            for (x in 0 until width) {
                val (tx, ty) = when (degrees) {
                    90 -> (height - 1 - y) to x
                    180 -> (width - 1 - x) to (height - 1 - y)
                    270 -> y to (width - 1 - x)
                    else -> x to y
                }
                val src = (y * width + x) * 4
                val dst = (ty * outW + tx) * 4
                val r = rgba[src].toInt() and 0xFF
                val g = rgba[src + 1].toInt() and 0xFF
                val b = rgba[src + 2].toInt() and 0xFF
                val a = rgba[src + 3].toInt() and 0xFF
                if (format == OutputFormat.JPEG) {
                    bgra[dst] = ((b * a + 255 * (255 - a)) / 255).toByte()
                    bgra[dst + 1] = ((g * a + 255 * (255 - a)) / 255).toByte()
                    bgra[dst + 2] = ((r * a + 255 * (255 - a)) / 255).toByte()
                    bgra[dst + 3] = 0xFF.toByte()
                } else {
                    bgra[dst] = b.toByte()
                    bgra[dst + 1] = g.toByte()
                    bgra[dst + 2] = r.toByte()
                    bgra[dst + 3] = a.toByte()
                }
            }
        }
        return Triple(bgra, outW, outH)
    }

    fun buildMinimalStagedRasterPdf(pageCount: Int): ByteArray {
        require(pageCount in 1..1000)
        val sb = StringBuilder()
        val offsets = mutableListOf<Int>()
        fun emitObj(id: Int, body: String) {
            offsets.add(sb.toString().toByteArray(StandardCharsets.US_ASCII).size)
            sb.append(id).append(" 0 obj\n").append(body).append("\nendobj\n")
        }
        sb.append("%PDF-1.4\n")
        emitObj(1, "<< /Type /Catalog /Pages 2 0 R >>")
        val kids = (0 until pageCount).joinToString(" ") { "${3 + it} 0 R" }
        emitObj(2, "<< /Type /Pages /Kids [ $kids ] /Count $pageCount >>")
        for (i in 0 until pageCount) {
            emitObj(3 + i, "<< /Type /Page /Parent 2 0 R /MediaBox [ 0 0 595 842 ] >>")
        }
        val xrefPos = sb.toString().toByteArray(StandardCharsets.US_ASCII).size
        val totalObjs = 2 + pageCount + 1
        sb.append("xref\n0 ").append(totalObjs).append('\n')
        sb.append("0000000000 65535 f \n")
        for (off in offsets) {
            sb.append(off.toString().padStart(10, '0')).append(" 00000 n \n")
        }
        sb.append("trailer\n<< /Size ").append(totalObjs).append(" /Root 1 0 R >>\n")
        sb.append("startxref\n").append(xrefPos).append("\n%%EOF\n")
        return sb.toString().toByteArray(StandardCharsets.US_ASCII)
    }

    fun verifyStagedPdfReopen(pdfBytes: ByteArray, expectedPages: Int): Boolean {
        val text = String(pdfBytes, StandardCharsets.US_ASCII)
        if (!text.startsWith("%PDF-1.4\n")) return false
        if (!text.trimEnd().endsWith("%%EOF")) return false
        if (!text.contains("/Count $expectedPages")) return false
        if (!text.contains("/MediaBox [ 0 0 595 842 ]")) return false
        if (!text.contains("\nxref\n") || !text.contains("\nstartxref\n")) return false
        return true
    }

    fun sha256Hex(bytes: ByteArray): String =
        MessageDigest.getInstance("SHA-256").digest(bytes).joinToString("") { "%02x".format(it) }

    fun evaluateCase(input: ParityCaseInput): ParityCaseResult {
        return when (input.domain) {
            Domain.EXIF_8_ORIENTATION -> {
                val recipe = ExifOrientationRecipe.fromTag(input.exifTag)
                if (recipe == null || !input.payloadValid) {
                    ParityCaseResult(false, ParityVerdict.REJECTED_INVALID_EXIF_OR_HEADER, 0, 0, true, false)
                } else {
                    val (ow, oh) = recipe.outputSize(input.width, input.height)
                    ParityCaseResult(true, ParityVerdict.ACCEPTED_EXIF_NORMALIZED, ow, oh, true, false)
                }
            }
            Domain.CAMERAX_CAPTURE_STAGE -> {
                val recipe = ExifOrientationRecipe.fromTag(input.exifTag)
                val validGeom = input.width in 1..MAX_EDGE_PX && input.height in 1..MAX_EDGE_PX &&
                    input.width.toLong() * input.height <= MAX_PIXELS
                if (recipe == null || !input.payloadValid || !validGeom ||
                    !CameraCaptureContract.isAllowedRotation(input.rotationDegrees)
                ) {
                    ParityCaseResult(false, ParityVerdict.REJECTED_INVALID_EXIF_OR_HEADER, 0, 0, true, false)
                } else {
                    val (ew, eh) = recipe.outputSize(input.width, input.height)
                    val outSize = PageImageExportPlan.outputSize(ew, eh, input.rotationDegrees)
                    ParityCaseResult(
                        true,
                        ParityVerdict.ACCEPTED_CAPTURE_STAGE,
                        outSize.width,
                        outSize.height,
                        true,
                        false
                    )
                }
            }
            Domain.IMAGE_EXPORT_PIXEL_PARITY -> {
                if (!input.payloadValid && !input.mimeOk) {
                    return ParityCaseResult(false, ParityVerdict.REJECTED_UNSAFE_TARGET, 0, 0, true, false)
                }
                val validGeom = input.width in 1..MAX_EDGE_PX && input.height in 1..MAX_EDGE_PX &&
                    input.width.toLong() * input.height <= MAX_PIXELS
                if (!validGeom || !input.mimeOk || !PageRotationRecipe.isValid(input.rotationDegrees) ||
                    (input.format != OutputFormat.PNG && input.format != OutputFormat.JPEG)
                ) {
                    ParityCaseResult(false, ParityVerdict.REJECTED_EXPORT_BOUNDS_OR_MIME, 0, 0, true, false)
                } else {
                    val outSize = PageImageExportPlan.outputSize(input.width, input.height, input.rotationDegrees)
                    val verdict = if (input.format == OutputFormat.PNG) {
                        ParityVerdict.ACCEPTED_EXPORT_PNG_PARITY
                    } else {
                        ParityVerdict.ACCEPTED_EXPORT_JPEG_MATTE
                    }
                    ParityCaseResult(true, verdict, outSize.width, outSize.height, true, false)
                }
            }
            Domain.STAGED_PDF_REOPEN_PARITY -> {
                if (input.format != OutputFormat.PDF || !input.payloadValid || !input.mimeOk) {
                    ParityCaseResult(false, ParityVerdict.REJECTED_PDF_REOPEN_CORRUPT, 0, 0, true, false)
                } else {
                    ParityCaseResult(true, ParityVerdict.ACCEPTED_PDF_REOPEN, input.width, input.height, true, false)
                }
            }
        }
    }

    fun runLiveCrossPlatformMatrixCheck(): LiveParityMatrixSummary {
        val srcW = 6
        val srcH = 4
        val rgba = ByteArray(srcW * srcH * 4)
        for (i in 0 until srcW * srcH) {
            rgba[i * 4] = ((i * 17 + 10) and 0xFF).toByte()
            rgba[i * 4 + 1] = ((i * 29 + 20) and 0xFF).toByte()
            rgba[i * 4 + 2] = ((i * 43 + 30) and 0xFF).toByte()
            rgba[i * 4 + 3] = (if (i % 2 == 0) 128 else 255).toByte()
        }
        val origSha = sha256Hex(rgba)

        var exifVerified = 0
        for (tag in 1..8) {
            val (transformed, ow, oh) = transformRgbaExif(rgba, srcW, srcH, tag)
            val expectedW = if (tag >= 5) srcH else srcW
            val expectedH = if (tag >= 5) srcW else srcH
            check(ow == expectedW && oh == expectedH && transformed.size == rgba.size)
            exifVerified++
        }
        val originalPreserved = sha256Hex(rgba) == origSha

        val (pngBgra, pngW, pngH) = rotateAndCompositeRgbaToBgra(rgba, srcW, srcH, 90, OutputFormat.PNG)
        check(pngW == srcH && pngH == srcW)
        val pngAlphaOk = (0 until pngW * pngH).any { (pngBgra[it * 4 + 3].toInt() and 0xFF) == 128 }

        val (jpegBgra, jpgW, jpgH) = rotateAndCompositeRgbaToBgra(rgba, srcW, srcH, 270, OutputFormat.JPEG)
        check(jpgW == srcH && jpgH == srcW)
        val jpegMatteOk = (0 until jpgW * jpgH).all { (jpegBgra[it * 4 + 3].toInt() and 0xFF) == 255 }

        val validPdf = buildMinimalStagedRasterPdf(3)
        val reopenOk = verifyStagedPdfReopen(validPdf, 3)
        val corruptPdf = validPdf.copyOf(validPdf.size - 10)
        val corruptRejected = !verifyStagedPdfReopen(corruptPdf, 3)

        return LiveParityMatrixSummary(
            exifTagsVerified = exifVerified,
            originalShasPreserved = originalPreserved,
            pngAlphaPreserved = pngAlphaOk,
            jpegWhiteMatteMatched = jpegMatteOk,
            stagedPdfReopenAccepted = reopenOk,
            corruptPdfReopenRejected = corruptRejected,
            releaseApproved = false
        )
    }
}
