package com.embasic.escanner.android

import java.io.IOException

/**
 * Clean-room zero-dependency offline local OCR contract, reading-order layout normalizer,
 * integer RGBA text-band projection analyzer, and fail-closed low-confidence guard (IMG-03).
 * Produces bit-for-bit identical output to Windows `OfflineOcrContract.cs`.
 */
internal object OfflineOcrContract {
    const val DEFAULT_MIN_WORD_CONFIDENCE_PERCENT: Int = 55
    const val DEFAULT_MIN_PAGE_CONFIDENCE_PERCENT: Int = 65
    const val MAX_WORDS_PER_PAGE: Int = 5_000
    const val MAX_TEXT_BYTES: Int = 262_144
    const val LINE_BAND_TOLERANCE_NORM: Int = 12
    const val MAX_DIMENSION_PX: Int = 8_000
    const val MAX_PIXELS: Long = 24_000_000L

    enum class OcrLanguageHint {
        AUTO,
        TR,
        EN,
        TR_EN;

        companion object {
            fun parse(raw: String?): OcrLanguageHint? = when (raw?.trim()?.uppercase()) {
                "AUTO" -> AUTO
                "TR" -> TR
                "EN" -> EN
                "TR_EN" -> TR_EN
                else -> null
            }
        }
    }

    enum class OcrAdmissionStatus {
        ACCEPTED,
        ACCEPTED_WITH_WARNINGS,
        REJECTED_BLURRY_INPUT,
        REJECTED_EMPTY_TEXT,
        REJECTED_LOW_CONFIDENCE;

        val isAdmitted: Boolean
            get() = this == ACCEPTED || this == ACCEPTED_WITH_WARNINGS

        companion object {
            fun parse(raw: String?): OcrAdmissionStatus? = when (raw?.trim()?.uppercase()) {
                "ACCEPTED" -> ACCEPTED
                "ACCEPTED_WITH_WARNINGS" -> ACCEPTED_WITH_WARNINGS
                "REJECTED_BLURRY_INPUT" -> REJECTED_BLURRY_INPUT
                "REJECTED_EMPTY_TEXT" -> REJECTED_EMPTY_TEXT
                "REJECTED_LOW_CONFIDENCE" -> REJECTED_LOW_CONFIDENCE
                else -> null
            }
        }
    }

    data class OcrWord(
        val text: String,
        val leftNorm: Int,
        val topNorm: Int,
        val rightNorm: Int,
        val bottomNorm: Int,
        val confidencePercent: Int
    ) {
        init {
            val cleaned = text.trim()
            if (cleaned.isEmpty()) throw IOException("OCR word text cannot be blank")
            if (cleaned.any { it.code < 0x20 || it.code == 0x7F || it == '|' || it == '\t' }) {
                throw IOException("OCR word contains unsupported control or delimiter character")
            }
            if (leftNorm !in 0..999 || rightNorm !in (leftNorm + 1)..1000) {
                throw IOException("Invalid OCR horizontal bounds: $leftNorm..$rightNorm")
            }
            if (topNorm !in 0..999 || bottomNorm !in (topNorm + 1)..1000) {
                throw IOException("Invalid OCR vertical bounds: $topNorm..$bottomNorm")
            }
            if (confidencePercent !in 0..100) {
                throw IOException("Invalid OCR confidence percent: $confidencePercent")
            }
        }
    }

    data class OcrLine(
        val lineIndex: Int,
        val words: List<OcrWord>,
        val leftNorm: Int,
        val topNorm: Int,
        val rightNorm: Int,
        val bottomNorm: Int,
        val meanConfidencePercent: Int
    ) {
        val text: String
            get() = words.joinToString(" ") { it.text.trim() }
    }

    data class OcrPageEvaluation(
        val pageId: String,
        val languageHint: OcrLanguageHint,
        val status: OcrAdmissionStatus,
        val lines: List<OcrLine>,
        val plainText: String,
        val meanConfidencePercent: Int,
        val admittedWordCount: Int,
        val rejectedWordCount: Int
    )

    data class TextLineBand(
        val topRow: Int,
        val bottomRow: Int,
        val topNorm: Int,
        val bottomNorm: Int,
        val inkDensityPercent: Int
    )

    fun evaluatePageOcr(
        pageId: String,
        languageHint: OcrLanguageHint,
        edgeQualityVerdict: DocumentEdgeDetector.QualityVerdict,
        words: List<OcrWord>,
        strictMode: Boolean = false,
        minWordConfidence: Int = DEFAULT_MIN_WORD_CONFIDENCE_PERCENT,
        minPageConfidence: Int = DEFAULT_MIN_PAGE_CONFIDENCE_PERCENT
    ): OcrPageEvaluation {
        if (pageId.isBlank() || pageId.contains('|') || pageId.contains('\n')) {
            throw IOException("Invalid OCR pageId")
        }
        if (minWordConfidence !in 0..100 || minPageConfidence !in 0..100) {
            throw IOException("Invalid OCR confidence threshold")
        }
        if (words.size > MAX_WORDS_PER_PAGE) {
            throw IOException("OCR word budget exceeded: ${words.size}")
        }

        if (edgeQualityVerdict == DocumentEdgeDetector.QualityVerdict.BLURRY ||
            edgeQualityVerdict == DocumentEdgeDetector.QualityVerdict.LOW_CONTRAST
        ) {
            return OcrPageEvaluation(
                pageId = pageId,
                languageHint = languageHint,
                status = OcrAdmissionStatus.REJECTED_BLURRY_INPUT,
                lines = emptyList(),
                plainText = "",
                meanConfidencePercent = 0,
                admittedWordCount = 0,
                rejectedWordCount = 0
            )
        }

        if (words.isEmpty()) {
            return OcrPageEvaluation(
                pageId = pageId,
                languageHint = languageHint,
                status = OcrAdmissionStatus.REJECTED_EMPTY_TEXT,
                lines = emptyList(),
                plainText = "",
                meanConfidencePercent = 0,
                admittedWordCount = 0,
                rejectedWordCount = 0
            )
        }

        val admitted = ArrayList<OcrWord>(words.size)
        var rejectedCount = 0
        for (w in words) {
            if (w.confidencePercent >= minWordConfidence) {
                admitted.add(w)
            } else {
                rejectedCount++
            }
        }

        if (admitted.isEmpty()) {
            return OcrPageEvaluation(
                pageId = pageId,
                languageHint = languageHint,
                status = OcrAdmissionStatus.REJECTED_LOW_CONFIDENCE,
                lines = emptyList(),
                plainText = "",
                meanConfidencePercent = 0,
                admittedWordCount = 0,
                rejectedWordCount = rejectedCount
            )
        }

        if (strictMode && rejectedCount > 0) {
            return OcrPageEvaluation(
                pageId = pageId,
                languageHint = languageHint,
                status = OcrAdmissionStatus.REJECTED_LOW_CONFIDENCE,
                lines = emptyList(),
                plainText = "",
                meanConfidencePercent = 0,
                admittedWordCount = 0,
                rejectedWordCount = rejectedCount
            )
        }

        val admittedSum = admitted.sumOf { it.confidencePercent }
        val admittedMean = admittedSum / admitted.size
        if (admittedMean < minPageConfidence) {
            return OcrPageEvaluation(
                pageId = pageId,
                languageHint = languageHint,
                status = OcrAdmissionStatus.REJECTED_LOW_CONFIDENCE,
                lines = emptyList(),
                plainText = "",
                meanConfidencePercent = 0,
                admittedWordCount = 0,
                rejectedWordCount = words.size
            )
        }

        val lines = buildNormalizedLines(admitted)
        val plainText = lines.joinToString("\n") { it.text }
        if (plainText.toByteArray(Charsets.UTF_8).size > MAX_TEXT_BYTES) {
            throw IOException("OCR page UTF-8 byte budget exceeded")
        }

        val finalStatus = if (rejectedCount > 0) {
            OcrAdmissionStatus.ACCEPTED_WITH_WARNINGS
        } else {
            OcrAdmissionStatus.ACCEPTED
        }

        return OcrPageEvaluation(
            pageId = pageId,
            languageHint = languageHint,
            status = finalStatus,
            lines = lines,
            plainText = plainText,
            meanConfidencePercent = admittedMean,
            admittedWordCount = admitted.size,
            rejectedWordCount = rejectedCount
        )
    }

    fun buildNormalizedLines(words: List<OcrWord>): List<OcrLine> {
        if (words.isEmpty()) return emptyList()
        val sorted = words.sortedWith(
            compareBy<OcrWord> { it.topNorm }
                .thenBy { it.leftNorm }
                .thenBy { it.text.trim() }
        )
        val buckets = ArrayList<MutableList<OcrWord>>()
        for (word in sorted) {
            val lastBucket = buckets.lastOrNull()
            if (lastBucket != null) {
                val anchorTop = lastBucket[0].topNorm
                if (kotlin.math.abs(word.topNorm - anchorTop) <= LINE_BAND_TOLERANCE_NORM) {
                    lastBucket.add(word)
                    continue
                }
            }
            buckets.add(mutableListOf(word))
        }
        val lines = ArrayList<OcrLine>(buckets.size)
        for ((idx, bucket) in buckets.withIndex()) {
            val lineWords = bucket.sortedWith(
                compareBy<OcrWord> { it.leftNorm }
                    .thenBy { it.topNorm }
                    .thenBy { it.text.trim() }
            )
            var minL = 1000
            var minT = 1000
            var maxR = 0
            var maxB = 0
            var confSum = 0
            for (w in lineWords) {
                if (w.leftNorm < minL) minL = w.leftNorm
                if (w.topNorm < minT) minT = w.topNorm
                if (w.rightNorm > maxR) maxR = w.rightNorm
                if (w.bottomNorm > maxB) maxB = w.bottomNorm
                confSum += w.confidencePercent
            }
            lines.add(
                OcrLine(
                    lineIndex = idx,
                    words = lineWords,
                    leftNorm = minL,
                    topNorm = minT,
                    rightNorm = maxR,
                    bottomNorm = maxB,
                    meanConfidencePercent = confSum / lineWords.size
                )
            )
        }
        return lines
    }

    fun estimateCandidateTextBands(rgba: ByteArray, width: Int, height: Int): List<TextLineBand> {
        if (width <= 0 || height <= 0 || width > MAX_DIMENSION_PX || height > MAX_DIMENSION_PX) {
            throw IOException("OCR band detection dimensions out of bounds: ${width}x${height}")
        }
        val pixels = width.toLong() * height.toLong()
        if (pixels <= 0L || pixels > MAX_PIXELS) {
            throw IOException("OCR band detection pixel budget exceeded: $pixels")
        }
        val expectedBytes = (pixels * 4L).toInt()
        if (rgba.size != expectedBytes) {
            throw IOException("OCR RGBA buffer length mismatch: ${rgba.size} != $expectedBytes")
        }
        val lum = IntArray(width * height)
        var totalLum = 0L
        for (i in 0 until width * height) {
            val idx = i * 4
            val r = rgba[idx].toInt() and 0xFF
            val g = rgba[idx + 1].toInt() and 0xFF
            val b = rgba[idx + 2].toInt() and 0xFF
            val l = (299 * r + 587 * g + 114 * b) / 1000
            lum[i] = l
            totalLum += l.toLong()
        }
        val meanLum = (totalLum / pixels).toInt()
        val rowActive = BooleanArray(height)
        val rowInkCounts = IntArray(height)
        for (y in 0 until height) {
            var ink = 0
            val base = y * width
            for (x in 0 until width) {
                if (lum[base + x] + 40 <= meanLum) {
                    ink++
                }
            }
            rowInkCounts[y] = ink
            val pct = (ink * 100) / width
            rowActive[y] = pct in 15..85
        }
        val bands = ArrayList<TextLineBand>()
        var y = 0
        while (y < height) {
            if (!rowActive[y]) {
                y++
                continue
            }
            val start = y
            var inkSum = 0
            while (y < height && rowActive[y]) {
                inkSum += rowInkCounts[y]
                y++
            }
            val end = y - 1
            val bandRows = end - start + 1
            if (bandRows >= 2) {
                bands.add(
                    TextLineBand(
                        topRow = start,
                        bottomRow = end,
                        topNorm = (start * 1000) / height,
                        bottomNorm = ((end + 1) * 1000) / height,
                        inkDensityPercent = (inkSum * 100) / (bandRows * width)
                    )
                )
            }
        }
        return bands
    }

    fun encodeSummary(eval: OcrPageEvaluation): String {
        val wordTokens = eval.lines.flatMap { it.words }.joinToString(";") { w ->
            "${w.text.trim()}@${w.leftNorm},${w.topNorm},${w.rightNorm},${w.bottomNorm}:${w.confidencePercent}"
        }
        return listOf(
            "OCR1",
            eval.pageId,
            eval.languageHint.name,
            eval.status.name,
            eval.meanConfidencePercent.toString(),
            eval.admittedWordCount.toString(),
            eval.rejectedWordCount.toString(),
            wordTokens
        ).joinToString("|")
    }
}
