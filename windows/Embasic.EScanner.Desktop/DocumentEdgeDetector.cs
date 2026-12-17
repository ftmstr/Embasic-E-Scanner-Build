namespace Embasic.EScanner.Desktop;

internal enum DocumentQualityVerdict
{
    Acceptable,
    Blurry,
    LowContrast,
    Clipped
}

internal sealed record DocumentEdgeDetectionResult(
    bool Detected,
    PageQuadRecipe ProposedQuad,
    int SharpnessScore,
    int EdgeContrastScore,
    int HighlightClipPercent,
    int QualityScore,
    DocumentQualityVerdict Verdict);

/// <summary>
/// Deterministic integer RGBA document boundary & Laplacian sharpness/glare detector (IMG-01).
/// Matches Android DocumentEdgeDetector.kt arithmetic bit-for-bit and binds output to PageQuadRecipe.
/// </summary>
internal static class DocumentEdgeDetector
{
    internal const int MaxDimensionPx = 8000;
    internal const long MaxPixels = 24_000_000L;

    internal static bool TryParseVerdict(string? wire, out DocumentQualityVerdict verdict)
    {
        switch (wire?.Trim().ToUpperInvariant())
        {
            case "ACCEPTABLE":
                verdict = DocumentQualityVerdict.Acceptable;
                return true;
            case "BLURRY":
                verdict = DocumentQualityVerdict.Blurry;
                return true;
            case "LOW_CONTRAST":
                verdict = DocumentQualityVerdict.LowContrast;
                return true;
            case "CLIPPED":
                verdict = DocumentQualityVerdict.Clipped;
                return true;
            default:
                verdict = DocumentQualityVerdict.LowContrast;
                return false;
        }
    }

    internal static DocumentEdgeDetectionResult AnalyzeRgba(byte[] rgba, int width, int height)
    {
        if (width <= 0 || height <= 0 || width > MaxDimensionPx || height > MaxDimensionPx)
        {
            throw new InvalidDataException($"Dimensions out of bounds: {width}x{height}");
        }
        long pixels = (long)width * height;
        if (pixels <= 0 || pixels > MaxPixels)
        {
            throw new InvalidDataException($"Pixel budget exceeded: {pixels}");
        }
        int expectedBytes = checked((int)(pixels * 4L));
        if (rgba.Length != expectedBytes)
        {
            throw new InvalidDataException($"RGBA buffer mismatch: {rgba.Length} != {expectedBytes}");
        }

        int sx = Math.Max(1, width / 128);
        int sy = Math.Max(1, height / 128);
        int gw = (width + sx - 1) / sx;
        int gh = (height + sy - 1) / sy;
        var lum = new int[gw * gh];
        int clipped = 0;

        for (int gy = 0; gy < gh; gy++)
        {
            int py = gy * sy;
            int rowOffset = gy * gw;
            for (int gx = 0; gx < gw; gx++)
            {
                int px = gx * sx;
                int i = (py * width + px) * 4;
                int l = (77 * rgba[i] + 150 * rgba[i + 1] + 29 * rgba[i + 2] + 128) >> 8;
                lum[rowOffset + gx] = l;
                if (l >= 248) clipped++;
            }
        }

        int clipPercent = (clipped * 100) / (gw * gh);
        if (gw < 3 || gh < 3)
        {
            return new DocumentEdgeDetectionResult(
                Detected: false,
                ProposedQuad: PageQuadRecipe.Full,
                SharpnessScore: 0,
                EdgeContrastScore: 0,
                HighlightClipPercent: clipPercent,
                QualityScore: 0,
                Verdict: clipPercent >= 75 ? DocumentQualityVerdict.Clipped : DocumentQualityVerdict.LowContrast);
        }

        long interior = (long)(gw - 2) * (gh - 2);
        var mags = new int[gw * gh];
        int maxSobel = 0;
        long sumLap = 0;

        for (int gy = 1; gy < gh - 1; gy++)
        {
            int prevRow = (gy - 1) * gw;
            int curRow = gy * gw;
            int nextRow = (gy + 1) * gw;
            for (int gx = 1; gx < gw - 1; gx++)
            {
                int l00 = lum[prevRow + gx - 1];
                int l01 = lum[prevRow + gx];
                int l02 = lum[prevRow + gx + 1];
                int l10 = lum[curRow + gx - 1];
                int l11 = lum[curRow + gx];
                int l12 = lum[curRow + gx + 1];
                int l20 = lum[nextRow + gx - 1];
                int l21 = lum[nextRow + gx];
                int l22 = lum[nextRow + gx + 1];

                int sobelX = -l00 + l02 - 2 * l10 + 2 * l12 - l20 + l22;
                int sobelY = -l00 - 2 * l01 - l02 + l20 + 2 * l21 + l22;
                int mag = Math.Abs(sobelX) + Math.Abs(sobelY);
                mags[curRow + gx] = mag;
                if (mag > maxSobel) maxSobel = mag;

                int lap = Math.Abs(4 * l11 - l01 - l21 - l10 - l12);
                sumLap += lap;
            }
        }

        int edgeContrast = Math.Clamp((int)((maxSobel * 100L) / 600L), 0, 100);
        int sharpness = Math.Clamp((int)((sumLap * 100L) / (interior * 80L)), 0, 100);

        int thresh = Math.Max(64, maxSobel / 4);
        int minX = gw, maxX = -1, minY = gh, maxY = -1, strongCount = 0;
        for (int gy = 1; gy < gh - 1; gy++)
        {
            int curRow = gy * gw;
            for (int gx = 1; gx < gw - 1; gx++)
            {
                if (mags[curRow + gx] >= thresh)
                {
                    strongCount++;
                    if (gx < minX) minX = gx;
                    if (gx > maxX) maxX = gx;
                    if (gy < minY) minY = gy;
                    if (gy > maxY) maxY = gy;
                }
            }
        }

        PageQuadRecipe quad = PageQuadRecipe.Inset;
        bool detected = false;
        if (maxSobel >= 64 && strongCount >= 4 && edgeContrast >= 20)
        {
            int left = Math.Clamp((minX * 1000) / (gw - 1), 0, 1000);
            int right = Math.Clamp((maxX * 1000) / (gw - 1), 0, 1000);
            int top = Math.Clamp((minY * 1000) / (gh - 1), 0, 1000);
            int bottom = Math.Clamp((maxY * 1000) / (gh - 1), 0, 1000);
            string encoded = FormattableString.Invariant($"{left},{top};{right},{top};{right},{bottom};{left},{bottom}");
            if (PageQuadRecipe.TryParse(encoded, out var parsed))
            {
                quad = parsed;
                detected = true;
            }
        }

        int glarePenalty = Math.Max(0, clipPercent - 35);
        int quality = Math.Clamp((sharpness * 60 + edgeContrast * 40) / 100 - glarePenalty, 0, 100);
        var verdict = clipPercent >= 75
            ? DocumentQualityVerdict.Clipped
            : (edgeContrast < 20 || !detected)
                ? DocumentQualityVerdict.LowContrast
                : sharpness < 30
                    ? DocumentQualityVerdict.Blurry
                    : DocumentQualityVerdict.Acceptable;

        return new DocumentEdgeDetectionResult(
            Detected: detected,
            ProposedQuad: quad,
            SharpnessScore: sharpness,
            EdgeContrastScore: edgeContrast,
            HighlightClipPercent: clipPercent,
            QualityScore: quality,
            Verdict: verdict);
    }
}
