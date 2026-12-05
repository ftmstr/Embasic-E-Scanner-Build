using System.Globalization;

namespace Embasic.EScanner.Desktop;

internal enum PageFilterMode
{
    Original,
    Color,
    Gray,
    Bw,
    Document,
    Receipt,
    Whiteboard
}

internal static class PageFilterRecipe
{
    private const int MaxEdge = 8000;
    private const long MaxPixels = 24_000_000L;

    internal static bool TryParse(string? field, out PageFilterMode mode)
    {
        mode = PageFilterMode.Original;
        if (field is null) return true;
        switch (field.Trim().ToUpperInvariant())
        {
            case "ORIGINAL": mode = PageFilterMode.Original; return true;
            case "COLOR": mode = PageFilterMode.Color; return true;
            case "GRAY": mode = PageFilterMode.Gray; return true;
            case "BW": mode = PageFilterMode.Bw; return true;
            case "DOCUMENT": mode = PageFilterMode.Document; return true;
            case "RECEIPT": mode = PageFilterMode.Receipt; return true;
            case "WHITEBOARD": mode = PageFilterMode.Whiteboard; return true;
            default: return false;
        }
    }

    internal static string WireName(PageFilterMode mode) => mode switch
    {
        PageFilterMode.Original => "ORIGINAL",
        PageFilterMode.Color => "COLOR",
        PageFilterMode.Gray => "GRAY",
        PageFilterMode.Bw => "BW",
        PageFilterMode.Document => "DOCUMENT",
        PageFilterMode.Receipt => "RECEIPT",
        PageFilterMode.Whiteboard => "WHITEBOARD",
        _ => throw new InvalidDataException("Unsupported filter mode")
    };

    private static byte ClampByte(int value) =>
        (byte)(value < 0 ? 0 : value > 255 ? 255 : value);

    internal static byte[] ApplyRgba(byte[] rgba, int width, int height, PageFilterMode mode)
    {
        if (width <= 0 || height <= 0 || width > MaxEdge || height > MaxEdge ||
            (long)width * height > MaxPixels)
            throw new InvalidDataException("Filtre geometri sınırları geçersiz");
        long expectedLength = (long)width * height * 4L;
        if (rgba.LongLength != expectedLength)
            throw new InvalidDataException("Eksik veya bozuk RGBA piksel arabelleği");
        if (mode == PageFilterMode.Original)
            return (byte[])rgba.Clone();

        var output = new byte[rgba.Length];
        for (int i = 0; i < rgba.Length; i += 4)
        {
            int r = rgba[i];
            int g = rgba[i + 1];
            int b = rgba[i + 2];
            byte a = rgba[i + 3];
            int l = (77 * r + 150 * g + 29 * b + 128) >> 8;

            switch (mode)
            {
                case PageFilterMode.Original:
                    output[i] = (byte)r;
                    output[i + 1] = (byte)g;
                    output[i + 2] = (byte)b;
                    break;
                case PageFilterMode.Color:
                {
                    int r1 = l + ((r - l) * 120) / 100;
                    int g1 = l + ((g - l) * 120) / 100;
                    int b1 = l + ((b - l) * 120) / 100;
                    output[i] = ClampByte(((r1 - 128) * 115) / 100 + 134);
                    output[i + 1] = ClampByte(((g1 - 128) * 115) / 100 + 134);
                    output[i + 2] = ClampByte(((b1 - 128) * 115) / 100 + 134);
                    break;
                }
                case PageFilterMode.Gray:
                {
                    byte gl = ClampByte(((l - 128) * 115) / 100 + 132);
                    output[i] = gl;
                    output[i + 1] = gl;
                    output[i + 2] = gl;
                    break;
                }
                case PageFilterMode.Bw:
                {
                    byte bw = (byte)(l < 145 ? 0 : 255);
                    output[i] = bw;
                    output[i + 1] = bw;
                    output[i + 2] = bw;
                    break;
                }
                case PageFilterMode.Document:
                    if (l >= 188)
                    {
                        output[i] = 255;
                        output[i + 1] = 255;
                        output[i + 2] = 255;
                    }
                    else
                    {
                        output[i] = ClampByte(((r - 128) * 145) / 100 + 136);
                        output[i + 1] = ClampByte(((g - 128) * 145) / 100 + 136);
                        output[i + 2] = ClampByte(((b - 128) * 145) / 100 + 136);
                    }
                    break;
                case PageFilterMode.Receipt:
                    if (l >= 176)
                    {
                        output[i] = 255;
                        output[i + 1] = 255;
                        output[i + 2] = 255;
                    }
                    else
                    {
                        byte v = ClampByte(((l - 128) * 175) / 100 + 112);
                        output[i] = v;
                        output[i + 1] = v;
                        output[i + 2] = v;
                    }
                    break;
                case PageFilterMode.Whiteboard:
                {
                    int maxCh = Math.Max(r, Math.Max(g, b));
                    int minCh = Math.Min(r, Math.Min(g, b));
                    int chroma = maxCh - minCh;
                    if (l >= 165 && chroma < 28)
                    {
                        output[i] = 255;
                        output[i + 1] = 255;
                        output[i + 2] = 255;
                    }
                    else
                    {
                        output[i] = ClampByte(l + ((r - l) * 150) / 100 + 12);
                        output[i + 1] = ClampByte(l + ((g - l) * 150) / 100 + 12);
                        output[i + 2] = ClampByte(l + ((b - l) * 150) / 100 + 12);
                    }
                    break;
                }
                default:
                    throw new InvalidDataException("Unsupported filter mode");
            }
            output[i + 3] = a;
        }
        return output;
    }
}
