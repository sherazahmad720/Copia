using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Copia.Vault;

// ───────────────────────────── Account model ─────────────────────────────

public sealed class OtpAccount
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Issuer { get; set; } = "";
    public string Name { get; set; } = "";          // account, e.g. "me@gmail.com"
    public byte[] Secret { get; set; } = Array.Empty<byte>();
    public string Algorithm { get; set; } = "SHA1"; // "SHA1" | "SHA256" | "SHA512" | "MD5"
    public int Digits { get; set; } = 6;            // 6 or 8
    public int Period { get; set; } = 30;
    public bool IsHotp { get; set; }
    public ulong Counter { get; set; }

    /// Compares everything except `Id`.
    public bool SameAs(OtpAccount o) =>
        Issuer == o.Issuer && Name == o.Name && Secret.AsSpan().SequenceEqual(o.Secret.AsSpan()) && Algorithm == o.Algorithm
        && Digits == o.Digits && Period == o.Period && IsHotp == o.IsHotp && Counter == o.Counter;
}

// ───────────────────────────── Percent coding (Foundation-compatible) ─────────────────────────────

internal static class PercentCoding
{
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// Like Foundation's `removingPercentEncoding`: null when a '%' escape is malformed or the bytes are not valid UTF-8.
    public static string? Decode(string s)
    {
        if (s.IndexOf('%') < 0) return s;
        var bytes = new List<byte>(s.Length);
        int i = 0;
        while (i < s.Length)
        {
            if (s[i] == '%')
            {
                if (i + 2 >= s.Length) return null;
                int hi = Hex(s[i + 1]), lo = Hex(s[i + 2]);
                if (hi < 0 || lo < 0) return null;
                bytes.Add((byte)(hi << 4 | lo));
                i += 3;
            }
            else
            {
                int start = i;
                while (i < s.Length && s[i] != '%') i++;
                bytes.AddRange(Encoding.UTF8.GetBytes(s.Substring(start, i - start)));
            }
        }
        try { return StrictUtf8.GetString(bytes.ToArray()); }
        catch (DecoderFallbackException) { return null; }
    }

    /// Percent-encodes every UTF-8 byte that is not in `allowed` (ASCII characters only), upper-case hex.
    public static string Encode(string s, Func<char, bool> allowed)
    {
        var sb = new StringBuilder(s.Length);
        foreach (var b in Encoding.UTF8.GetBytes(s))
        {
            if (b < 0x80 && allowed((char)b)) sb.Append((char)b);
            else sb.Append('%').Append(b.ToString("X2", CultureInfo.InvariantCulture));
        }
        return sb.ToString();
    }

    public static bool IsUnreserved(char c) =>
        c is >= 'A' and <= 'Z' or >= 'a' and <= 'z' or >= '0' and <= '9' or '-' or '.' or '_' or '~';

    private static int Hex(char c) => c switch
    {
        >= '0' and <= '9' => c - '0',
        >= 'a' and <= 'f' => c - 'a' + 10,
        >= 'A' and <= 'F' => c - 'A' + 10,
        _ => -1
    };
}

// ───────────────────────────── Minimal protobuf ─────────────────────────────

internal sealed class ProtoWriter
{
    private readonly List<byte> _buf = new();
    public byte[] ToArray() => _buf.ToArray();

    public void Varint(ulong v)
    {
        while (v >= 0x80) { _buf.Add((byte)((v & 0x7f) | 0x80)); v >>= 7; }
        _buf.Add((byte)v);
    }

    public void Tag(int field, int wire) => Varint((ulong)(field << 3 | wire));

    /// int32/int64/enum fields: negative values are sign-extended to 64 bits (10-byte varint), like protobuf.
    public void Int(int field, long v)
    {
        if (v == 0) return;                    // proto3: defaults are omitted
        Tag(field, 0); Varint(unchecked((ulong)v));
    }

    public void UInt(int field, ulong v)
    {
        if (v == 0) return;
        Tag(field, 0); Varint(v);
    }

    public void Bytes(int field, byte[] data)
    {
        Tag(field, 2); Varint((ulong)data.Length); _buf.AddRange(data);
    }

    public void String(int field, string s)
    {
        if (string.IsNullOrEmpty(s)) return;
        Bytes(field, Encoding.UTF8.GetBytes(s));
    }
}

internal enum ProtoKind { Varint, Bytes, Fixed }

internal readonly record struct ProtoValue(ProtoKind Kind, ulong Number, ArraySegment<byte> Data);

internal static class ProtoReader
{
    /// Parses one message level into (field, value) pairs. Returns null on malformed input.
    public static List<(long Field, ProtoValue Value)>? Fields(ArraySegment<byte> seg)
    {
        var buf = seg.Array ?? Array.Empty<byte>();
        int i = seg.Offset;
        int end = seg.Offset + seg.Count;
        var output = new List<(long, ProtoValue)>();

        ulong? ReadVarint()
        {
            ulong result = 0;
            int shift = 0;
            while (i < end)
            {
                byte b = buf[i]; i++;
                if (shift == 63 && b > 1) return null;          // overflows 64 bits
                result |= (ulong)(b & 0x7f) << shift;
                if ((b & 0x80) == 0) return result;
                shift += 7;
                if (shift > 63) return null;
            }
            return null;                                        // truncated
        }

        while (i < end)
        {
            var key = ReadVarint();
            if (key == null) return null;
            long field = (long)(key.Value >> 3);
            int wire = (int)(key.Value & 7);
            if (field <= 0) return null;
            switch (wire)
            {
                case 0:
                {
                    var v = ReadVarint();
                    if (v == null) return null;
                    output.Add((field, new ProtoValue(ProtoKind.Varint, v.Value, default)));
                    break;
                }
                case 1:
                    if (end - i < 8) return null;
                    i += 8; output.Add((field, new ProtoValue(ProtoKind.Fixed, 0, default)));
                    break;
                case 2:
                {
                    var len = ReadVarint();
                    if (len == null || len.Value > (ulong)(end - i)) return null;
                    int n = (int)len.Value;
                    output.Add((field, new ProtoValue(ProtoKind.Bytes, 0, new ArraySegment<byte>(buf, i, n))));
                    i += n;
                    break;
                }
                case 5:
                    if (end - i < 4) return null;
                    i += 4; output.Add((field, new ProtoValue(ProtoKind.Fixed, 0, default)));
                    break;
                default:
                    return null;                                // groups (3/4) and invalid wire types
            }
        }
        return output;
    }
}

// ───────────────────────────── Google Authenticator migration + otpauth URIs ─────────────────────────────

public static class OtpMigration
{
    private static readonly string[] Algorithms = { "SHA1", "SHA256", "SHA512", "MD5" };   // proto enum 1...4

    /// Accepts any of: an `otpauth-migration://offline?data=...` URI (Google Authenticator export), one or more
    /// `otpauth://totp/...` / `otpauth://hotp/...` URIs, or several of these separated by whitespace/newlines.
    /// Unknown/invalid parts are skipped. Never throws on garbage input.
    public static List<OtpAccount> Parse(string text)
    {
        var result = new List<OtpAccount>();
        foreach (var line in UriChunks(text ?? ""))
        {
            var chunk = CutAtWhitespace(line);
            if (chunk.StartsWith("otpauth-migration:", StringComparison.OrdinalIgnoreCase))
            {
                var found = ParseMigration(chunk);
                // Fallback: the base64 '+' may have been turned into spaces (form-decoding) — use the whole line.
                result.AddRange(found.Count == 0 && chunk != line ? ParseMigration(line) : found);
            }
            else if (ParseOtpAuth(chunk) is OtpAccount a)
            {
                result.Add(a);
            }
        }
        return result;
    }

    /// Finds every `otpauth://` / `otpauth-migration://` occurrence and cuts out the URI that starts there.
    private static List<string> UriChunks(string text)
    {
        var starts = new List<int>();
        int from = 0;
        while (from < text.Length)
        {
            int r = text.IndexOf("otpauth", from, StringComparison.OrdinalIgnoreCase);
            if (r < 0) break;
            int upper = r + 7;
            var rest = text[upper..];
            if (rest.StartsWith("://", StringComparison.OrdinalIgnoreCase) || rest.StartsWith("-migration://", StringComparison.OrdinalIgnoreCase))
                starts.Add(r);
            from = upper;
        }
        var chunks = new List<string>();
        for (int n = 0; n < starts.Count; n++)
        {
            int start = starts[n];
            int stop = n + 1 < starts.Count ? starts[n + 1] : text.Length;
            var s = text[start..stop];
            int nl = IndexOfNewline(s);
            if (nl >= 0) s = s[..nl];                        // a URI never spans lines
            var trimmed = TrimJunk(s);
            if (trimmed.Length > 0) chunks.Add(trimmed);
        }
        return chunks;
    }

    private static bool IsNewline(char c) => c is '\n' or '\r' or '\u000B' or '\u000C' or '\u0085' or '\u2028' or '\u2029';

    private static int IndexOfNewline(string s)
    {
        for (int i = 0; i < s.Length; i++) if (IsNewline(s[i])) return i;
        return -1;
    }

    /// A URI ends at the first whitespace after its '?' (labels pasted unencoded may contain spaces).
    private static string CutAtWhitespace(string s)
    {
        int q = s.IndexOf('?');
        if (q < 0) return s;
        for (int i = q; i < s.Length; i++)
            if (char.IsWhiteSpace(s[i])) return TrimJunk(s[..i]);
        return s;
    }

    private static bool IsJunk(char c) =>
        c == '\t' || CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.SpaceSeparator || c is '"' or '\'' or '<' or '>' or ',' or ';';

    private static string TrimJunk(string s)
    {
        int start = 0, end = s.Length;
        while (start < end && IsJunk(s[start])) start++;
        while (end > start && IsJunk(s[end - 1])) end--;
        return s[start..end];
    }

    /// Splits "a=b&c=d" into raw (still percent-encoded) pairs; names lowercased. First occurrence wins.
    private static Dictionary<string, string> RawQuery(string query)
    {
        var q = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var part in query.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            int eq = part.IndexOf('=');
            var rawKey = eq >= 0 ? part[..eq] : part;
            var key = (PercentCoding.Decode(rawKey) ?? rawKey).ToLowerInvariant();
            q.TryAdd(key, eq >= 0 ? part[(eq + 1)..] : "");
        }
        return q;
    }

    private static string DecodePercent(string s) => PercentCoding.Decode(s) ?? s;

    private static List<OtpAccount> ParseMigration(string uri)
    {
        int qi = uri.IndexOf('?');
        if (qi < 0) return new List<OtpAccount>();
        if (!RawQuery(uri[(qi + 1)..]).TryGetValue("data", out var raw)) return new List<OtpAccount>();
        var b64 = PercentCoding.Decode(raw) ?? raw;
        b64 = b64.Replace(" ", "+").Replace("-", "+").Replace("_", "/");   // '+' that got form-decoded to space
        b64 = new string(b64.Where(c => !char.IsWhiteSpace(c) && c != '=').ToArray());
        if (b64.Length % 4 == 1) return new List<OtpAccount>();
        b64 += new string('=', (4 - b64.Length % 4) % 4);
        byte[] data;
        try { data = Convert.FromBase64String(b64); }
        catch (FormatException) { return new List<OtpAccount>(); }
        return DecodePayload(data);
    }

    /// Decodes a protobuf MigrationPayload. Invalid OtpParameters entries are skipped.
    private static List<OtpAccount> DecodePayload(byte[] bytes)
    {
        var accounts = new List<OtpAccount>();
        var top = ProtoReader.Fields(new ArraySegment<byte>(bytes));
        if (top == null) return accounts;
        foreach (var (topField, topValue) in top)
        {
            if (topField != 1 || topValue.Kind != ProtoKind.Bytes) continue;
            var f = ProtoReader.Fields(topValue.Data);
            if (f == null) continue;
            byte[] secret = Array.Empty<byte>();
            string name = "", issuer = "";
            ulong alg = 0, digits = 0, type = 0, counter = 0;
            foreach (var (field, value) in f)
            {
                switch (field, value.Kind)
                {
                    case (1, ProtoKind.Bytes): secret = value.Data.ToArray(); break;
                    case (2, ProtoKind.Bytes): name = Encoding.UTF8.GetString(value.Data.AsSpan()); break;
                    case (3, ProtoKind.Bytes): issuer = Encoding.UTF8.GetString(value.Data.AsSpan()); break;
                    case (4, ProtoKind.Varint): alg = value.Number; break;
                    case (5, ProtoKind.Varint): digits = value.Number; break;
                    case (6, ProtoKind.Varint): type = value.Number; break;
                    case (7, ProtoKind.Varint): counter = value.Number; break;
                }
            }
            if (secret.Length == 0) continue;
            (issuer, name) = SplitName(name, issuer);
            accounts.Add(new OtpAccount
            {
                Issuer = issuer,
                Name = name,
                Secret = secret,
                Algorithm = alg is >= 1 and <= 4 ? Algorithms[(int)alg - 1] : "SHA1",
                Digits = digits == 2 ? 8 : 6,
                Period = 30,
                IsHotp = type == 1,
                Counter = counter,
            });
        }
        return accounts;
    }

    /// Google's `name` is sometimes "Issuer:account". Split when issuer is empty; drop a redundant "Issuer:" prefix.
    private static (string Issuer, string Name) SplitName(string name, string issuer)
    {
        int c = name.IndexOf(':');
        if (issuer.Length == 0 && c >= 0)
            return (CsvImporter.TrimSpaces(name[..c]), CsvImporter.TrimSpaces(name[(c + 1)..]));
        if (issuer.Length > 0 && name.StartsWith(issuer + ":", StringComparison.Ordinal))
            return (issuer, CsvImporter.TrimSpaces(name[(issuer.Length + 1)..]));
        return (issuer, name);
    }

    private static OtpAccount? ParseOtpAuth(string uri)
    {
        int schemeEnd = uri.IndexOf("://", StringComparison.Ordinal);
        if (schemeEnd < 0) return null;
        var afterScheme = uri[(schemeEnd + 3)..];
        int slash = afterScheme.IndexOf('/');
        if (slash < 0) return null;
        var type = afterScheme[..slash].ToLowerInvariant();
        if (type != "totp" && type != "hotp") return null;
        var rest = afterScheme[(slash + 1)..];
        int qi = rest.IndexOf('?');
        if (qi < 0) qi = rest.Length;
        var rawLabel = rest[..qi];
        var q = qi < rest.Length ? RawQuery(rest[(qi + 1)..]) : new Dictionary<string, string>(StringComparer.Ordinal);

        if (!q.TryGetValue("secret", out var secretRaw)) return null;
        var secret = Base32.Decode(DecodePercent(secretRaw));
        if (secret == null || secret.Length == 0) return null;

        // Label: "Issuer:account" (separator may be literal ':' or %3A) or just "account".
        string prefix = "", account;
        int colon = rawLabel.IndexOf(':');
        if (colon >= 0)
        {
            prefix = DecodePercent(rawLabel[..colon]);
            account = DecodePercent(rawLabel[(colon + 1)..]);
        }
        else
        {
            var label = DecodePercent(rawLabel);
            int lc = label.IndexOf(':');
            if (!q.ContainsKey("issuer") && lc >= 0)
            {
                prefix = label[..lc]; account = label[(lc + 1)..];
            }
            else
            {
                account = label;
            }
        }
        account = CsvImporter.TrimSpaces(account);
        var issuer = q.TryGetValue("issuer", out var iss) ? DecodePercent(iss) : CsvImporter.TrimSpaces(prefix);

        var a = new OtpAccount { Issuer = issuer, Name = account, Secret = secret, IsHotp = type == "hotp" };
        if (q.TryGetValue("algorithm", out var algRaw))
        {
            var alg = DecodePercent(algRaw).ToUpperInvariant().Replace("-", "");
            if (Algorithms.Contains(alg)) a.Algorithm = alg;
        }
        if (q.TryGetValue("digits", out var ds) && int.TryParse(ds, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var d) && d is >= 6 and <= 8)
            a.Digits = d;
        if (q.TryGetValue("period", out var ps) && int.TryParse(ps, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var p) && p > 0 && p <= 86_400)
            a.Period = p;
        if (q.TryGetValue("counter", out var cs) && ulong.TryParse(cs, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var cnt))
            a.Counter = cnt;
        return a;
    }

    // ───────── Export ─────────

    /// Google-Authenticator-compatible export payloads, `batchSize` accounts per QR, with version=1, batch_size,
    /// batch_index, batch_id set like Google does. The migration format cannot carry period (always 30) or digits
    /// other than 6/8 (others export as 6).
    public static List<string> MigrationUris(IReadOnlyList<OtpAccount> accounts, int batchSize = 8)
    {
        var result = new List<string>();
        if (accounts.Count == 0) return result;
        int per = Math.Max(1, batchSize);
        var batches = new List<List<OtpAccount>>();
        for (int s = 0; s < accounts.Count; s += per)
            batches.Add(accounts.Skip(s).Take(per).ToList());
        long batchId = RandomNumberGenerator.GetInt32(int.MaxValue) + 1L;   // 1 … Int32.MaxValue
        for (int index = 0; index < batches.Count; index++)
        {
            var w = new ProtoWriter();
            foreach (var a in batches[index])
            {
                var p = new ProtoWriter();
                p.Bytes(1, a.Secret);
                p.String(2, a.Name);
                p.String(3, a.Issuer);
                int algIndex = Array.IndexOf(Algorithms, (a.Algorithm ?? "").ToUpperInvariant());
                p.Int(4, (algIndex < 0 ? 0 : algIndex) + 1);
                p.Int(5, a.Digits == 8 ? 2 : 1);
                p.Int(6, a.IsHotp ? 1 : 2);
                if (a.IsHotp) p.UInt(7, a.Counter);
                w.Bytes(1, p.ToArray());
            }
            w.Int(2, 1);                    // version
            w.Int(3, batches.Count);        // batch_size = number of QR codes in the set
            w.Int(4, index);                // batch_index
            w.Int(5, batchId);              // batch_id, shared by all codes in the set
            var b64 = Convert.ToBase64String(w.ToArray());
            result.Add("otpauth-migration://offline?data=" + PercentEncode(b64));
        }
        return result;
    }

    /// otpauth://totp/Issuer:name?secret=BASE32&issuer=Issuer&algorithm=SHA1&digits=6&period=30 (hotp uses counter=).
    public static string OtpauthUri(OtpAccount a)
    {
        var label = a.Issuer.Length == 0 ? PercentEncode(a.Name) : PercentEncode(a.Issuer) + ":" + PercentEncode(a.Name);
        var parameters = new List<string> { "secret=" + Base32.Encode(a.Secret) };
        // An empty issuer= keeps a ':' inside the account name from being read back as an issuer prefix.
        if (a.Issuer.Length > 0 || a.Name.Contains(':')) parameters.Add("issuer=" + PercentEncode(a.Issuer));
        parameters.Add("algorithm=" + PercentEncode((a.Algorithm ?? "SHA1").ToUpperInvariant()));
        parameters.Add("digits=" + a.Digits.ToString(CultureInfo.InvariantCulture));
        parameters.Add(a.IsHotp
            ? "counter=" + a.Counter.ToString(CultureInfo.InvariantCulture)
            : "period=" + a.Period.ToString(CultureInfo.InvariantCulture));
        return $"otpauth://{(a.IsHotp ? "hotp" : "totp")}/{label}?" + string.Join("&", parameters);
    }

    private static string PercentEncode(string s) => PercentCoding.Encode(s, PercentCoding.IsUnreserved);
}
