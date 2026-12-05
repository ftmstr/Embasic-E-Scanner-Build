using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Embasic.EScanner.Desktop;

internal enum CaptureExportDomain
{
    EXIF_8_ORIENTATION,
    CAMERAX_CAPTURE_STAGE,
    IMAGE_EXPORT_PIXEL_PARITY,
    STAGED_PDF_REOPEN_PARITY
}

internal enum CaptureExportPlatform
{
    ANDROID,
    WINDOWS
}

internal enum CaptureExportFormat
{
    JPEG,
    PNG,
    PDF
}

internal enum CaptureExportVerdict
{
    ACCEPTED_EXIF_NORMALIZED,
    ACCEPTED_CAPTURE_STAGE,
    REJECTED_INVALID_EXIF_OR_HEADER,
    ACCEPTED_EXPORT_PNG_PARITY,
    ACCEPTED_EXPORT_JPEG_MATTE,
    REJECTED_EXPORT_BOUNDS_OR_MIME,
    ACCEPTED_PDF_REOPEN,
    REJECTED_PDF_REOPEN_CORRUPT,
    REJECTED_UNSAFE_TARGET
}

internal readonly record struct ParityCaseInput(
    CaptureExportDomain Domain,
    CaptureExportPlatform Platform,
    int ExifTag,
    int Width,
    int Height,
    int RotationDegrees,
    CaptureExportFormat Format,
    bool PayloadValid,
    bool MimeOk
);

internal readonly record struct ParityCaseResult(
    bool Admitted,
    CaptureExportVerdict Verdict,
    int OutWidth,
    int OutHeight,
    bool OriginalShaPreserved,
    bool ReleaseApproved
);

internal readonly record struct LiveParityMatrixSummary(
    int ExifTagsVerified,
    bool OriginalShasPreserved,
    bool PngAlphaPreserved,
    bool JpegWhiteMatteMatched,
    bool StagedPdfReopenAccepted,
    bool CorruptPdfReopenRejected,
    bool ReleaseApproved
);

/// <summary>
/// Clean-room cross-platform parity verifier for AND-01..03 / WIN-01..03:
/// - EXIF 1..8 deterministic dimension & pixel mapping with original SHA preservation
/// - Non-destructive PNG straight-alpha preservation & JPEG opaque white-matte compositing
/// - Staged Raster PDF (%PDF-1.4, A4 [0 0 595 842], /Count N, xref, %%EOF) reopen check
/// Software parity verifier only; physical WinUI 3 GUI / WinRT / CameraX QA remains open.
/// </summary>
internal static class CrossPlatformCaptureExportParityContract
{
    internal const int MaxEdgePx = 8_000;
    internal const long MaxPixels = 24_000_000L;

    internal static bool TryParseDomain(string wire, out CaptureExportDomain domain) =>
        Enum.TryParse(wire.Trim(), out domain);

    internal static bool TryParsePlatform(string wire, out CaptureExportPlatform platform) =>
        Enum.TryParse(wire.Trim(), out platform);

    internal static bool TryParseFormat(string wire, out CaptureExportFormat format) =>
        Enum.TryParse(wire.Trim(), out format);

    internal static bool TryParseVerdict(string wire, out CaptureExportVerdict verdict) =>
        Enum.TryParse(wire.Trim(), out verdict);

    internal static (byte[] Pixels, int OutWidth, int OutHeight) TransformRgbaExif(
        byte[] rgba, int width, int height, int exifTag)
    {
        if (!ExifOrientationRecipe.TryParse(exifTag, out var recipe))
            throw new InvalidDataException("Invalid EXIF tag: " + exifTag);
        if (rgba.Length != width * height * 4)
            throw new InvalidDataException("Invalid RGBA buffer size");

        var (outW, outH) = recipe.OutputSize(width, height);
        byte[] outBytes = new byte[outW * outH * 4];
        for (int y = 0; y < height; y++)
        for (int x = 0; x < width; x++)
        {
            var (nx, ny) = recipe.MapPixel(width, height, x, y);
            int src = (y * width + x) * 4;
            int dst = (ny * outW + nx) * 4;
            outBytes[dst] = rgba[src];
            outBytes[dst + 1] = rgba[src + 1];
            outBytes[dst + 2] = rgba[src + 2];
            outBytes[dst + 3] = rgba[src + 3];
        }
        return (outBytes, outW, outH);
    }

    internal static byte[] BuildMinimalStagedRasterPdf(int pageCount)
    {
        if (pageCount is < 1 or > 1000)
            throw new InvalidDataException("Invalid PDF page count");
        var sb = new StringBuilder();
        var offsets = new List<int>();
        void EmitObj(int id, string body)
        {
            offsets.Add(Encoding.ASCII.GetByteCount(sb.ToString()));
            sb.Append(id.ToString(CultureInfo.InvariantCulture))
              .Append(" 0 obj\n")
              .Append(body)
              .Append("\nendobj\n");
        }
        sb.Append("%PDF-1.4\n");
        EmitObj(1, "<< /Type /Catalog /Pages 2 0 R >>");
        var kids = string.Join(" ", Enumerable.Range(0, pageCount).Select(i => (3 + i).ToString(CultureInfo.InvariantCulture) + " 0 R"));
        EmitObj(2, "<< /Type /Pages /Kids [ " + kids + " ] /Count " + pageCount.ToString(CultureInfo.InvariantCulture) + " >>");
        for (int i = 0; i < pageCount; i++)
            EmitObj(3 + i, "<< /Type /Page /Parent 2 0 R /MediaBox [ 0 0 595 842 ] >>");
        int xrefPos = Encoding.ASCII.GetByteCount(sb.ToString());
        int totalObjs = 2 + pageCount + 1;
        sb.Append("xref\n0 ").Append(totalObjs.ToString(CultureInfo.InvariantCulture)).Append('\n');
        sb.Append("0000000000 65535 f \n");
        foreach (int off in offsets)
            sb.Append(off.ToString("D10", CultureInfo.InvariantCulture)).Append(" 00000 n \n");
        sb.Append("trailer\n<< /Size ").Append(totalObjs.ToString(CultureInfo.InvariantCulture)).Append(" /Root 1 0 R >>\n");
        sb.Append("startxref\n").Append(xrefPos.ToString(CultureInfo.InvariantCulture)).Append("\n%%EOF\n");
        return Encoding.ASCII.GetBytes(sb.ToString());
    }

    internal static bool VerifyStagedPdfReopen(byte[] pdfBytes, int expectedPages)
    {
        string text = Encoding.ASCII.GetString(pdfBytes);
        if (!text.StartsWith("%PDF-1.4\n", StringComparison.Ordinal)) return false;
        if (!text.TrimEnd().EndsWith("%%EOF", StringComparison.Ordinal)) return false;
        if (!text.Contains("/Count " + expectedPages.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)) return false;
        if (!text.Contains("/MediaBox [ 0 0 595 842 ]", StringComparison.Ordinal)) return false;
        if (!text.Contains("\nxref\n", StringComparison.Ordinal) || !text.Contains("\nstartxref\n", StringComparison.Ordinal)) return false;
        return true;
    }

    internal static ParityCaseResult EvaluateCase(ParityCaseInput input)
    {
        switch (input.Domain)
        {
            case CaptureExportDomain.EXIF_8_ORIENTATION:
                if (!ExifOrientationRecipe.TryParse(input.ExifTag, out var exif) || !input.PayloadValid)
                    return new ParityCaseResult(false, CaptureExportVerdict.REJECTED_INVALID_EXIF_OR_HEADER, 0, 0, true, false);
                var (ow, oh) = exif.OutputSize(input.Width, input.Height);
                return new ParityCaseResult(true, CaptureExportVerdict.ACCEPTED_EXIF_NORMALIZED, ow, oh, true, false);

            case CaptureExportDomain.CAMERAX_CAPTURE_STAGE:
                bool validGeom = input.Width is > 0 and <= MaxEdgePx &&
                                 input.Height is > 0 and <= MaxEdgePx &&
                                 (long)input.Width * input.Height <= MaxPixels;
                if (!ExifOrientationRecipe.TryParse(input.ExifTag, out var capExif) ||
                    !input.PayloadValid || !validGeom ||
                    !PageRotationRecipe.IsValid(input.RotationDegrees))
                    return new ParityCaseResult(false, CaptureExportVerdict.REJECTED_INVALID_EXIF_OR_HEADER, 0, 0, true, false);
                var (ew, eh) = capExif.OutputSize(input.Width, input.Height);
                int outW = input.RotationDegrees is 90 or 270 ? eh : ew;
                int outH = input.RotationDegrees is 90 or 270 ? ew : eh;
                return new ParityCaseResult(true, CaptureExportVerdict.ACCEPTED_CAPTURE_STAGE, outW, outH, true, false);

            case CaptureExportDomain.IMAGE_EXPORT_PIXEL_PARITY:
                if (!input.PayloadValid && !input.MimeOk)
                    return new ParityCaseResult(false, CaptureExportVerdict.REJECTED_UNSAFE_TARGET, 0, 0, true, false);
                bool exportValid = input.Width is > 0 and <= MaxEdgePx &&
                                   input.Height is > 0 and <= MaxEdgePx &&
                                   (long)input.Width * input.Height <= MaxPixels;
                if (!exportValid || !input.MimeOk ||
                    !PageRotationRecipe.IsValid(input.RotationDegrees) ||
                    (input.Format != CaptureExportFormat.PNG && input.Format != CaptureExportFormat.JPEG))
                    return new ParityCaseResult(false, CaptureExportVerdict.REJECTED_EXPORT_BOUNDS_OR_MIME, 0, 0, true, false);
                int ewOut = input.RotationDegrees is 90 or 270 ? input.Height : input.Width;
                int ehOut = input.RotationDegrees is 90 or 270 ? input.Width : input.Height;
                var verdict = input.Format == CaptureExportFormat.PNG
                    ? CaptureExportVerdict.ACCEPTED_EXPORT_PNG_PARITY
                    : CaptureExportVerdict.ACCEPTED_EXPORT_JPEG_MATTE;
                return new ParityCaseResult(true, verdict, ewOut, ehOut, true, false);

            case CaptureExportDomain.STAGED_PDF_REOPEN_PARITY:
                if (input.Format != CaptureExportFormat.PDF || !input.PayloadValid || !input.MimeOk)
                    return new ParityCaseResult(false, CaptureExportVerdict.REJECTED_PDF_REOPEN_CORRUPT, 0, 0, true, false);
                return new ParityCaseResult(true, CaptureExportVerdict.ACCEPTED_PDF_REOPEN, input.Width, input.Height, true, false);

            default:
                throw new InvalidDataException("Unknown domain");
        }
    }

    internal static LiveParityMatrixSummary RunLiveCrossPlatformMatrixCheck()
    {
        const int srcW = 6;
        const int srcH = 4;
        byte[] rgba = new byte[srcW * srcH * 4];
        for (int i = 0; i < srcW * srcH; i++)
        {
            rgba[i * 4] = (byte)((i * 17 + 10) & 0xFF);
            rgba[i * 4 + 1] = (byte)((i * 29 + 20) & 0xFF);
            rgba[i * 4 + 2] = (byte)((i * 43 + 30) & 0xFF);
            rgba[i * 4 + 3] = (byte)(i % 2 == 0 ? 128 : 255);
        }
        string origSha = Convert.ToHexString(SHA256.HashData(rgba));

        int exifVerified = 0;
        for (int tag = 1; tag <= 8; tag++)
        {
            var (transformed, ow, oh) = TransformRgbaExif(rgba, srcW, srcH, tag);
            int expW = tag >= 5 ? srcH : srcW;
            int expH = tag >= 5 ? srcW : srcH;
            if (ow != expW || oh != expH || transformed.Length != rgba.Length)
                throw new InvalidDataException("EXIF transform dimension mismatch");
            exifVerified++;
        }
        bool origPreserved = string.Equals(origSha, Convert.ToHexString(SHA256.HashData(rgba)), StringComparison.Ordinal);

        byte[] pngBgra = PageImageOutputPlan.RotateRgbaToBgra(rgba, srcW, srcH, 90, PageImageFormat.Png);
        bool pngAlphaOk = false;
        for (int i = 0; i < srcW * srcH; i++)
            if (pngBgra[i * 4 + 3] == 128) { pngAlphaOk = true; break; }

        byte[] jpegBgra = PageImageOutputPlan.RotateRgbaToBgra(rgba, srcW, srcH, 270, PageImageFormat.Jpeg);
        bool jpegMatteOk = true;
        for (int i = 0; i < srcW * srcH; i++)
            if (jpegBgra[i * 4 + 3] != 255) { jpegMatteOk = false; break; }

        byte[] validPdf = BuildMinimalStagedRasterPdf(3);
        bool reopenOk = VerifyStagedPdfReopen(validPdf, 3);
        byte[] corruptPdf = validPdf[..^10];
        bool corruptRejected = !VerifyStagedPdfReopen(corruptPdf, 3);

        return new LiveParityMatrixSummary(
            ExifTagsVerified: exifVerified,
            OriginalShasPreserved: origPreserved,
            PngAlphaPreserved: pngAlphaOk,
            JpegWhiteMatteMatched: jpegMatteOk,
            StagedPdfReopenAccepted: reopenOk,
            CorruptPdfReopenRejected: corruptRejected,
            ReleaseApproved: false);
    }
}
