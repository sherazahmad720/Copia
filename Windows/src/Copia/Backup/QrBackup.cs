using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using Copia.Core;
using Copia.Vault;

namespace Copia.Backup;

/// Paper / image backup: a CopiaBackup compressed and split across numbered QR codes (port of QRBackup.swift).
///
/// Payload format (one per QR):  COPIA1|&lt;setID&gt;|&lt;index&gt;|&lt;total&gt;|&lt;base64 chunk&gt;
///   • setID ties the codes of one backup together, so codes can be scanned in any order.
///   • The joined chunks are base64 of RAW DEFLATE (RFC 1951) JSON — what Apple's NSData `.zlib` produces.
/// The vault inside stays encrypted with the master password; clipboard history is limited to pinned items.
public static class QrBackup
{
    public const string Prefix = "COPIA1";
    public const int ChunkSize = 800;      // base64 chars per QR → ~version 22 at correction M
    public const int PerPage = 6;
    public const int MaxCodes = 400;

    /// The trimmed backup that goes into QR codes: pinned non-image clips, no images.
    public static CopiaBackup PaperCopy(CopiaBackup full) => new()
    {
        Format = full.Format,
        Version = full.Version,
        CreatedAt = full.CreatedAt,
        AppVersion = full.AppVersion,
        Settings = full.Settings,
        Clipboard = full.Clipboard?.Where(i => i.IsPinned && i.Kind != ClipKind.Image).ToList(),
        Images = null,
        Snippets = full.Snippets,
        Vault = full.Vault,
    };

    public static List<string> Payloads(CopiaBackup b)
    {
        var json = Json.Bytes(PaperCopy(b));
        byte[] packed;
        using (var ms = new MemoryStream())
        {
            using (var deflate = new DeflateStream(ms, CompressionLevel.Optimal, leaveOpen: true)) deflate.Write(json, 0, json.Length);
            packed = ms.ToArray();
        }
        var b64 = Convert.ToBase64String(packed);
        int total = Math.Max(1, (b64.Length + ChunkSize - 1) / ChunkSize);
        if (total > MaxCodes) throw new InvalidOperationException("This backup is too large for QR codes.");
        var setId = Guid.NewGuid().ToString("D").ToUpperInvariant()[..8];
        var list = new List<string>(total);
        for (int i = 0; i < total; i++)
        {
            int start = i * ChunkSize;
            var chunk = start < b64.Length ? b64.Substring(start, Math.Min(ChunkSize, b64.Length - start)) : "";
            list.Add($"{Prefix}|{setId}|{i + 1}|{total}|{chunk}");
        }
        return list;
    }

#if !COPIA_TESTS
    public static Task<List<string>> ReadPayloadsAsync(string path) => QrCodes.DecodeFileAsync(path);
#endif

    // ───────── PDF (written by hand: US Letter, 6 codes per page) ─────────

    public static void WritePdf(IReadOnlyList<string> payloads, string path, string subtitle)
    {
        const double side = 200;
        var pages = new List<List<string>>();
        for (int i = 0; i < payloads.Count; i += PerPage) pages.Add(payloads.Skip(i).Take(PerPage).ToList());
        if (pages.Count == 0) pages.Add(new List<string>());

        // Object numbers: 1 catalog, 2 pages, 3 Helvetica, 4 Helvetica-Bold, then per page: page, content, images.
        int next = 5;
        var pageIds = new List<(int Page, int Content, int[] Images)>();
        foreach (var page in pages)
        {
            int pageId = next++, contentId = next++;
            var images = new int[page.Count];
            for (int k = 0; k < page.Count; k++) images[k] = next++;
            pageIds.Add((pageId, contentId, images));
        }

        var pdf = new PdfWriter();
        pdf.Raw("%PDF-1.4\n%âãÏÓ\n");
        pdf.Object(1, "<< /Type /Catalog /Pages 2 0 R >>");
        pdf.Object(2, "<< /Type /Pages /Kids [" + string.Join(" ", pageIds.Select(pg => $"{pg.Page} 0 R")) + $"] /Count {pages.Count} >>");
        pdf.Object(3, "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>");
        pdf.Object(4, "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica-Bold /Encoding /WinAnsiEncoding >>");

        for (int p = 0; p < pages.Count; p++)
        {
            var page = pages[p];
            var ids = pageIds[p];
            var xobjects = string.Join(" ", ids.Images.Select((id, k) => $"/Im{k} {id} 0 R"));
            pdf.Object(ids.Page,
                "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] " +
                "/Resources << /Font << /F1 3 0 R /F2 4 0 R >>" + (ids.Images.Length > 0 ? $" /XObject << {xobjects} >>" : "") + " >> " +
                $"/Contents {ids.Content} 0 R >>");

            var c = new StringBuilder();
            c.Append("1 1 1 rg 0 0 612 792 re f\n");
            Text(c, "F2", 14, 0, 72, 752, $"Copia QR backup  ·  page {p + 1} of {pages.Count}");
            Text(c, "F1", 9.5, 0.333, 72, 736, subtitle);
            for (int i = 0; i < page.Count; i++)
            {
                int col = i % 2, row = i / 2;
                double x = 72 + col * (side + 68);
                double y = 520 - row * (side + 24);
                c.Append($"q {N(side)} 0 0 {N(side)} {N(x)} {N(y)} cm /Im{i} Do Q\n");
                var parts = page[i].Split('|', 5);
                var label = parts.Length >= 4 ? $"Code {parts[2]} of {parts[3]}" : "";
                if (label.Length > 0) Text(c, "F1", 8.5, 0.5, x + 2, y - 14, label);
            }
            Text(c, "F1", 8.5, 0.5, 72, 30,
                "Restore: Copia → Settings → Backup → Restore from QR backup. Scan in any order. Keep this paper private.");
            pdf.Stream(ids.Content, "", Encoding.ASCII.GetBytes(c.ToString()), compress: true);

            for (int i = 0; i < page.Count; i++)
            {
                // ~6 px per module keeps the code crisp even in viewers that smooth upscaled images.
                int modules = QrCodes.Modules(page[i]).GetLength(0) + QrCodes.QuietZone * 2;
                int ppm = Math.Max(1, (int)Math.Ceiling(600.0 / modules));
                var (pixels, size) = QrCodes.RenderGray(page[i], ppm, "M");
                pdf.Stream(ids.Images[i],
                    $"/Type /XObject /Subtype /Image /Width {size} /Height {size} /ColorSpace /DeviceGray /BitsPerComponent 8 /Interpolate false",
                    pixels, compress: true);
            }
        }

        var bytes = pdf.Finish(rootId: 1);
        Json.WriteBytes(path, bytes);
    }

    private static string N(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);

    private static void Text(StringBuilder c, string font, double size, double gray, double x, double y, string text) =>
        c.Append($"BT /{font} {N(size)} Tf {N(gray)} g {N(x)} {N(y)} Td ({PdfString(text)}) Tj ET\n");

    /// PDF literal string body: ASCII only, WinAnsi bytes 0xA0–0xFF as octal escapes, the rest mapped or '?'.
    private static string PdfString(string s)
    {
        var sb = new StringBuilder(s.Length);
        foreach (var ch in s)
        {
            switch (ch)
            {
                case '\\': sb.Append("\\\\"); break;
                case '(': sb.Append("\\("); break;
                case ')': sb.Append("\\)"); break;
                case '→': sb.Append("->"); break;
                case '–': case '—': sb.Append('-'); break;
                case '‘': case '’': sb.Append('\''); break;
                case '“': case '”': sb.Append('"'); break;
                case '…': sb.Append("..."); break;
                case ' ': case ' ': sb.Append(' '); break;
                default:
                    if (ch >= 0x20 && ch < 0x7F) sb.Append(ch);
                    else if (ch >= 0xA0 && ch <= 0xFF) sb.Append('\\').Append(Convert.ToString((int)ch, 8).PadLeft(3, '0'));
                    else if (ch is '\n' or '\r' or '\t') sb.Append(' ');
                    else sb.Append('?');
                    break;
            }
        }
        return sb.ToString();
    }

    /// Minimal PDF serializer that records byte offsets for the xref table.
    private sealed class PdfWriter
    {
        private readonly MemoryStream _ms = new();
        private readonly SortedDictionary<int, long> _offsets = new();

        public void Raw(string s)
        {
            var b = Encoding.Latin1.GetBytes(s);
            _ms.Write(b, 0, b.Length);
        }

        private void Bytes(byte[] b) => _ms.Write(b, 0, b.Length);

        public void Object(int id, string body)
        {
            _offsets[id] = _ms.Position;
            Raw($"{id} 0 obj\n{body}\nendobj\n");
        }

        public void Stream(int id, string dictEntries, byte[] data, bool compress)
        {
            var payload = compress ? ZlibCompress(data) : data;
            _offsets[id] = _ms.Position;
            var filter = compress ? " /Filter /FlateDecode" : "";
            var dict = (dictEntries.Length > 0 ? dictEntries + " " : "") + $"/Length {payload.Length}{filter}";
            Raw($"{id} 0 obj\n<< {dict} >>\nstream\n");
            Bytes(payload);
            Raw("\nendstream\nendobj\n");
        }

        public byte[] Finish(int rootId)
        {
            int size = (_offsets.Count == 0 ? 0 : _offsets.Keys.Max()) + 1;
            long xref = _ms.Position;
            var sb = new StringBuilder();
            sb.Append("xref\n");
            sb.Append($"0 {size}\n");
            sb.Append("0000000000 65535 f \n");
            for (int id = 1; id < size; id++)
            {
                if (_offsets.TryGetValue(id, out var off)) sb.Append(off.ToString("D10", CultureInfo.InvariantCulture)).Append(" 00000 n \n");
                else sb.Append("0000000000 65535 f \n");
            }
            sb.Append($"trailer\n<< /Size {size} /Root {rootId} 0 R >>\n");
            sb.Append($"startxref\n{xref}\n%%EOF\n");
            Raw(sb.ToString());
            return _ms.ToArray();
        }

        /// PDF /FlateDecode = zlib format (RFC 1950: header + deflate + Adler-32).
        private static byte[] ZlibCompress(byte[] data)
        {
            using var ms = new MemoryStream();
            using (var z = new ZLibStream(ms, CompressionLevel.Optimal, leaveOpen: true)) z.Write(data, 0, data.Length);
            return ms.ToArray();
        }
    }

    // ───────── Assembler ─────────

    /// Collects scanned codes (any order, duplicates ignored) until the set is complete.
    public sealed class Assembler
    {
        private readonly Dictionary<int, string> _chunks = new();

        public string? SetId { get; private set; }
        public int Total { get; private set; }
        public int Have => _chunks.Count;
        public bool IsComplete => Total > 0 && _chunks.Count == Total;

        /// Returns false when the payload isn't a Copia QR code or belongs to a different backup.
        public bool Add(string payload)
        {
            var parts = (payload ?? "").Split('|', 5);
            if (parts.Length != 5 || parts[0] != Prefix) return false;
            if (!int.TryParse(parts[2], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var idx)) return false;
            if (!int.TryParse(parts[3], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var tot)) return false;
            if (tot <= 0 || idx < 1 || idx > tot) return false;
            if (SetId != null && SetId != parts[1]) return false;
            SetId = parts[1];
            Total = tot;
            _chunks[idx] = parts[4];
            return true;
        }

        public CopiaBackup Build()
        {
            if (!IsComplete) throw new InvalidOperationException("Some QR codes are still missing.");
            var b64 = string.Concat(Enumerable.Range(1, Total).Select(i => _chunks.TryGetValue(i, out var c) ? c : ""));
            try
            {
                var packed = Convert.FromBase64String(b64);
                using var input = new MemoryStream(packed);
                using var inflate = new DeflateStream(input, CompressionMode.Decompress);
                using var output = new MemoryStream();
                inflate.CopyTo(output);
                return Json.Parse<CopiaBackup>(output.ToArray()) ?? throw new InvalidDataException();
            }
            catch (Exception e) when (e is not InvalidOperationException)
            {
                throw new InvalidDataException("These QR codes don't form a valid Copia backup.", e);
            }
        }
    }
}
