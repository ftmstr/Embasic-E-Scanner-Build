using System.Text;

namespace Embasic.EScanner.Desktop;

internal enum StreamingBudgetVerdict
{
    Admitted,
    RejectedPageLimit,
    RejectedInvalidInput,
    RejectedPdfSizeLimit,
    RejectedMemoryBudget
}

internal sealed record SearchableTextLayerResult(
    bool Emitted,
    int EmittedWordCount,
    string ContentStreamAscii);

internal sealed record StreamingPdfBudgetResult(
    bool Admitted,
    StreamingBudgetVerdict Verdict,
    long EstimatedPdfBytes,
    long EstimatedPeakMemoryBytes);

internal static class SearchablePdfTextLayerContract
{
    internal const int A4WidthPt = 595;
    internal const int A4HeightPt = 842;
    internal const int MaxBenchmarkPages = 1_000;
    internal const long MaxPdfBytes = 512L * 1024L * 1024L;
    internal const long MaxStreamingMemoryBytes = 128L * 1024L * 1024L;
    internal const long SinglePageDecodeScratchBytes = 24L * 1024L * 1024L;
    internal const long PerPageIndexOverheadBytes = 1_024L;
    internal const string FontObjectDict =
        "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>";

    internal static bool TryParseBudgetVerdict(string? raw, out StreamingBudgetVerdict verdict)
    {
        switch (raw?.Trim().ToUpperInvariant())
        {
            case "ADMITTED": verdict = StreamingBudgetVerdict.Admitted; return true;
            case "REJECTED_PAGE_LIMIT": verdict = StreamingBudgetVerdict.RejectedPageLimit; return true;
            case "REJECTED_INVALID_INPUT": verdict = StreamingBudgetVerdict.RejectedInvalidInput; return true;
            case "REJECTED_PDF_SIZE_LIMIT": verdict = StreamingBudgetVerdict.RejectedPdfSizeLimit; return true;
            case "REJECTED_MEMORY_BUDGET": verdict = StreamingBudgetVerdict.RejectedMemoryBudget; return true;
            default: verdict = StreamingBudgetVerdict.RejectedInvalidInput; return false;
        }
    }

    internal static string FoldToPdfAsciiLiteral(string raw)
    {
        var sb = new StringBuilder(raw.Length + 8);
        foreach (char ch in raw)
        {
            char mapped = ch switch
            {
                'ğ' => 'g', 'Ğ' => 'G',
                'ş' => 's', 'Ş' => 'S',
                'ı' => 'i', 'İ' => 'I',
                'ç' => 'c', 'Ç' => 'C',
                'ö' => 'o', 'Ö' => 'O',
                'ü' => 'u', 'Ü' => 'U',
                _ => ch,
            };
            if (mapped == '\\') sb.Append("\\\\");
            else if (mapped == '(') sb.Append("\\(");
            else if (mapped == ')') sb.Append("\\)");
            else if (mapped >= 0x20 && mapped <= 0x7E) sb.Append(mapped);
            else sb.Append('?');
        }
        return sb.ToString();
    }

    internal static string FormatCentiPoints(long centi)
    {
        string sign = centi < 0 ? "-" : string.Empty;
        long av = Math.Abs(centi);
        long whole = av / 100L;
        int frac = (int)(av % 100L);
        return $"{sign}{whole}.{frac:D2}";
    }

    internal static SearchableTextLayerResult BuildInvisibleTextContentStream(
        OcrPageEvaluation evaluation,
        int pageWidthPt = A4WidthPt,
        int pageHeightPt = A4HeightPt)
    {
        if (pageWidthPt <= 0 || pageHeightPt <= 0)
            throw new InvalidDataException($"Invalid PDF page geometry: {pageWidthPt}x{pageHeightPt}");
        if (!evaluation.IsAdmitted || evaluation.Lines.Count == 0)
            return new SearchableTextLayerResult(false, 0, string.Empty);

        var words = evaluation.Lines.SelectMany(l => l.Words).ToList();
        if (words.Count == 0)
            return new SearchableTextLayerResult(false, 0, string.Empty);

        var sb = new StringBuilder(words.Count * 48 + 32);
        sb.Append("BT\n3 Tr\n");
        long wPt = pageWidthPt;
        long hPt = pageHeightPt;

        foreach (var w in words)
        {
            long xCenti = (w.LeftNorm * wPt * 100L) / 1000L;
            long yBotCenti = (hPt * 100L) - ((w.BottomNorm * hPt * 100L) / 1000L);
            long heightCenti = Math.Max(100L, ((w.BottomNorm - w.TopNorm) * hPt * 100L) / 1000L);
            long fontCenti = Math.Clamp((heightCenti * 80L) / 100L, 400L, 7200L);
            long yBaseCenti = Math.Clamp(yBotCenti + (heightCenti * 15L) / 100L, 0L, hPt * 100L);

            sb.Append("/F1 ").Append(FormatCentiPoints(fontCenti)).Append(" Tf\n");
            sb.Append("1 0 0 1 ")
                .Append(FormatCentiPoints(xCenti))
                .Append(' ')
                .Append(FormatCentiPoints(yBaseCenti))
                .Append(" Tm (")
                .Append(FoldToPdfAsciiLiteral(w.Text))
                .Append(") Tj\n");
        }
        sb.Append("ET\n");
        return new SearchableTextLayerResult(true, words.Count, sb.ToString());
    }

    internal static StreamingPdfBudgetResult PlanStreamingExportBudget(
        int pageCount,
        long compressedImageBytesPerPage,
        int ocrWordsPerPage)
    {
        if (pageCount < 1 || pageCount > MaxBenchmarkPages)
            return new StreamingPdfBudgetResult(false, StreamingBudgetVerdict.RejectedPageLimit, 0, 0);
        if (compressedImageBytesPerPage < 0 || ocrWordsPerPage < 0)
            return new StreamingPdfBudgetResult(false, StreamingBudgetVerdict.RejectedInvalidInput, 0, 0);

        long textBytesPerPage = ocrWordsPerPage * 42L + 64L;
        long estPdfBytes = 512L + pageCount * (compressedImageBytesPerPage + textBytesPerPage + 256L);
        long peakMemBytes = SinglePageDecodeScratchBytes +
                            compressedImageBytesPerPage +
                            textBytesPerPage +
                            pageCount * PerPageIndexOverheadBytes;

        if (estPdfBytes > MaxPdfBytes)
            return new StreamingPdfBudgetResult(false, StreamingBudgetVerdict.RejectedPdfSizeLimit, estPdfBytes, peakMemBytes);
        if (peakMemBytes > MaxStreamingMemoryBytes)
            return new StreamingPdfBudgetResult(false, StreamingBudgetVerdict.RejectedMemoryBudget, estPdfBytes, peakMemBytes);
        return new StreamingPdfBudgetResult(true, StreamingBudgetVerdict.Admitted, estPdfBytes, peakMemBytes);
    }
}
