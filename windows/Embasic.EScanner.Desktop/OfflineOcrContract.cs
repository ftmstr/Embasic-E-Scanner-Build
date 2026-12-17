namespace Embasic.EScanner.Desktop;

internal enum OcrLanguageHint
{
    Auto,
    Tr,
    En,
    TrEn
}

internal enum OcrAdmissionStatus
{
    Accepted,
    AcceptedWithWarnings,
    RejectedBlurryInput,
    RejectedEmptyText,
    RejectedLowConfidence
}

internal sealed record OcrWord
{
    internal string Text { get; }
    internal int LeftNorm { get; }
    internal int TopNorm { get; }
    internal int RightNorm { get; }
    internal int BottomNorm { get; }
    internal int ConfidencePercent { get; }

    internal OcrWord(
        string text,
        int leftNorm,
        int topNorm,
        int rightNorm,
        int bottomNorm,
        int confidencePercent)
    {
        string cleaned = (text ?? string.Empty).Trim();
        if (cleaned.Length == 0)
            throw new InvalidDataException("OCR word text cannot be blank");
        foreach (char c in cleaned)
        {
            if (c < 0x20 || c == 0x7F || c == '|' || c == '\t')
                throw new InvalidDataException("OCR word contains unsupported control or delimiter character");
        }
        if (leftNorm < 0 || leftNorm > 999 || rightNorm <= leftNorm || rightNorm > 1000)
            throw new InvalidDataException($"Invalid OCR horizontal bounds: {leftNorm}..{rightNorm}");
        if (topNorm < 0 || topNorm > 999 || bottomNorm <= topNorm || bottomNorm > 1000)
            throw new InvalidDataException($"Invalid OCR vertical bounds: {topNorm}..{bottomNorm}");
        if (confidencePercent < 0 || confidencePercent > 100)
            throw new InvalidDataException($"Invalid OCR confidence percent: {confidencePercent}");

        Text = cleaned;
        LeftNorm = leftNorm;
        TopNorm = topNorm;
        RightNorm = rightNorm;
        BottomNorm = bottomNorm;
        ConfidencePercent = confidencePercent;
    }
}

internal sealed record OcrLine(
    int LineIndex,
    IReadOnlyList<OcrWord> Words,
    int LeftNorm,
    int TopNorm,
    int RightNorm,
    int BottomNorm,
    int MeanConfidencePercent)
{
    internal string Text => string.Join(" ", Words.Select(w => w.Text));
}

internal sealed record OcrPageEvaluation(
    string PageId,
    OcrLanguageHint LanguageHint,
    OcrAdmissionStatus Status,
    IReadOnlyList<OcrLine> Lines,
    string PlainText,
    int MeanConfidencePercent,
    int AdmittedWordCount,
    int RejectedWordCount)
{
    internal bool IsAdmitted =>
        Status == OcrAdmissionStatus.Accepted || Status == OcrAdmissionStatus.AcceptedWithWarnings;
}

internal sealed record TextLineBand(
    int TopRow,
    int BottomRow,
    int TopNorm,
    int BottomNorm,
    int InkDensityPercent);

internal static class OfflineOcrContract
{
    internal const int DefaultMinWordConfidencePercent = 55;
    internal const int DefaultMinPageConfidencePercent = 65;
    internal const int MaxWordsPerPage = 5_000;
    internal const int MaxTextBytes = 262_144;
    internal const int LineBandToleranceNorm = 12;
    internal const int MaxDimensionPx = 8_000;
    internal const long MaxPixels = 24_000_000L;

    internal static bool TryParseLanguageHint(string? raw, out OcrLanguageHint hint)
    {
        switch (raw?.Trim().ToUpperInvariant())
        {
            case "AUTO": hint = OcrLanguageHint.Auto; return true;
            case "TR": hint = OcrLanguageHint.Tr; return true;
            case "EN": hint = OcrLanguageHint.En; return true;
            case "TR_EN": hint = OcrLanguageHint.TrEn; return true;
            default: hint = OcrLanguageHint.Auto; return false;
        }
    }

    internal static bool TryParseAdmissionStatus(string? raw, out OcrAdmissionStatus status)
    {
        switch (raw?.Trim().ToUpperInvariant())
        {
            case "ACCEPTED": status = OcrAdmissionStatus.Accepted; return true;
            case "ACCEPTED_WITH_WARNINGS": status = OcrAdmissionStatus.AcceptedWithWarnings; return true;
            case "REJECTED_BLURRY_INPUT": status = OcrAdmissionStatus.RejectedBlurryInput; return true;
            case "REJECTED_EMPTY_TEXT": status = OcrAdmissionStatus.RejectedEmptyText; return true;
            case "REJECTED_LOW_CONFIDENCE": status = OcrAdmissionStatus.RejectedLowConfidence; return true;
            default: status = OcrAdmissionStatus.RejectedEmptyText; return false;
        }
    }

    internal static string WireName(this OcrLanguageHint hint) => hint switch
    {
        OcrLanguageHint.Auto => "AUTO",
        OcrLanguageHint.Tr => "TR",
        OcrLanguageHint.En => "EN",
        OcrLanguageHint.TrEn => "TR_EN",
        _ => "AUTO",
    };

    internal static string WireName(this OcrAdmissionStatus status) => status switch
    {
        OcrAdmissionStatus.Accepted => "ACCEPTED",
        OcrAdmissionStatus.AcceptedWithWarnings => "ACCEPTED_WITH_WARNINGS",
        OcrAdmissionStatus.RejectedBlurryInput => "REJECTED_BLURRY_INPUT",
        OcrAdmissionStatus.RejectedEmptyText => "REJECTED_EMPTY_TEXT",
        OcrAdmissionStatus.RejectedLowConfidence => "REJECTED_LOW_CONFIDENCE",
        _ => "REJECTED_EMPTY_TEXT",
    };

    internal static OcrPageEvaluation EvaluatePageOcr(
        string pageId,
        OcrLanguageHint languageHint,
        DocumentQualityVerdict edgeQualityVerdict,
        IReadOnlyList<OcrWord> words,
        bool strictMode = false,
        int minWordConfidence = DefaultMinWordConfidencePercent,
        int minPageConfidence = DefaultMinPageConfidencePercent)
    {
        if (string.IsNullOrWhiteSpace(pageId) || pageId.Contains('|') || pageId.Contains('\n'))
            throw new InvalidDataException("Invalid OCR pageId");
        if (minWordConfidence < 0 || minWordConfidence > 100 || minPageConfidence < 0 || minPageConfidence > 100)
            throw new InvalidDataException("Invalid OCR confidence threshold");
        if (words.Count > MaxWordsPerPage)
            throw new InvalidDataException($"OCR word budget exceeded: {words.Count}");

        if (edgeQualityVerdict == DocumentQualityVerdict.Blurry ||
            edgeQualityVerdict == DocumentQualityVerdict.LowContrast)
        {
            return new OcrPageEvaluation(
                pageId, languageHint, OcrAdmissionStatus.RejectedBlurryInput,
                Array.Empty<OcrLine>(), string.Empty, 0, 0, 0);
        }

        if (words.Count == 0)
        {
            return new OcrPageEvaluation(
                pageId, languageHint, OcrAdmissionStatus.RejectedEmptyText,
                Array.Empty<OcrLine>(), string.Empty, 0, 0, 0);
        }

        var admitted = new List<OcrWord>(words.Count);
        int rejectedCount = 0;
        foreach (var w in words)
        {
            if (w.ConfidencePercent >= minWordConfidence)
                admitted.Add(w);
            else
                rejectedCount++;
        }

        if (admitted.Count == 0 || (strictMode && rejectedCount > 0))
        {
            return new OcrPageEvaluation(
                pageId, languageHint, OcrAdmissionStatus.RejectedLowConfidence,
                Array.Empty<OcrLine>(), string.Empty, 0, 0, rejectedCount);
        }

        int admittedSum = 0;
        foreach (var w in admitted) admittedSum += w.ConfidencePercent;
        int admittedMean = admittedSum / admitted.Count;
        if (admittedMean < minPageConfidence)
        {
            return new OcrPageEvaluation(
                pageId, languageHint, OcrAdmissionStatus.RejectedLowConfidence,
                Array.Empty<OcrLine>(), string.Empty, 0, 0, words.Count);
        }

        var lines = BuildNormalizedLines(admitted);
        string plainText = string.Join("\n", lines.Select(l => l.Text));
        if (System.Text.Encoding.UTF8.GetByteCount(plainText) > MaxTextBytes)
            throw new InvalidDataException("OCR page UTF-8 byte budget exceeded");

        var status = rejectedCount > 0
            ? OcrAdmissionStatus.AcceptedWithWarnings
            : OcrAdmissionStatus.Accepted;

        return new OcrPageEvaluation(
            pageId, languageHint, status, lines, plainText, admittedMean, admitted.Count, rejectedCount);
    }

    internal static IReadOnlyList<OcrLine> BuildNormalizedLines(IReadOnlyList<OcrWord> words)
    {
        if (words.Count == 0) return Array.Empty<OcrLine>();
        var sorted = words
            .OrderBy(w => w.TopNorm)
            .ThenBy(w => w.LeftNorm)
            .ThenBy(w => w.Text, StringComparer.Ordinal)
            .ToList();

        var buckets = new List<List<OcrWord>>();
        foreach (var word in sorted)
        {
            if (buckets.Count > 0)
            {
                var last = buckets[^1];
                if (Math.Abs(word.TopNorm - last[0].TopNorm) <= LineBandToleranceNorm)
                {
                    last.Add(word);
                    continue;
                }
            }
            buckets.Add(new List<OcrWord> { word });
        }

        var lines = new List<OcrLine>(buckets.Count);
        for (int idx = 0; idx < buckets.Count; idx++)
        {
            var lineWords = buckets[idx]
                .OrderBy(w => w.LeftNorm)
                .ThenBy(w => w.TopNorm)
                .ThenBy(w => w.Text, StringComparer.Ordinal)
                .ToList();
            int minL = 1000, minT = 1000, maxR = 0, maxB = 0, confSum = 0;
            foreach (var w in lineWords)
            {
                if (w.LeftNorm < minL) minL = w.LeftNorm;
                if (w.TopNorm < minT) minT = w.TopNorm;
                if (w.RightNorm > maxR) maxR = w.RightNorm;
                if (w.BottomNorm > maxB) maxB = w.BottomNorm;
                confSum += w.ConfidencePercent;
            }
            lines.Add(new OcrLine(
                idx, lineWords, minL, minT, maxR, maxB, confSum / lineWords.Count));
        }
        return lines;
    }

    internal static IReadOnlyList<TextLineBand> EstimateCandidateTextBands(byte[] rgba, int width, int height)
    {
        if (width <= 0 || height <= 0 || width > MaxDimensionPx || height > MaxDimensionPx)
            throw new InvalidDataException($"OCR band detection dimensions out of bounds: {width}x{height}");
        long pixels = (long)width * height;
        if (pixels <= 0 || pixels > MaxPixels)
            throw new InvalidDataException($"OCR band detection pixel budget exceeded: {pixels}");
        int expectedBytes = checked((int)(pixels * 4L));
        if (rgba.Length != expectedBytes)
            throw new InvalidDataException($"OCR RGBA buffer length mismatch: {rgba.Length} != {expectedBytes}");

        int pixelCount = width * height;
        var lum = new int[pixelCount];
        long totalLum = 0;
        for (int i = 0; i < pixelCount; i++)
        {
            int idx = i * 4;
            int l = (299 * rgba[idx] + 587 * rgba[idx + 1] + 114 * rgba[idx + 2]) / 1000;
            lum[i] = l;
            totalLum += l;
        }
        int meanLum = (int)(totalLum / pixels);
        var rowActive = new bool[height];
        var rowInkCounts = new int[height];
        for (int y = 0; y < height; y++)
        {
            int ink = 0;
            int rowBase = y * width;
            for (int x = 0; x < width; x++)
            {
                if (lum[rowBase + x] + 40 <= meanLum) ink++;
            }
            rowInkCounts[y] = ink;
            int pct = (ink * 100) / width;
            rowActive[y] = pct >= 15 && pct <= 85;
        }

        var bands = new List<TextLineBand>();
        int row = 0;
        while (row < height)
        {
            if (!rowActive[row]) { row++; continue; }
            int start = row;
            int inkSum = 0;
            while (row < height && rowActive[row])
            {
                inkSum += rowInkCounts[row];
                row++;
            }
            int end = row - 1;
            int bandRows = end - start + 1;
            if (bandRows >= 2)
            {
                bands.Add(new TextLineBand(
                    start,
                    end,
                    (start * 1000) / height,
                    ((end + 1) * 1000) / height,
                    (inkSum * 100) / (bandRows * width)));
            }
        }
        return bands;
    }

    internal static string EncodeSummary(OcrPageEvaluation eval)
    {
        return string.Join("|", new[]
        {
            "OCR1",
            eval.PageId,
            eval.LanguageHint.WireName(),
            eval.Status.WireName(),
            eval.MeanConfidencePercent.ToString(),
            eval.AdmittedWordCount.ToString(),
            eval.RejectedWordCount.ToString(),
            string.Join(";", eval.Lines.SelectMany(l => l.Words).Select(w =>
                $"{w.Text}@{w.LeftNorm},{w.TopNorm},{w.RightNorm},{w.BottomNorm}:{w.ConfidencePercent}")),
        });
    }
}
