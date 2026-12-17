package com.embasic.escanner.android

/**
 * Clean-room cross-platform stress contract for IMG-03 & IMG-04:
 * - TR/EN accented WinAnsi ASCII folding & PDF literal escaping
 * - Low-confidence OCR thresholds (minWord=55%, minPage=65%, strictMode guard)
 * - 1/20/100/500/1000-page Searchable PDF streaming & memory-leak working-set invariants
 *
 * Fail-closed: software stress contracts never approve device OCR / 1000p hardware QA (releaseApproved=false).
 */
internal object OcrAndSearchablePdfStressContract {

    val BENCHMARK_MILESTONES: List<Int> = listOf(1, 20, 100, 500, 1000)

    enum class OcrPdfStressDomain {
        WINANSI_FOLD_STRESS,
        LOW_CONFIDENCE_BOUNDARY,
        PDF_MEMORY_STREAM_STRESS
    }

    enum class OcrPdfStressPlatform {
        ANDROID,
        WINDOWS
    }

    enum class OcrPdfStressVerdict {
        PASS_WINANSI_TR_EN_FOLDED,
        PASS_OCR_EXACT_THRESHOLD_ACCEPTED,
        PASS_OCR_WITH_LOW_CONF_WARNINGS,
        PASS_STREAMING_MILESTONE_1_1000P,
        REJECTED_STRICT_LOW_CONF_WORD,
        REJECTED_PAGE_MEAN_BELOW_65,
        REJECTED_ALL_WORDS_BELOW_55,
        REJECTED_STREAMING_PDF_SIZE_CAP,
        REJECTED_STREAMING_MEMORY_CAP
    }

    data class OcrPdfStressInput(
        val domain: OcrPdfStressDomain,
        val platform: OcrPdfStressPlatform,
        val pageCount: Int,
        val imgBytesPerPage: Long,
        val wordsPerPage: Int,
        val rawText: String,
        val expectedAscii: String,
        val wordConfidences: List<Int>,
        val strictMode: Boolean
    )

    data class OcrPdfStressOutcome(
        val admitted: Boolean,
        val verdict: OcrPdfStressVerdict,
        val foldedAscii: String,
        val estimatedPeakMemBytes: Long,
        val releaseApproved: Boolean
    )

    data class Streaming1000pSummary(
        val pagesStreamed: Int,
        val totalWordsEmitted: Int,
        val allPagesInvisibleTr3: Boolean,
        val allPagesAsciiClean: Boolean,
        val workingSetSlopeBytesPerPage: Long,
        val peakMemoryUnder128Mb: Boolean
    )

    fun evaluateCase(input: OcrPdfStressInput): OcrPdfStressOutcome {
        if (input.domain == OcrPdfStressDomain.WINANSI_FOLD_STRESS) {
            val folded = SearchablePdfTextLayerContract.foldToPdfAsciiLiteral(input.rawText)
            check(folded == input.expectedAscii) {
                "WinAnsi fold mismatch: '$folded' != '${input.expectedAscii}'"
            }
            val words = listOf(
                OfflineOcrContract.OcrWord(input.rawText, 100, 100, 500, 145, input.wordConfidences.first())
            )
            val eval = OfflineOcrContract.evaluatePageOcr(
                pageId = "winansi-probe",
                languageHint = OfflineOcrContract.OcrLanguageHint.TR_EN,
                edgeQualityVerdict = DocumentEdgeDetector.QualityVerdict.ACCEPTABLE,
                words = words,
                strictMode = input.strictMode
            )
            val layer = SearchablePdfTextLayerContract.buildInvisibleTextContentStream(eval)
            check(layer.emitted && layer.contentStreamAscii.contains("($folded) Tj"))
            return OcrPdfStressOutcome(true, OcrPdfStressVerdict.PASS_WINANSI_TR_EN_FOLDED, folded, 0L, false)
        }

        if (input.domain == OcrPdfStressDomain.LOW_CONFIDENCE_BOUNDARY) {
            val words = input.wordConfidences.mapIndexed { idx, conf ->
                val left = 80 + idx * 180
                OfflineOcrContract.OcrWord("Kelime${idx + 1}", left, 100, left + 150, 145, conf)
            }
            val eval = OfflineOcrContract.evaluatePageOcr(
                pageId = "conf-probe",
                languageHint = OfflineOcrContract.OcrLanguageHint.TR_EN,
                edgeQualityVerdict = DocumentEdgeDetector.QualityVerdict.ACCEPTABLE,
                words = words,
                strictMode = input.strictMode
            )
            val layer = SearchablePdfTextLayerContract.buildInvisibleTextContentStream(eval)
            val verdict = when (eval.status) {
                OfflineOcrContract.OcrAdmissionStatus.ACCEPTED -> {
                    check(layer.emitted && layer.emittedWordCount == words.size)
                    OcrPdfStressVerdict.PASS_OCR_EXACT_THRESHOLD_ACCEPTED
                }
                OfflineOcrContract.OcrAdmissionStatus.ACCEPTED_WITH_WARNINGS -> {
                    check(layer.emitted && eval.rejectedWordCount > 0)
                    OcrPdfStressVerdict.PASS_OCR_WITH_LOW_CONF_WARNINGS
                }
                OfflineOcrContract.OcrAdmissionStatus.REJECTED_LOW_CONFIDENCE -> {
                    check(!layer.emitted && layer.emittedWordCount == 0)
                    val anyWordAdmissible = input.wordConfidences.any {
                        it >= OfflineOcrContract.DEFAULT_MIN_WORD_CONFIDENCE_PERCENT
                    }
                    when {
                        !anyWordAdmissible -> OcrPdfStressVerdict.REJECTED_ALL_WORDS_BELOW_55
                        input.strictMode && eval.rejectedWordCount > 0 -> OcrPdfStressVerdict.REJECTED_STRICT_LOW_CONF_WORD
                        else -> OcrPdfStressVerdict.REJECTED_PAGE_MEAN_BELOW_65
                    }
                }
                else -> error("Unexpected OCR status in boundary probe: ${eval.status}")
            }
            return OcrPdfStressOutcome(eval.status.isAdmitted, verdict, input.expectedAscii, 0L, false)
        }

        val budget = SearchablePdfTextLayerContract.planStreamingExportBudget(
            pageCount = input.pageCount,
            compressedImageBytesPerPage = input.imgBytesPerPage,
            ocrWordsPerPage = input.wordsPerPage
        )
        val verdict = when (budget.verdict) {
            SearchablePdfTextLayerContract.BudgetVerdict.ADMITTED ->
                OcrPdfStressVerdict.PASS_STREAMING_MILESTONE_1_1000P
            SearchablePdfTextLayerContract.BudgetVerdict.REJECTED_PDF_SIZE_LIMIT ->
                OcrPdfStressVerdict.REJECTED_STREAMING_PDF_SIZE_CAP
            SearchablePdfTextLayerContract.BudgetVerdict.REJECTED_MEMORY_BUDGET ->
                OcrPdfStressVerdict.REJECTED_STREAMING_MEMORY_CAP
            else -> error("Unexpected streaming budget verdict: ${budget.verdict}")
        }
        return OcrPdfStressOutcome(
            admitted = budget.admitted,
            verdict = verdict,
            foldedAscii = input.expectedAscii,
            estimatedPeakMemBytes = budget.estimatedPeakMemoryBytes,
            releaseApproved = false
        )
    }

    fun runLive1000PageStreamBenchmark(): Streaming1000pSummary {
        val sampleLabels = listOf("Şirket", "Fatura", "Ödeme", "Çözüm", "İmza", "Güncel")
        var totalWords = 0
        var allInvisible = true
        var allAscii = true

        for (page in 1..1000) {
            val words = sampleLabels.mapIndexed { idx, label ->
                val left = 80 + idx * 140
                OfflineOcrContract.OcrWord(label, left, 120, left + 110, 160, 88 + (page + idx) % 11)
            }
            val eval = OfflineOcrContract.evaluatePageOcr(
                pageId = "p-$page",
                languageHint = OfflineOcrContract.OcrLanguageHint.TR_EN,
                edgeQualityVerdict = DocumentEdgeDetector.QualityVerdict.ACCEPTABLE,
                words = words
            )
            val stream = SearchablePdfTextLayerContract.buildInvisibleTextContentStream(eval)
            if (!stream.emitted || !stream.contentStreamAscii.startsWith("BT\n3 Tr\n")) {
                allInvisible = false
            }
            if (stream.contentStreamAscii.any { it.code > 0x7E }) {
                allAscii = false
            }
            totalWords += stream.emittedWordCount
        }

        val b1 = SearchablePdfTextLayerContract.planStreamingExportBudget(1, 184_320L, 6)
        val b1000 = SearchablePdfTextLayerContract.planStreamingExportBudget(1000, 184_320L, 6)
        val slope = (b1000.estimatedPeakMemoryBytes - b1.estimatedPeakMemoryBytes) / 999L
        return Streaming1000pSummary(
            pagesStreamed = 1000,
            totalWordsEmitted = totalWords,
            allPagesInvisibleTr3 = allInvisible,
            allPagesAsciiClean = allAscii,
            workingSetSlopeBytesPerPage = slope,
            peakMemoryUnder128Mb = b1000.admitted &&
                b1000.estimatedPeakMemoryBytes <= SearchablePdfTextLayerContract.MAX_STREAMING_MEMORY_BYTES
        )
    }
}
