using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using Copia.Core;

namespace Copia.Vault;

// ───────────────────────────── Generator ─────────────────────────────

public static class PasswordGenerator
{
    /// Uniform integer in [0, upper) from the OS CSPRNG, rejection sampling → no modulo bias.
    internal static int Uniform(int upper)
    {
        if (upper <= 0) throw new ArgumentOutOfRangeException(nameof(upper));
        uint u = (uint)upper;
        uint limit = uint.MaxValue - uint.MaxValue % u;
        Span<byte> buf = stackalloc byte[4];
        while (true)
        {
            RandomNumberGenerator.Fill(buf);
            uint r = BitConverter.ToUInt32(buf);
            if (r < limit) return (int)(r % u);
        }
    }

    public static string Generate(GeneratorOptions o)
    {
        switch ((o.Mode ?? "random").Trim().ToLowerInvariant())
        {
            case "pin":
            {
                var n = Math.Max(4, o.PinLength);
                var chars = new char[n];
                for (int i = 0; i < n; i++) chars[i] = (char)('0' + Uniform(10));
                return new string(chars);
            }
            case "passphrase":
            {
                var list = WordList.Words;
                var words = new string[Math.Max(3, o.Words)];
                for (int i = 0; i < words.Length; i++) words[i] = list[Uniform(list.Count)];
                if (o.CapitalizeWords)
                    for (int i = 0; i < words.Length; i++)
                        words[i] = words[i].Length == 0 ? words[i] : char.ToUpperInvariant(words[i][0]) + words[i][1..];
                if (o.IncludeNumber)
                {
                    var i = Uniform(words.Length);
                    words[i] += Uniform(10).ToString(CultureInfo.InvariantCulture);
                }
                return string.Join(o.Separator ?? "", words);
            }
            default:
            {
                const string ambiguous = "Il1O0o|`'\"";
                string Clean(string s) => o.AvoidAmbiguous ? new string(s.Where(c => !ambiguous.Contains(c)).ToArray()) : s;
                var sets = new List<string>();
                if (o.Lowercase) sets.Add(Clean("abcdefghijklmnopqrstuvwxyz"));
                if (o.Uppercase) sets.Add(Clean("ABCDEFGHIJKLMNOPQRSTUVWXYZ"));
                if (o.Digits) sets.Add(Clean("0123456789"));
                if (o.Symbols) sets.Add(Clean("!@#$%^&*()-_=+[]{};:,.?/~"));
                if (sets.Count == 0) sets.Add("abcdefghijklmnopqrstuvwxyz");
                var all = string.Concat(sets);
                var length = Math.Max(o.Length, sets.Count);
                var chars = new List<char>(length);
                foreach (var set in sets) chars.Add(set[Uniform(set.Length)]);
                while (chars.Count < length) chars.Add(all[Uniform(all.Length)]);
                // Fisher–Yates so the required characters are not always first
                for (int i = chars.Count - 1; i > 0; i--)
                {
                    int j = Uniform(i + 1);
                    (chars[i], chars[j]) = (chars[j], chars[i]);
                }
                return new string(chars.ToArray());
            }
        }
    }
}

/// Passphrase words. The Mac app reads /usr/share/dict/words; Windows has no system word list,
/// so Copia ships ~500 common English words (≈ 9 bits each — use 5+ words).
public static class WordList
{
    public static readonly IReadOnlyList<string> Words = (
        "able acid acorn actor adapt admit adult agent agree ahead alarm album alert alien alley allow alpha amber " +
        "amount angel anger angle animal ankle answer apple apron arena argue armor army arrow artist aspect atlas " +
        "atom attic audio aunt autumn avenue award awake bacon badge bagel baker balcony ballet bamboo banana band " +
        "banjo banner barrel basil basket batch beach beacon beard beaver become bench berry bicycle bird biscuit " +
        "blade blanket blast blend bloom blossom board boat bold bonus book border bottle bounce bowl brain branch " +
        "brave bread breeze brick bridge bright brisk broom brush bubble bucket budget buffalo bundle burst butter " +
        "button cabin cable cactus camel camera canal candle candy canoe canvas canyon carbon cargo carpet carrot " +
        "castle cattle cedar cellar cement cereal chair chalk chapel charm cheese cherry chess chimney choice circle " +
        "citrus civic clay cliff clock cloud clover coach coast cobalt cocoa coffee comet comfort copper coral cotton " +
        "cougar couch country cousin cover coyote cradle craft crane crater crayon cream credit crisp crown crystal " +
        "cube curtain cushion custom cycle daisy dance dawn decade delta denim desert design detail dial diary dinner " +
        "dolphin donkey door dragon drama dream drift drum eagle early earth easel echo eclipse edge elbow elder ember " +
        "empire energy engine escape event exact fabric falcon family fancy farmer feast feather fence ferry fiber " +
        "field figure filter finger flame flash flavor fleet flight flint flower fluid flute focus forest fossil " +
        "fountain frame fresh frost fruit galaxy garden garlic gate gentle giant ginger glacier glass globe glove " +
        "golden gospel grain grape gravel green grid guitar habit hammer harbor harvest hazel heart helmet herb hero " +
        "hockey honey hood horizon hotel humble hunter igloo indigo insect island ivory jacket jaguar jelly jewel " +
        "jigsaw jolly journey jungle kayak kettle kitten kiwi koala ladder lagoon lake lamp lantern laser lava lawn " +
        "leader lemon lens letter level light lilac limit linen lion liquid lizard lobster locket lotus lucky lunar " +
        "magnet mango maple marble market meadow medal melody melon mercury metal method meteor middle mirror mitten " +
        "model monkey moose motor mountain muffin museum music napkin native nature nectar needle nickel noble noodle " +
        "north number nutmeg oasis ocean olive onion opera orange orbit orchid otter oven oxygen paddle palace panda " +
        "paper parade parrot pasta peach peanut pebble pencil pepper piano pickle pillow pilot pirate planet plaza " +
        "pocket poem polar pony poppy portal potato prairie prism puzzle quartz queen quiet quill rabbit radar radio " +
        "raft rain random raven reef relay ribbon river robin rocket rose ruby saddle safari salad salmon sample " +
        "sandal satin scarf school season shadow shell shelter signal silver simple sketch sleigh slogan smoke snack " +
        "socket solar sonic spark spider spring square squid stable star statue steam stone storm studio sugar summer " +
        "sunset super swan sweater table tablet talent teapot temple tennis thunder ticket tiger timber toast tomato " +
        "topaz tower track tractor trail travel tulip tunnel turtle tuxedo umbrella unicorn union urban valley vapor " +
        "velvet violet violin vision voyage wagon walnut walrus water whale wheat window winter wizard wonder yacht " +
        "yellow yogurt zebra zenith zephyr zinnia " +
        "").Split(' ', StringSplitOptions.RemoveEmptyEntries).Distinct(StringComparer.Ordinal).ToArray();
}

// ───────────────────────────── Strength ─────────────────────────────

public readonly record struct Strength(int Score, double Bits)
{
    private static readonly string[] Labels = { "Very weak", "Weak", "Fair", "Strong", "Excellent" };
    public string Label => Labels[Math.Clamp(Score, 0, 4)];
}

public static class PasswordStrength
{
    private static readonly HashSet<string> Common = new(StringComparer.Ordinal)
    {
        "password", "123456", "12345678", "123456789", "qwerty", "abc123", "111111", "letmein", "welcome", "admin",
        "iloveyou", "monkey", "dragon", "football", "baseball", "master", "sunshine", "princess", "password1",
        "qwerty123", "1q2w3e4r", "pakistan", "000000", "1234567890", "zaq12wsx", "asdfgh", "passw0rd"
    };

    public static Strength Evaluate(string pw)
    {
        if (string.IsNullOrEmpty(pw)) return new Strength(0, 0);
        if (Common.Contains(pw.ToLowerInvariant())) return new Strength(0, 5);
        int pool = 0;
        if (pw.Any(char.IsLower)) pool += 26;
        if (pw.Any(char.IsUpper)) pool += 26;
        if (pw.Any(char.IsNumber)) pool += 10;
        if (pw.Any(c => !char.IsLetter(c) && !char.IsNumber(c))) pool += 32;

        // Swift counts Characters (grapheme clusters) — so do we.
        var elements = TextElements(pw);
        double bits = elements.Count * Math.Log2(Math.Max(pool, 2));
        // penalise repeats and sequences
        int unique = elements.Distinct(StringComparer.Ordinal).Count();
        if (unique < elements.Count / 2) bits *= 0.6;
        var lower = pw.ToLowerInvariant();
        foreach (var seq in new[] { "abcdef", "123456", "qwerty", "asdf", "zxcv" })
            if (lower.Contains(seq, StringComparison.Ordinal)) bits *= 0.7;
        int score = bits switch
        {
            < 28.0 => 0,
            < 40.0 => 1,
            < 60.0 => 2,
            < 80.0 => 3,
            _ => 4
        };
        return new Strength(score, bits);
    }

    private static List<string> TextElements(string s)
    {
        var list = new List<string>(s.Length);
        var e = StringInfo.GetTextElementEnumerator(s);
        while (e.MoveNext()) list.Add(e.GetTextElement());
        return list;
    }
}

// ───────────────────────────── TOTP (RFC 6238) ─────────────────────────────

public sealed class TotpConfig
{
    public byte[] Secret { get; set; } = Array.Empty<byte>();
    public int Digits { get; set; } = 6;
    public int Period { get; set; } = 30;
    public string Algorithm { get; set; } = "SHA1";

    /// Accepts a raw base32 secret or a full `otpauth://totp/…` URI.
    public static TotpConfig? Parse(string input)
    {
        var s = (input ?? "").Trim();
        if (s.StartsWith("otpauth://", StringComparison.OrdinalIgnoreCase))
        {
            var q = new Dictionary<string, string>(StringComparer.Ordinal);
            var qi = s.IndexOf('?');
            var hash = s.IndexOf('#');
            if (qi >= 0)
            {
                var query = hash > qi ? s[(qi + 1)..hash] : s[(qi + 1)..];
                foreach (var part in query.Split('&', StringSplitOptions.RemoveEmptyEntries))
                {
                    var eq = part.IndexOf('=');
                    var name = PercentCoding.Decode(eq >= 0 ? part[..eq] : part) ?? (eq >= 0 ? part[..eq] : part);
                    var value = eq >= 0 ? (PercentCoding.Decode(part[(eq + 1)..]) ?? part[(eq + 1)..]) : "";
                    q.TryAdd(name.ToLowerInvariant(), value);
                }
            }
            if (!q.TryGetValue("secret", out var secretText)) return null;
            var secret = Base32.Decode(secretText);
            if (secret == null) return null;
            var c = new TotpConfig { Secret = secret };
            if (q.TryGetValue("digits", out var ds) && int.TryParse(ds, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var d) && d is >= 6 and <= 8)
                c.Digits = d;
            if (q.TryGetValue("period", out var ps) && int.TryParse(ps, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var p) && p > 0)
                c.Period = p;
            if (q.TryGetValue("algorithm", out var al))
            {
                var a = al.ToUpperInvariant();
                if (a is "SHA1" or "SHA256" or "SHA512") c.Algorithm = a;
            }
            return c;
        }
        var raw = Base32.Decode(s);
        if (raw == null || raw.Length == 0) return null;
        return new TotpConfig { Secret = raw };
    }

    private int SafePeriod => Period > 0 ? Period : 30;

    private static double UnixSeconds(DateTime? atUtc)
    {
        var t = atUtc ?? DateTime.UtcNow;
        if (t.Kind == DateTimeKind.Local) t = t.ToUniversalTime();
        return (t - DateTime.UnixEpoch).TotalSeconds;
    }

    public string Code(DateTime? atUtc = null)
    {
        var digits = Math.Clamp(Digits, 1, 9);
        ulong counter = (ulong)Math.Max(0, Math.Floor(UnixSeconds(atUtc) / SafePeriod));
        var msg = new byte[8];
        BinaryPrimitives.WriteUInt64BigEndian(msg, counter);
        byte[] mac = Algorithm switch
        {
            "SHA256" => HMACSHA256.HashData(Secret, msg),
            "SHA512" => HMACSHA512.HashData(Secret, msg),
            _ => HMACSHA1.HashData(Secret, msg)
        };
        int offset = mac[^1] & 0x0f;
        uint bin = ((uint)(mac[offset] & 0x7f) << 24) | ((uint)mac[offset + 1] << 16) | ((uint)mac[offset + 2] << 8) | mac[offset + 3];
        uint mod = 1;
        for (int i = 0; i < digits; i++) mod *= 10;
        return (bin % mod).ToString(CultureInfo.InvariantCulture).PadLeft(digits, '0');
    }

    public int SecondsRemaining(DateTime? atUtc = null)
    {
        var period = SafePeriod;
        return period - (int)((long)UnixSeconds(atUtc) % period);
    }
}

// ───────────────────────────── Base32 (RFC 4648, no padding) ─────────────────────────────

public static class Base32
{
    private const string Alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";

    /// Ignores '=', spaces and '-'; case-insensitive. Null on invalid characters or empty output.
    public static byte[]? Decode(string input)
    {
        if (string.IsNullOrEmpty(input)) return null;
        int bits = 0, value = 0;
        var output = new List<byte>(input.Length * 5 / 8 + 1);
        foreach (var raw in input.ToUpperInvariant())
        {
            if (raw is '=' or ' ' or '-') continue;
            var idx = Alphabet.IndexOf(raw);
            if (idx < 0) return null;
            value = ((value << 5) | idx) & 0xFFFFF;   // only the low 13 bits are ever read
            bits += 5;
            if (bits >= 8)
            {
                output.Add((byte)((value >> (bits - 8)) & 0xff));
                bits -= 8;
            }
        }
        return output.Count == 0 ? null : output.ToArray();
    }

    public static string Encode(byte[] data)
    {
        var sb = new System.Text.StringBuilder((data.Length * 8 + 4) / 5);
        int buffer = 0, bits = 0;
        foreach (var b in data)
        {
            buffer = (buffer << 8) | b;
            bits += 8;
            while (bits >= 5)
            {
                sb.Append(Alphabet[(buffer >> (bits - 5)) & 0x1f]);
                bits -= 5;
            }
            buffer &= (1 << bits) - 1;
        }
        if (bits > 0) sb.Append(Alphabet[(buffer << (5 - bits)) & 0x1f]);
        return sb.ToString();
    }
}
