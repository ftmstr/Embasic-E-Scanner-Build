package com.embasic.escanner.android

import java.io.IOException
import kotlin.math.abs
import kotlin.math.max

/**
 * Pure integer RGBA document boundary & Laplacian sharpness/glare detector (IMG-01).
 * Uses identical luminance, 3x3 Sobel gradient, and 3x3 Laplacian arithmetic to
 * Windows DocumentEdgeDetector.cs so proposed PageQuadRecipe coordinates match bit-for-bit.
 */
internal object DocumentEdgeDetector {
    const val MAX_DIMENSION_PX: Int = 8_000
    const val MAX_PIXELS: Long = 24_000_000L

    enum class QualityVerdict {
        ACCEPTABLE,
        BLURRY,
        LOW_CONTRAST,
        CLIPPED;

        companion object {
            fun parse(wire: String?): QualityVerdict? = when (wire?.trim()?.uppercase()) {
                "ACCEPTABLE" -> ACCEPTABLE
                "BLURRY" -> BLURRY
                "LOW_CONTRAST" -> LOW_CONTRAST
                "CLIPPED" -> CLIPPED
                else -> null
            }
        }
    }

    data class DetectionResult(
        val detected: Boolean,
        val proposedQuad: PageQuadRecipe,
        val sharpnessScore: Int,
        val edgeContrastScore: Int,
        val highlightClipPercent: Int,
        val qualityScore: Int,
        val verdict: QualityVerdict
    )

    fun analyzeRgba(rgba: ByteArray, width: Int, height: Int): DetectionResult {
        if (width <= 0 || height <= 0 || width > MAX_DIMENSION_PX || height > MAX_DIMENSION_PX) {
            throw IOException("Görsel boyutları kenar analizi sınırları dışında: ${width}x${height}")
        }
        val pixels = width.toLong() * height.toLong()
        if (pixels <= 0L || pixels > MAX_PIXELS) {
            throw IOException("Görsel piksel bütçesi kenar analizi için aşıldı: $pixels")
        }
        val expectedBytes = (pixels * 4L).toInt()
        if (rgba.size != expectedBytes) {
            throw IOException("RGBA arabellek boyutu uyumsuz: ${rgba.size} != $expectedBytes")
        }

        val sx = max(1, width / 128)
        val sy = max(1, height / 128)
        val gw = (width + sx - 1) / sx
        val gh = (height + sy - 1) / sy
        val lum = IntArray(gw * gh)
        var clipped = 0

        for (gy in 0 until gh) {
            val py = gy * sy
            val rowOffset = gy * gw
            for (gx in 0 until gw) {
                val px = gx * sx
                val i = (py * width + px) * 4
                val r = rgba[i].toInt() and 0xFF
                val g = rgba[i + 1].toInt() and 0xFF
                val b = rgba[i + 2].toInt() and 0xFF
                val l = (77 * r + 150 * g + 29 * b + 128) shr 8
                lum[rowOffset + gx] = l
                if (l >= 248) clipped++
            }
        }

        val clipPercent = (clipped * 100) / (gw * gh)
        if (gw < 3 || gh < 3) {
            return DetectionResult(
                detected = false,
                proposedQuad = PageQuadRecipe.FULL,
                sharpnessScore = 0,
                edgeContrastScore = 0,
                highlightClipPercent = clipPercent,
                qualityScore = 0,
                verdict = if (clipPercent >= 75) QualityVerdict.CLIPPED else QualityVerdict.LOW_CONTRAST
            )
        }

        val interior = (gw - 2).toLong() * (gh - 2).toLong()
        val mags = IntArray(gw * gh)
        var maxSobel = 0
        var sumLap = 0L

        for (gy in 1 until (gh - 1)) {
            val prevRow = (gy - 1) * gw
            val curRow = gy * gw
            val nextRow = (gy + 1) * gw
            for (gx in 1 until (gw - 1)) {
                val l00 = lum[prevRow + gx - 1]
                val l01 = lum[prevRow + gx]
                val l02 = lum[prevRow + gx + 1]
                val l10 = lum[curRow + gx - 1]
                val l11 = lum[curRow + gx]
                val l12 = lum[curRow + gx + 1]
                val l20 = lum[nextRow + gx - 1]
                val l21 = lum[nextRow + gx]
                val l22 = lum[nextRow + gx + 1]

                val sobelX = -l00 + l02 - 2 * l10 + 2 * l12 - l20 + l22
                val sobelY = -l00 - 2 * l01 - l02 + l20 + 2 * l21 + l22
                val mag = abs(sobelX) + abs(sobelY)
                mags[curRow + gx] = mag
                if (mag > maxSobel) maxSobel = mag

                val lap = abs(4 * l11 - l01 - l21 - l10 - l12)
                sumLap += lap.toLong()
            }
        }

        val edgeContrast = ((maxSobel.toLong() * 100L) / 600L).toInt().coerceIn(0, 100)
        val sharpness = ((sumLap * 100L) / (interior * 80L)).toInt().coerceIn(0, 100)

        val thresh = max(64, maxSobel / 4)
        var minX = gw
        var maxX = -1
        var minY = gh
        var maxY = -1
        var strongCount = 0

        for (gy in 1 until (gh - 1)) {
            val curRow = gy * gw
            for (gx in 1 until (gw - 1)) {
                if (mags[curRow + gx] >= thresh) {
                    strongCount++
                    if (gx < minX) minX = gx
                    if (gx > maxX) maxX = gx
                    if (gy < minY) minY = gy
                    if (gy > maxY) maxY = gy
                }
            }
        }

        var quad = PageQuadRecipe.INSET
        var detected = false
        if (maxSobel >= 64 && strongCount >= 4 && edgeContrast >= 20) {
            val left = ((minX * 1000) / (gw - 1)).coerceIn(0, 1000)
            val right = ((maxX * 1000) / (gw - 1)).coerceIn(0, 1000)
            val top = ((minY * 1000) / (gh - 1)).coerceIn(0, 1000)
            val bottom = ((maxY * 1000) / (gh - 1)).coerceIn(0, 1000)
            val parsed = PageQuadRecipe.parse("$left,$top;$right,$top;$right,$bottom;$left,$bottom")
            if (parsed != null) {
                quad = parsed
                detected = true
            }
        }

        val glarePenalty = max(0, clipPercent - 35)
        val quality = ((sharpness * 60 + edgeContrast * 40) / 100 - glarePenalty).coerceIn(0, 100)
        val verdict = when {
            clipPercent >= 75 -> QualityVerdict.CLIPPED
            edgeContrast < 20 || !detected -> QualityVerdict.LOW_CONTRAST
            sharpness < 30 -> QualityVerdict.BLURRY
            else -> QualityVerdict.ACCEPTABLE
        }

        return DetectionResult(
            detected = detected,
            proposedQuad = quad,
            sharpnessScore = sharpness,
            edgeContrastScore = edgeContrast,
            highlightClipPercent = clipPercent,
            qualityScore = quality,
            verdict = verdict
        )
    }
}
