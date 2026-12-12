using System.IO;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using Copia.Vault;

namespace Copia.Clipboard;

/// Quick "paste as…" transforms (same cases as the Mac app's TextTransform).
public enum TextTransform
{
    Plain, Trim, Upper, Lower, Title, Sentence, Slug, Camel, Snake,
    JsonPretty, JsonMinify, UrlEncode, UrlDecode, Base64Encode, Base64Decode, RemoveLineBreaks, SortLines, DedupeLines
}

public static class TextTransforms
{
    public static IReadOnlyList<TextTransform> All { get; } = Enum.GetValues<TextTransform>();

    public static string Label(TextTransform t) => t switch
    {
        TextTransform.Plain => "Plain text",
        TextTransform.Trim => "Trim whitespace",
        TextTransform.Upper => "UPPERCASE",
        TextTransform.Lower => "lowercase",
        TextTransform.Title => "Title Case",
        TextTransform.Sentence => "Sentence case",
        TextTransform.Slug => "slug-case",
        TextTransform.Camel => "camelCase",
        TextTransform.Snake => "snake_case",
        TextTransform.JsonPretty => "Format JSON",
        TextTransform.JsonMinify => "Minify JSON",
        TextTransform.UrlEncode => "URL encode",
        TextTransform.UrlDecode => "URL decode",
        TextTransform.Base64Encode => "Base64 encode",
        TextTransform.Base64Decode => "Base64 decode",
        TextTransform.RemoveLineBreaks => "Join lines",
        TextTransform.SortLines => "Sort lines",
        TextTransform.DedupeLines => "Remove duplicate lines",
        _ => t.ToString()
    };

    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    /// Null when the transform does not apply (invalid JSON, bad base64 / percent escapes…).
    public static string? Apply(TextTransform t, string s)
    {
        s ??= "";
        switch (t)
        {
            case TextTransform.Plain: return s;
            case TextTransform.Trim: return s.Trim();
            case TextTransform.Upper: return s.ToUpperInvariant();
            case TextTransform.Lower: return s.ToLowerInvariant();
            case TextTransform.Title: return Capitalized(s);
            case TextTransform.Sentence:
            {
                var lower = s.ToLowerInvariant();
                return lower.Length == 0 ? lower : char.ToUpperInvariant(lower[0]) + lower[1..];
            }
            case TextTransform.Slug: return string.Join("-", Words(s));
            case TextTransform.Snake: return string.Join("_", Words(s));
            case TextTransform.Camel:
            {
                var w = Words(s);
                if (w.Count == 0) return "";
                return w[0] + string.Concat(w.Skip(1).Select(x => char.ToUpperInvariant(x[0]) + x[1..]));
            }
            case TextTransform.JsonPretty: return ReformatJson(s, pretty: true);
            case TextTransform.JsonMinify: return ReformatJson(s, pretty: false);
            case TextTransform.UrlEncode:
                // urlQueryAllowed minus "&=+?#"
                return PercentCoding.Encode(s, c => char.IsAsciiLetterOrDigit(c) || "!$'()*,-./:;@_~".Contains(c));
            case TextTransform.UrlDecode: return PercentCoding.Decode(s);
            case TextTransform.Base64Encode: return Convert.ToBase64String(Encoding.UTF8.GetBytes(s));
            case TextTransform.Base64Decode:
            {
                var clean = new string(s.Trim().Where(c => char.IsAsciiLetterOrDigit(c) || c is '+' or '/' or '=').ToArray());
                try { return StrictUtf8.GetString(Convert.FromBase64String(clean)); }
                catch (Exception e) when (e is FormatException or DecoderFallbackException) { return null; }
            }
            case TextTransform.RemoveLineBreaks:
                return string.Join(" ", Lines(s).Select(TrimSpaces).Where(l => l.Length > 0));
            case TextTransform.SortLines:
            {
                var lines = Lines(s);
                lines.Sort((a, b) => string.Compare(a, b, StringComparison.CurrentCultureIgnoreCase));
                return string.Join("\n", lines);
            }
            case TextTransform.DedupeLines:
            {
                var seen = new HashSet<string>(StringComparer.Ordinal);
                return string.Join("\n", Lines(s).Where(seen.Add));
            }
            default: return s;
        }
    }

    /// Foundation's `capitalized`: words are delimited by whitespace; first letter upper, the rest lower.
    private static string Capitalized(string s)
    {
        var sb = new StringBuilder(s.Length);
        bool atWordStart = true;
        foreach (var c in s)
        {
            if (char.IsWhiteSpace(c)) { sb.Append(c); atWordStart = true; continue; }
            sb.Append(atWordStart ? char.ToUpperInvariant(c) : char.ToLowerInvariant(c));
            atWordStart = false;
        }
        return sb.ToString();
    }

    private static List<string> Words(string s)
    {
        // split camelCase boundaries too
        var spaced = Regex.Replace(s, "([a-z0-9])([A-Z])", "$1 $2");
        return Regex.Split(spaced.ToLowerInvariant(), @"[^\p{L}\p{M}\p{N}]+").Where(w => w.Length > 0).ToList();
    }

    /// `components(separatedBy: .newlines)` — every newline character separates (so "\r\n" yields an empty line too).
    private static List<string> Lines(string s) =>
        s.Split(new[] { '\n', '\r', '\u000B', '\u000C', '\u0085', '\u2028', '\u2029' }).ToList();

    private static string TrimSpaces(string s) => s.Trim(' ', '\t', ' ');

    private static string? ReformatJson(string s, bool pretty)
    {
        try
        {
            using var doc = JsonDocument.Parse(s, new JsonDocumentOptions { AllowTrailingCommas = false });
            using var ms = new MemoryStream();
            using (var w = new Utf8JsonWriter(ms, new JsonWriterOptions
                   {
                       Indented = pretty,
                       Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
                   }))
            {
                Write(w, doc.RootElement, sortKeys: pretty);
            }
            return Encoding.UTF8.GetString(ms.ToArray());
        }
        catch (JsonException) { return null; }
    }

    private static void Write(Utf8JsonWriter w, JsonElement e, bool sortKeys)
    {
        switch (e.ValueKind)
        {
            case JsonValueKind.Object:
                w.WriteStartObject();
                var props = e.EnumerateObject().ToList();
                if (sortKeys) props = props.OrderBy(p => p.Name, StringComparer.Ordinal).ToList();
                foreach (var p in props)
                {
                    w.WritePropertyName(p.Name);
                    Write(w, p.Value, sortKeys);
                }
                w.WriteEndObject();
                break;
            case JsonValueKind.Array:
                w.WriteStartArray();
                foreach (var item in e.EnumerateArray()) Write(w, item, sortKeys);
                w.WriteEndArray();
                break;
            default:
                e.WriteTo(w);
                break;
        }
    }
}
