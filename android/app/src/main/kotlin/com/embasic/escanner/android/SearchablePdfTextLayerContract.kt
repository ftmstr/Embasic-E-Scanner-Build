package com.embasic.escanner.android

import java.io.IOException

/**
 * Clean-room zero-dependency Searchable PDF invisible text layer (PDF render mode 3 Tr)
 * and 1/20/100/500/1000-page streaming memory budget planner (IMG-04).
 * Produces bit-for-bit identical PDF operators and budgets to Windows `SearchablePdfTextLayerContract.cs`.
 */
internal object SearchablePdfTextLayerContract {
    const val A4_WIDTH_PT: Int = PdfRasterPlan.A4_WIDTH
    const val A4_HEIGHT_PT: Int = PdfRasterPlan.A4_HEIGHT
    const val MAX_BENCHMARK_PAGES: Int = 1_000
    const val MAX_PDF_BYTES: Long = 512L * 1024L * 1024L
    const val MAX_STREAMING_MEMORY_BYTES: Long = 128L * 1024L * 1024L
    const val SINGLE_PAGE_DECODE_SCRATCH_BYTES: Long = 24L * 1024L * 1024L
    const val PER_PAGE_INDEX_OVERHEAD_BYTES: Long = 1_024L
    const val FONT_OBJECT_DICT: String =
        "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>"

    enum class BudgetVerdict {
        ADMITTED,
        REJECTED_PAGE_LIMIT,
        REJECTED_INVALID_INPUT,
        REJECTED_PDF_SIZE_LIMIT,
        REJECTED_MEMORY_BUDGET;

        companion object {
            fun parse(raw: String?): BudgetVerdict? = when (raw?.trim()?.uppercase()) {
                "ADMITTED" -> ADMITTED
                "REJECTED_PAGE_LIMIT" -> REJECTED_PAGE_LIMIT
                "REJECTED_INVALID_INPUT" -> REJECTED_INVALID_INPUT
                "REJECTED_PDF_SIZE_LIMIT" -> REJECTED_PDF_SIZE_LIMIT
                "REJECTED_MEMORY_BUDGET" -> REJECTED_MEMORY_BUDGET
                else -> null
            }
        }
    }

    data class TextLayerResult(
        val emitted: Boolean,
        val emittedWordCount: Int,
        val contentStreamAscii: String
    )

    data class StreamingBudgetResult(
        val admitted: Boolean,
        val verdict: BudgetVerdict,
        val estimatedPdfBytes: Long,
        val estimatedPeakMemoryBytes: Long
    )

    fun foldToPdfAsciiLiteral(raw: String): String {
        val sb = StringBuilder(raw.length + 8)
        for (ch in raw) {
            val mapped = when (ch) {
                'ğ' -> 'g'; 'Ğ' -> 'G'
                'ş' -> 's'; 'Ş' -> 'S'
                'ı' -> 'i'; 'İ' -> 'I'
                'ç' -> 'c'; 'Ç' -> 'C'
                'ö' -> 'o'; 'Ö' -> 'O'
                'ü' -> 'u'; 'Ü' -> 'U'
                else -> ch
            }
            when {
                mapped == '\\' -> sb.append("\\\\")
                mapped == '(' -> sb.append("\\(")
                mapped == ')' -> sb.append("\\)")
                mapped.code in 0x20..0x7E -> sb.append(mapped)
                else -> sb.append('?')
            }
        }
        return sb.toString()
    }

    fun formatCentiPoints(centi: Long): String {
        val sign = if (centi < 0L) "-" else ""
        val av = kotlin.math.abs(centi)
        val whole = av / 100L
        val frac = (av % 100L).toInt().toString().padStart(2, '0')
        return "$sign$whole.$frac"
    }

    fun buildInvisibleTextContentStream(
        evaluation: OfflineOcrContract.OcrPageEvaluation,
        pageWidthPt: Int = A4_WIDTH_PT,
        pageHeightPt: Int = A4_HEIGHT_PT
    ): TextLayerResult {
        if (pageWidthPt <= 0 || pageHeightPt <= 0) {
            throw IOException("Invalid PDF page geometry: ${pageWidthPt}x${pageHeightPt}")
        }
        if (!evaluation.status.isAdmitted || evaluation.lines.isEmpty()) {
            return TextLayerResult(emitted = false, emittedWordCount = 0, contentStreamAscii = "")
        }

        val words = evaluation.lines.flatMap { it.words }
        if (words.isEmpty()) {
            return TextLayerResult(emitted = false, emittedWordCount = 0, contentStreamAscii = "")
        }

        val sb = StringBuilder(words.size * 48 + 32)
        sb.append("BT\n3 Tr\n")
        val wPt = pageWidthPt.toLong()
        val hPt = pageHeightPt.toLong()

        for (w in words) {
            val xCenti = (w.leftNorm.toLong() * wPt * 100L) / 1000L
            val yBotCenti = (hPt * 100L) - ((w.bottomNorm.toLong() * hPt * 100L) / 1000L)
            val heightCenti = (((w.bottomNorm - w.topNorm).toLong() * hPt * 100L) / 1000L).coerceAtLeast(100L)
            val fontCenti = ((heightCenti * 80L) / 100L).coerceIn(400L, 7200L)
            val yBaseCenti = (yBotCenti + (heightCenti * 15L) / 100L).coerceIn(0L, hPt * 100L)

            sb.append("/F1 ").append(formatCentiPoints(fontCenti)).append(" Tf\n")
            sb.append("1 0 0 1 ")
                .append(formatCentiPoints(xCenti))
                .append(' ')
                .append(formatCentiPoints(yBaseCenti))
                .append(" Tm (")
                .append(foldToPdfAsciiLiteral(w.text.trim()))
                .append(") Tj\n")
        }
        sb.append("ET\n")
        return TextLayerResult(
            emitted = true,
            emittedWordCount = words.size,
            contentStreamAscii = sb.toString()
        )
    }

    fun planStreamingExportBudget(
        pageCount: Int,
        compressedImageBytesPerPage: Long,
        ocrWordsPerPage: Int
    ): StreamingBudgetResult {
        if (pageCount < 1 || pageCount > MAX_BENCHMARK_PAGES) {
            return StreamingBudgetResult(false, BudgetVerdict.REJECTED_PAGE_LIMIT, 0L, 0L)
        }
        if (compressedImageBytesPerPage < 0L || ocrWordsPerPage < 0) {
            return StreamingBudgetResult(false, BudgetVerdict.REJECTED_INVALID_INPUT, 0L, 0L)
        }
        val textBytesPerPage = ocrWordsPerPage.toLong() * 42L + 64L
        val estPdfBytes = 512L + pageCount.toLong() * (compressedImageBytesPerPage + textBytesPerPage + 256L)
        val peakMemoryBytes = SINGLE_PAGE_DECODE_SCRATCH_BYTES +
            compressedImageBytesPerPage +
            textBytesPerPage +
            pageCount.toLong() * PER_PAGE_INDEX_OVERHEAD_BYTES

        if (estPdfBytes > MAX_PDF_BYTES) {
            return StreamingBudgetResult(false, BudgetVerdict.REJECTED_PDF_SIZE_LIMIT, estPdfBytes, peakMemoryBytes)
        }
        if (peakMemoryBytes > MAX_STREAMING_MEMORY_BYTES) {
            return StreamingBudgetResult(false, BudgetVerdict.REJECTED_MEMORY_BUDGET, estPdfBytes, peakMemoryBytes)
        }
        return StreamingBudgetResult(true, BudgetVerdict.ADMITTED, estPdfBytes, peakMemoryBytes)
    }
}
