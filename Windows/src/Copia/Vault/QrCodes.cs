using System.Diagnostics;
using System.IO;
#if !COPIA_TESTS
using System.Windows.Media;
using System.Windows.Media.Imaging;
#endif
using QRCoder;
using ZXing;

namespace Copia.Vault;

/// QR rendering (QRCoder) and decoding (ZXing.Net) — the Windows stand-in for CoreImage / Vision.
public static class QrCodes
{
    public const int QuietZone = 2;

    /// Raw module matrix (true = dark) without any quiet zone.
    public static bool[,] Modules(string payload, string ecc = "M")
    {
        using var generator = new QRCodeGenerator();
        using var data = generator.CreateQrCode(payload, ParseEcc(ecc));
        var rows = data.ModuleMatrix;
        int full = rows.Count;
        // QRCoder's matrix already contains a 4-module quiet zone; cut it off (computed, not assumed).
        int core = 21 + 4 * (data.Version - 1);
        int offset = core > 0 && core <= full ? (full - core) / 2 : 0;
        int n = full - offset * 2;
        var m = new bool[n, n];
        for (int y = 0; y < n; y++)
        {
            var row = rows[y + offset];
            for (int x = 0; x < n; x++) m[y, x] = row[x + offset];
        }
        return m;
    }

    /// 8-bit gray pixels (0 = black, 255 = white), square, with a 2-module quiet zone. Row 0 is the top row.
    internal static (byte[] Pixels, int Size) RenderGray(string payload, int pixelsPerModule, string ecc)
    {
        var m = Modules(payload, ecc);
        int n = m.GetLength(0);
        int ppm = Math.Max(1, pixelsPerModule);
        int size = (n + QuietZone * 2) * ppm;
        var pixels = new byte[size * size];
        Array.Fill(pixels, (byte)255);
        for (int my = 0; my < n; my++)
        {
            for (int mx = 0; mx < n; mx++)
            {
                if (!m[my, mx]) continue;
                int py0 = (my + QuietZone) * ppm, px0 = (mx + QuietZone) * ppm;
                for (int dy = 0; dy < ppm; dy++)
                    Array.Fill(pixels, (byte)0, (py0 + dy) * size + px0, ppm);
            }
        }
        return (pixels, size);
    }

#if !COPIA_TESTS
    /// Crisp black-on-white QR bitmap (frozen, so it can cross threads).
    public static BitmapSource Render(string payload, int pixelsPerModule = 6, string ecc = "M")
    {
        var (pixels, size) = RenderGray(payload, pixelsPerModule, ecc);
        var bmp = BitmapSource.Create(size, size, 96, 96, PixelFormats.Gray8, null, pixels, size);
        bmp.Freeze();
        return bmp;
    }

#endif
    private static QRCodeGenerator.ECCLevel ParseEcc(string ecc) => (ecc ?? "M").Trim().ToUpperInvariant() switch
    {
        "L" => QRCodeGenerator.ECCLevel.L,
        "Q" => QRCodeGenerator.ECCLevel.Q,
        "H" => QRCodeGenerator.ECCLevel.H,
        _ => QRCodeGenerator.ECCLevel.M,
    };
#if !COPIA_TESTS

    /// Every QR payload found in the image (several codes per image are supported).
    public static List<string> Decode(BitmapSource image)
    {
        var found = new List<string>();
        try
        {
            BitmapSource src = image.Format == PixelFormats.Bgra32 ? image : new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0);
            int w = src.PixelWidth, h = src.PixelHeight;
            if (w <= 0 || h <= 0) return found;
            var bytes = new byte[w * h * 4];
            src.CopyPixels(bytes, w * 4, 0);
            var source = new RGBLuminanceSource(bytes, w, h, RGBLuminanceSource.BitmapFormat.BGRA32);
            var reader = new BarcodeReaderGeneric
            {
                AutoRotate = true,
                Options = { TryHarder = true, PossibleFormats = new List<BarcodeFormat> { BarcodeFormat.QR_CODE } }
            };
            var results = reader.DecodeMultiple(source);
            if (results != null)
            {
                foreach (var r in results)
                    if (!string.IsNullOrEmpty(r?.Text) && !found.Contains(r.Text)) found.Add(r.Text);
            }
            if (found.Count == 0 && reader.Decode(source) is Result single && !string.IsNullOrEmpty(single.Text))
                found.Add(single.Text);
        }
        catch (Exception e)
        {
            Debug.WriteLine($"Copia QR decode failed: {e.Message}");
        }
        return found;
    }

    /// All QR payloads in an image file or a PDF (every page, rendered at two scales), de-duplicated.
    public static Task<List<string>> DecodeFileAsync(string path) => Task.Run(async () =>
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var ordered = new List<string>();
        void AddAll(IEnumerable<string> payloads)
        {
            foreach (var p in payloads) if (seen.Add(p)) ordered.Add(p);
        }

        try
        {
            if (string.Equals(Path.GetExtension(path), ".pdf", StringComparison.OrdinalIgnoreCase))
            {
                var file = await global::Windows.Storage.StorageFile.GetFileFromPathAsync(Path.GetFullPath(path));
                var doc = await global::Windows.Data.Pdf.PdfDocument.LoadFromFileAsync(file);
                for (uint i = 0; i < doc.PageCount; i++)
                {
                    using var page = doc.GetPage(i);
                    // Two render scales: a code missed at one size is usually caught at the other.
                    foreach (var scale in new[] { 3.0, 4.5 })
                    {
                        try
                        {
                            var bmp = await RenderPdfPageAsync(page, scale);
                            if (bmp != null) AddAll(Decode(bmp));
                        }
                        catch (Exception e) { Debug.WriteLine($"Copia PDF page render failed: {e.Message}"); }
                    }
                }
            }
            else
            {
                using var fs = File.OpenRead(path);
                var decoder = BitmapDecoder.Create(fs, BitmapCreateOptions.PreservePixelFormat | BitmapCreateOptions.IgnoreColorProfile,
                    BitmapCacheOption.OnLoad);
                foreach (var frame in decoder.Frames) AddAll(Decode(frame));
            }
        }
        catch (Exception e)
        {
            Debug.WriteLine($"Copia QR file read failed: {e.Message}");
        }
        return ordered;
    });

    private static async Task<BitmapSource?> RenderPdfPageAsync(global::Windows.Data.Pdf.PdfPage page, double scale)
    {
        // PdfPage.Size is in DIPs (1/96 in); the Mac app scales PDF points (1/72 in) — keep the same pixel sizes.
        double widthPoints = page.Size.Width * 72.0 / 96.0;
        if (widthPoints <= 0) return null;
        using var stream = new global::Windows.Storage.Streams.InMemoryRandomAccessStream();
        var options = new global::Windows.Data.Pdf.PdfPageRenderOptions
        {
            DestinationWidth = (uint)Math.Max(1, Math.Round(widthPoints * scale)),
        };
        await page.RenderToStreamAsync(stream, options);
        stream.Seek(0);
        using var net = stream.AsStream();
        var decoder = BitmapDecoder.Create(net, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        var frame = decoder.Frames[0];
        if (frame.CanFreeze) frame.Freeze();
        return frame;
    }
#endif
}
