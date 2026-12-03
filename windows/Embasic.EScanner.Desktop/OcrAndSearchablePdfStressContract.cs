using System;
using System.Collections.Generic;
using System.Linq;

namespace Embasic.EScanner.Desktop;

internal enum OcrPdfStressDomain
{
    WINANSI_FOLD_STRESS,
    LOW_CONFIDENCE_BOUNDARY,
    PDF_MEMORY_STREAM_STRESS
}

internal enum OcrPdfStressPlatform
{
    ANDROID,
    WINDOWS
}

internal enum OcrPdfStressVerdict
{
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

internal sealed record OcrPdfStressInput(
    OcrPdfStressDomain Domain,
    OcrPdfStressPlatform Platform,
    int PageCount,
    long ImgBytesPerPage,
    int WordsPerPage,
    string RawText,
    string ExpectedAscii,
    IReadOnlyList<int> WordConfidences,
    bool StrictMode
);

internal sealed record OcrPdfStressOutcome(
    bool Admitted,
    OcrPdfStressVerdict Verdict,
    string FoldedAscii,
    long EstimatedPeakMemBytes,
    bool ReleaseApproved
);

internal sealed record Streaming1000pSummary(
    int PagesStreamed,
    int TotalWordsEmitted,
    bool AllPagesInvisibleTr3,
    bool AllPagesAsciiClean,
    long WorkingSetSlopeBytesPerPage,
    bool PeakMemoryUnder128Mb
);

internal static class OcrAndSearchablePdfStressContract
{
    internal static readonly IReadOnlyList<int> BenchmarkMilestones = new[] { 1, 20, 100, 500, 1000 };

    internal static bool TryParseDomain(string raw, out OcrPdfStressDomain domain)
        => Enum.TryParse(raw, ignoreCase: false, out domain);

    internal static bool TryParsePlatform(string raw, out OcrPdfStressPlatform platform)
        => Enum.TryParse(raw, ignoreCase: false, out platform);

    internal static bool TryParseVerdict(string raw, out OcrPdfStressVerdict verdict)
        => Enum.TryParse(raw, ignoreCase: false, out verdict);

    internal static OcrPdfStressOutcome EvaluateCase(OcrPdfStressInput input)
    {
        if (input.Domain == OcrPdfStressDomain.WINANSI_FOLD_STRESS)
        {
            string folded = SearchablePdfTextLayerContract.FoldToPdfAsciiLiteral(input.RawText);
            if (!string.Equals(folded, input.ExpectedAscii, StringComparison.Ordinal))
                throw new InvalidOperationException($"WinAnsi fold mismatch: '{folded}' != '{input.ExpectedAscii}'");

            var words = new[] { new OcrWord(input.RawText, 100, 100, 500, 145, input.WordConfidences[0]) };
            var eval = OfflineOcrContract.EvaluatePageOcr(
                "winansi-probe",
                OcrLanguageHint.TrEn,
                DocumentQualityVerdict.Acceptable,
                words,
                strictMode: input.StrictMode);
            var layer = SearchablePdfTextLayerContract.BuildInvisibleTextContentStream(eval);
            if (!layer.Emitted || !layer.ContentStreamAscii.Contains($"({folded}) Tj", StringComparison.Ordinal))
                throw new InvalidOperationException("Invisible text layer missing folded ASCII literal");
            return new OcrPdfStressOutcome(true, OcrPdfStressVerdict.PASS_WINANSI_TR_EN_FOLDED, folded, 0L, false);
        }

        if (input.Domain == OcrPdfStressDomain.LOW_CONFIDENCE_BOUNDARY)
        {
            var words = input.WordConfidences
                .Select((conf, idx) =>
                {
                    int left = 80 + idx * 180;
                    return new OcrWord($"Kelime{idx + 1}", left, 100, left + 150, 145, conf);
                })
                .ToList();

            var eval = OfflineOcrContract.EvaluatePageOcr(
                "conf-probe",
                OcrLanguageHint.TrEn,
                DocumentQualityVerdict.Acceptable,
                words,
                strictMode: input.StrictMode);
            var layer = SearchablePdfTextLayerContract.BuildInvisibleTextContentStream(eval);

            OcrPdfStressVerdict verdict;
            if (eval.Status == OcrAdmissionStatus.Accepted)
            {
                if (!layer.Emitted || layer.EmittedWordCount != words.Count)
                    throw new InvalidOperationException("Expected all words emitted on Accepted page");
                verdict = OcrPdfStressVerdict.PASS_OCR_EXACT_THRESHOLD_ACCEPTED;
            }
            else if (eval.Status == OcrAdmissionStatus.AcceptedWithWarnings)
            {
                if (!layer.Emitted || eval.RejectedWordCount <= 0)
                    throw new InvalidOperationException("Expected warning count > 0");
                verdict = OcrPdfStressVerdict.PASS_OCR_WITH_LOW_CONF_WARNINGS;
            }
            else if (eval.Status == OcrAdmissionStatus.RejectedLowConfidence)
            {
                if (layer.Emitted || layer.EmittedWordCount != 0)
                    throw new InvalidOperationException("Rejected OCR must emit zero text words");
                bool anyWordAdmissible = input.WordConfidences.Any(c => c >= OfflineOcrContract.DefaultMinWordConfidencePercent);
                if (!anyWordAdmissible)
                    verdict = OcrPdfStressVerdict.REJECTED_ALL_WORDS_BELOW_55;
                else if (input.StrictMode && eval.RejectedWordCount > 0)
                    verdict = OcrPdfStressVerdict.REJECTED_STRICT_LOW_CONF_WORD;
                else
                    verdict = OcrPdfStressVerdict.REJECTED_PAGE_MEAN_BELOW_65;
            }
            else
            {
                throw new InvalidOperationException($"Unexpected OCR status: {eval.Status}");
            }

            return new OcrPdfStressOutcome(eval.IsAdmitted, verdict, input.ExpectedAscii, 0L, false);
        }

        var budget = SearchablePdfTextLayerContract.PlanStreamingExportBudget(
            input.PageCount,
            input.ImgBytesPerPage,
            input.WordsPerPage);
        var streamVerdict = budget.Verdict switch
        {
            StreamingBudgetVerdict.Admitted => OcrPdfStressVerdict.PASS_STREAMING_MILESTONE_1_1000P,
            StreamingBudgetVerdict.RejectedPdfSizeLimit => OcrPdfStressVerdict.REJECTED_STREAMING_PDF_SIZE_CAP,
            StreamingBudgetVerdict.RejectedMemoryBudget => OcrPdfStressVerdict.REJECTED_STREAMING_MEMORY_CAP,
            _ => throw new InvalidOperationException($"Unexpected budget verdict: {budget.Verdict}")
        };
        return new OcrPdfStressOutcome(
            budget.Admitted,
            streamVerdict,
            input.ExpectedAscii,
            budget.EstimatedPeakMemoryBytes,
            false);
    }

    internal static Streaming1000pSummary RunLive1000PageStreamBenchmark()
    {
        string[] labels = { "Şirket", "Fatura", "Ödeme", "Çözüm", "İmza", "Güncel" };
        int totalWords = 0;
        bool allInvisible = true;
        bool allAscii = true;

        for (int page = 1; page <= 1000; page++)
        {
            var words = labels
                .Select((label, idx) =>
                {
                    int left = 80 + idx * 140;
                    return new OcrWord(label, left, 120, left + 110, 160, 88 + (page + idx) % 11);
                })
                .ToList();
            var eval = OfflineOcrContract.EvaluatePageOcr(
                $"p-{page}",
                OcrLanguageHint.TrEn,
                DocumentQualityVerdict.Acceptable,
                words);
            var stream = SearchablePdfTextLayerContract.BuildInvisibleTextContentStream(eval);
            if (!stream.Emitted || !stream.ContentStreamAscii.StartsWith("BT\n3 Tr\n", StringComparison.Ordinal))
                allInvisible = false;
            foreach (char ch in stream.ContentStreamAscii)
            {
                if (ch > 0x7E)
                {
                    allAscii = false;
                    break;
                }
            }
            totalWords += stream.EmittedWordCount;
        }

        var b1 = SearchablePdfTextLayerContract.PlanStreamingExportBudget(1, 184_320L, 6);
        var b1000 = SearchablePdfTextLayerContract.PlanStreamingExportBudget(1000, 184_320L, 6);
        long slope = (b1000.EstimatedPeakMemoryBytes - b1.EstimatedPeakMemoryBytes) / 999L;

        return new Streaming1000pSummary(
            PagesStreamed: 1000,
            TotalWordsEmitted: totalWords,
            AllPagesInvisibleTr3: allInvisible,
            AllPagesAsciiClean: allAscii,
            WorkingSetSlopeBytesPerPage: slope,
            PeakMemoryUnder128Mb: b1000.Admitted &&
                b1000.EstimatedPeakMemoryBytes <= SearchablePdfTextLayerContract.MaxStreamingMemoryBytes);
    }
}
