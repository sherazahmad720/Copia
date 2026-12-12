using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Copia.Core;

/// JSON that is byte-compatible with the Mac app's Swift Codable files:
///  • camelCase keys (Swift property names), enums as lowercase strings
///  • dates as ISO-8601 without fractional seconds ("2026-11-24T00:06:12Z") — Swift's .iso8601 rejects fractions
///  • UUIDs uppercase, Data as base64 (System.Text.Json default for byte[])
public static class Json
{
    public static readonly JsonSerializerOptions Options = Create(false);
    public static readonly JsonSerializerOptions Pretty = Create(true);

    private static JsonSerializerOptions Create(bool pretty)
    {
        var o = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
            WriteIndented = pretty,
            PropertyNameCaseInsensitive = true,
            AllowTrailingCommas = true,
            ReadCommentHandling = JsonCommentHandling.Skip,
            NumberHandling = JsonNumberHandling.AllowReadingFromString,
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        };
        o.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: true));
        o.Converters.Add(new IsoDateConverter());
        o.Converters.Add(new NullableIsoDateConverter());
        o.Converters.Add(new UpperGuidConverter());
        return o;
    }

    public static T? Read<T>(string path)
    {
        if (!File.Exists(path)) return default;
        using var s = File.OpenRead(path);
        return JsonSerializer.Deserialize<T>(s, Options);
    }

    public static T? Parse<T>(string json) => JsonSerializer.Deserialize<T>(json, Options);
    public static T? Parse<T>(byte[] utf8) => JsonSerializer.Deserialize<T>(utf8, Options);
    public static byte[] Bytes<T>(T value, bool pretty = false) => JsonSerializer.SerializeToUtf8Bytes(value, pretty ? Pretty : Options);
    public static string String<T>(T value, bool pretty = false) => JsonSerializer.Serialize(value, pretty ? Pretty : Options);

    /// Atomic write (temp file + replace).
    public static void Write<T>(string path, T value, bool pretty = false) => WriteBytes(path, Bytes(value, pretty));

    public static void WriteBytes(string path, byte[] data)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var tmp = path + ".tmp";
        File.WriteAllBytes(tmp, data);
        File.Move(tmp, path, overwrite: true);
    }
}

public sealed class IsoDateConverter : JsonConverter<DateTime>
{
    public override DateTime Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Number) // Swift's default (seconds since 2001-01-01) — tolerate it
            return new DateTime(2001, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds(reader.GetDouble());
        var s = reader.GetString();
        return DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var d)
            ? d : DateTime.UtcNow;
    }

    public override void Write(Utf8JsonWriter writer, DateTime value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture));
}

public sealed class NullableIsoDateConverter : JsonConverter<DateTime?>
{
    private static readonly IsoDateConverter Inner = new();
    public override DateTime? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        reader.TokenType == JsonTokenType.Null ? null : Inner.Read(ref reader, typeof(DateTime), options);

    public override void Write(Utf8JsonWriter writer, DateTime? value, JsonSerializerOptions options)
    {
        if (value is null) writer.WriteNullValue(); else Inner.Write(writer, value.Value, options);
    }
}

public sealed class UpperGuidConverter : JsonConverter<Guid>
{
    public override Guid Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        Guid.TryParse(reader.GetString(), out var g) ? g : Guid.NewGuid();

    public override void Write(Utf8JsonWriter writer, Guid value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.ToString("D").ToUpperInvariant());
}

#if !COPIA_TESTS
/// Coalesces bursts of changes into one disk write (UI thread timer).
public sealed class DebouncedSaver
{
    private readonly System.Windows.Threading.DispatcherTimer _timer;
    private readonly Action _save;

    public DebouncedSaver(Action save, int milliseconds = 600)
    {
        _save = save;
        _timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(milliseconds) };
        _timer.Tick += (_, _) => Flush();
    }

    public void Schedule() { _timer.Stop(); _timer.Start(); }

    public void Flush()
    {
        _timer.Stop();
        try { _save(); } catch (Exception e) { System.Diagnostics.Debug.WriteLine($"Copia save failed: {e}"); }
    }
}
#endif
