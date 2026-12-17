using System.Globalization;
using System.IO.Compression;
using System.Text;
using Windows.Graphics.Imaging;
using Windows.Storage;
using Windows.Data.Pdf;

namespace Embasic.EScanner.Desktop;

/// <summary>
/// First real offline raster PDF writer using the platform PNG/JPEG decoder.
/// Produces a validated staged PDF before same-directory atomic replace.
/// It is NOT a full PdfEngine (no OCR, text layer, ICC profile, annotations
/// or signed release), and its runtime/visual QA is still NOT VERIFIED.
/// </summary>
internal readonly record struct RasterPdfPage(string ImagePath, int RotationDegrees,
    PageQuadRecipe? Quad = null, OcrPageEvaluation? OcrText = null);

internal static class RasterPdfWriter
{
    private const long MaxPdfBytes = 512L * 1024L * 1024L;
    private const long MaxImagePixels = 24_000_000;
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    // Preserve the old paths-only smoke API: existing PDF results are
    // identical at the default 0° rotation.
    internal static Task<int> ExportVerifiedAsync(
        IReadOnlyList<string> immutableImagePaths, string destination) =>
        ExportVerifiedPagesAsync(
            immutableImagePaths.Select(path => new RasterPdfPage(path, 0)).ToArray(),
            destination);

    internal static async Task<int> ExportVerifiedPagesAsync(
        IReadOnlyList<RasterPdfPage> pages, string destination)
    {
        if (pages.Count is < 1 or > 100)
            throw new InvalidDataException("PDF sayfa sayısı sınırı");
        // Invalid transform recipes never create a staged target.
        if (pages.Any(page => !PageRotationRecipe.IsValid(page.RotationDegrees) ||
            !(page.Quad ?? PageQuadRecipe.Full).IsValid()))
            throw new InvalidDataException("Invalid non-destructive page rotation");
        if (string.IsNullOrWhiteSpace(destination) ||
            !string.Equals(Path.GetExtension(destination), ".pdf", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("PDF hedefi geçersiz");

        // Stage in the TARGET directory, not cache on another drive:
        // replacement is a same-volume File.Move without a copy fallback.
        string directory = Path.GetDirectoryName(Path.GetFullPath(destination))
            ?? throw new InvalidDataException("Hedef klasör yok");
        string staging = Path.Combine(directory, ".embasic-" + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            await WriteRasterPdfAsync(pages, staging);
            var tempFile = await StorageFile.GetFileFromPathAsync(staging);
            // Open and close the native validation STREAM before atomic move,
            // so this process does not hold a sharing lock on the staged PDF.
            using (var readStream = await tempFile.OpenReadAsync())
            {
                var reopened = await PdfDocument.LoadFromStreamAsync(readStream);
                if (reopened.PageCount != pages.Count)
                    throw new InvalidDataException("PDF sayfa sayısı uyuşmuyor");
            }
            // Same-directory atomic replacement; never copy an unvalidated PDF.
            File.Move(staging, destination, overwrite: true);
            return pages.Count;
        }
        finally { if (File.Exists(staging)) File.Delete(staging); }
    }

    private static async Task WriteRasterPdfAsync(
        IReadOnlyList<RasterPdfPage> images, string stagedPath)
    {
        await using var output = new FileStream(stagedPath, FileMode.CreateNew,
            FileAccess.Write, FileShare.None, 65536, FileOptions.WriteThrough);
        var offsets = new List<long> { 0 };

        void W(string ascii)
        {
            var bytes = Encoding.ASCII.GetBytes(ascii);
            output.Write(bytes);
        }
        void Begin(int index)
        {
            if (index != offsets.Count)
                throw new InvalidDataException("PDF nesne sırası");
            offsets.Add(output.Position);
            W(index.ToString(Invariant) + " 0 obj\n");
        }
        void End() => W("endobj\n");

        W("%PDF-1.4\n");
        Begin(1);
        W("<< /Type /Catalog /Pages 2 0 R >>\n"); End();

        bool anySearchableText = images.Any(p => p.OcrText is { IsAdmitted: true });
        int firstPageId = anySearchableText ? 4 : 3;
        Begin(2);
        W("<< /Type /Pages /Kids [ ");
        for (int i = 0; i < images.Count; i++)
            W((firstPageId + i * 3).ToString(Invariant) + " 0 R ");
        W("] /Count " + images.Count.ToString(Invariant) + " >>\n");
        End();

        if (anySearchableText)
        {
            Begin(3);
            W(SearchablePdfTextLayerContract.FontObjectDict + "\n");
            End();
        }

        for (int i = 0; i < images.Count; i++)
        {
            (byte[] rgb, uint width, uint height) = await DecodeRgbAsync(images[i].ImagePath);
            var quad = images[i].Quad ?? PageQuadRecipe.Full;
            if (!quad.IsFullFrame)
                (rgb, width, height) = PagePerspective.WarpRgb(rgb, width, height, quad);
            byte[] compressed;
            using (var buffer = new MemoryStream())
            {
                using (var zlib = new ZLibStream(buffer, CompressionLevel.Fastest, leaveOpen: true))
                    zlib.Write(rgb);
                compressed = buffer.ToArray();
            }

            int pageId = firstPageId + 3 * i, contentId = pageId + 1, imageId = pageId + 2;
            var ocrEval = images[i].OcrText;
            var textLayer = ocrEval is not null
                ? SearchablePdfTextLayerContract.BuildInvisibleTextContentStream(ocrEval)
                : new SearchableTextLayerResult(false, 0, string.Empty);
            string fontRes = textLayer.Emitted ? " /Font << /F1 3 0 R >>" : string.Empty;
            Begin(pageId);
            W("<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] " +
              "/Resources << /XObject << /Im0 " + imageId + " 0 R >>" + fontRes + " >> " +
              "/Contents " + contentId + " 0 R >>\n"); End();

            // Scale AFTER applying orientation, preserving original RGB bytes.
            // Single PDF image affine matrix + optional invisible Tr 3 OCR text layer.
            string imageCmd = PageRotationRecipe.PdfImageCommand(
                width, height, images[i].RotationDegrees);
            byte[] commands = Encoding.ASCII.GetBytes(
                textLayer.Emitted ? imageCmd + textLayer.ContentStreamAscii : imageCmd);
            Begin(contentId);
            W("<< /Length " + commands.Length.ToString(Invariant) + " >>\nstream\n");
            output.Write(commands);
            W("endstream\n"); End();

            Begin(imageId);
            W("<< /Type /XObject /Subtype /Image /Width " + width.ToString(Invariant) +
              " /Height " + height.ToString(Invariant) +
              " /ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /FlateDecode" +
              " /Length " + compressed.Length.ToString(Invariant) + " >>\nstream\n");
            output.Write(compressed);
            W("\nendstream\n"); End();
            if (output.Length > MaxPdfBytes)
                throw new InvalidDataException("512MiB PDF boyut sınırı");
        }

        long xref = output.Position;
        W("xref\n0 " + offsets.Count.ToString(Invariant) +
          "\n0000000000 65535 f \n");
        for (int i = 1; i < offsets.Count; i++)
            W(offsets[i].ToString("D10", Invariant) + " 00000 n \n");
        W("trailer\n<< /Root 1 0 R /Size " + offsets.Count.ToString(Invariant) +
          " >>\nstartxref\n" + xref.ToString(Invariant) + "\n%%EOF\n");
        output.Flush(flushToDisk: true);
    }

    private static async Task<(byte[] Rgb, uint Width, uint Height)> DecodeRgbAsync(string path)
    {
        using var stream = await (await StorageFile.GetFileFromPathAsync(path)).OpenReadAsync();
        var decoder = await BitmapDecoder.CreateAsync(stream);
        uint width = decoder.OrientedPixelWidth, height = decoder.OrientedPixelHeight;
        if (width == 0 || height == 0 || (long)width * height > MaxImagePixels)
            throw new InvalidDataException("PNG/JPEG görüntü boyutu sınırı");

        var pixelProvider = await decoder.GetPixelDataAsync(
            BitmapPixelFormat.Rgba8, BitmapAlphaMode.Straight, new BitmapTransform(),
            ExifOrientationMode.RespectExifOrientation, ColorManagementMode.DoNotColorManage);
        byte[] rgba = pixelProvider.DetachPixelData();
        if (rgba.LongLength != checked((long)width * height * 4))
            throw new InvalidDataException("Görüntü pikselleri eksik");
        var rgb = new byte[checked((int)((long)width * height * 3))];
        for (int x = 0, y = 0; x < rgba.Length; x += 4)
        {
            int a = rgba[x + 3];
            rgb[y++] = (byte)((rgba[x] * a + 255 * (255 - a)) / 255);
            rgb[y++] = (byte)((rgba[x + 1] * a + 255 * (255 - a)) / 255);
            rgb[y++] = (byte)((rgba[x + 2] * a + 255 * (255 - a)) / 255);
        }
        return (rgb, width, height);
    }
}
