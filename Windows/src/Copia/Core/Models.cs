using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Copia.Core;

// ───────────────────────────── Clipboard ─────────────────────────────

public enum ClipKind { Text, Link, Color, Image, File }

public static class ClipKindInfo
{
    public static string Label(this ClipKind k) => k switch
    {
        ClipKind.Text => "Text", ClipKind.Link => "Links", ClipKind.Color => "Colors",
        ClipKind.Image => "Images", _ => "Files"
    };
}

/// Same shape as the Mac app's ClipItem (clipboard.json is shared).
public sealed class ClipItem
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public ClipKind Kind { get; set; }
    public string? Text { get; set; }
    public byte[]? Rtf { get; set; }
    public string? Html { get; set; }
    public string? ImageFile { get; set; }
    public int? ImageWidth { get; set; }
    public int? ImageHeight { get; set; }
    public int? ImageBytes { get; set; }
    [JsonPropertyName("sourceBundleID")] public string? SourceBundleId { get; set; }   // Windows: process name, e.g. "chrome"
    public string? SourceAppName { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime CopiedAt { get; set; } = DateTime.UtcNow;
    public int UseCount { get; set; }
    public bool IsPinned { get; set; }
    public DateTime? PinnedAt { get; set; }
    public List<string> Tags { get; set; } = new();
    public string? Title { get; set; }
    public string Hash { get; set; } = "";
    public bool IsSensitive { get; set; }
    public DateTime? ExpiresAt { get; set; }

    [JsonIgnore]
    public string DisplayTitle
    {
        get
        {
            if (!string.IsNullOrWhiteSpace(Title)) return Title!;
            switch (Kind)
            {
                case ClipKind.Image:
                    return ImageWidth is int w && ImageHeight is int h ? $"Image {w}×{h}" : "Image";
                case ClipKind.File:
                    var paths = (Text ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries);
                    var first = paths.Length > 0 ? System.IO.Path.GetFileName(paths[0]) : "File";
                    return paths.Length > 1 ? $"{first} +{paths.Length - 1} more" : first;
                default:
                    var t = Regex.Replace((Text ?? "").Trim(), @"\s+", " ");
                    return t.Length == 0 ? "(whitespace)" : (t.Length > 300 ? t[..300] : t);
            }
        }
    }

    [JsonIgnore] public string[] FilePaths => Kind == ClipKind.File ? (Text ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries) : Array.Empty<string>();

    public bool Matches(string query) => SearchQuery.Matches(query, Tags, Title, Text, SourceAppName);

    /// The row label while searching: shows the matching part of a long text.
    public string LabelFor(string? query)
    {
        if (string.IsNullOrWhiteSpace(query) || Kind is not (ClipKind.Text or ClipKind.Link) || !string.IsNullOrWhiteSpace(Title) || Text == null) return DisplayTitle;
        var flat = Regex.Replace((Text.Length > 20_000 ? Text[..20_000] : Text).Trim(), @"\s+", " ");
        if (flat.Length == 0) return DisplayTitle;
        var part = SearchQuery.Excerpt(flat, query);
        return part.Length > 300 ? part[..300] : part;
    }

    private static readonly string[] CodeMarks = { "{", "}", ";", "=>", "func ", "def ", "const ", "</", "SELECT ", " --", "$(" };
    /// Drawn in the mono font when the text reads like code.
    [JsonIgnore]
    public bool LooksLikeCode
    {
        get
        {
            if (Kind != ClipKind.Text || Text == null) return false;
            var t = Text.Length > 4000 ? Text[..4000] : Text;
            return CodeMarks.Where(t.Contains).Take(2).Count() >= 2;
        }
    }

    /// "62 characters · 3 lines", "1200×800 · 240 KB", "2 files"
    [JsonIgnore]
    public string Stats
    {
        get
        {
            switch (Kind)
            {
                case ClipKind.Image: return $"{ImageWidth}×{ImageHeight} · {UI.Ui.Bytes(ImageBytes ?? 0)}";
                case ClipKind.File: return Words.Counted(FilePaths.Length, "file");
                case ClipKind.Text:
                    var t = Text ?? "";
                    var lines = t.Split('\n').Length;
                    return Words.Counted(t.Length, "character") + (lines > 1 ? " · " + Words.Counted(lines, "line") : "");
                default: return "";
            }
        }
    }

    public static string HashOf(byte[] data) => Convert.ToHexString(SHA256.HashData(data).AsSpan(0, 16)).ToLowerInvariant();
    public static string HashOf(string s) => HashOf(Encoding.UTF8.GetBytes(s));
}

public abstract record ClipFilter
{
    public sealed record All : ClipFilter;
    public sealed record Pinned : ClipFilter;
    public sealed record OfKind(ClipKind Kind) : ClipFilter;
    public sealed record Tag(string Name) : ClipFilter;

    public string Label => this switch
    {
        All => "All", Pinned => "Pinned", OfKind k => k.Kind.Label(), Tag t => "#" + t.Name, _ => ""
    };

    public bool Accepts(ClipItem i) => this switch
    {
        All => true, Pinned => i.IsPinned, OfKind k => i.Kind == k.Kind, Tag t => i.Tags.Contains(t.Name), _ => true
    };
}

// ───────────────────────────── Snippets ─────────────────────────────

/// Points a snippet at a vault field instead of storing a copy, so it always types the current value.
public sealed record VaultLink
{
    [JsonPropertyName("itemID")] public Guid ItemId { get; init; }
    public string Field { get; init; } = "";   // see VaultItem.ValueOf
}

public sealed class Snippet
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Keyword { get; set; } = "";
    public string Title { get; set; } = "";
    public string Content { get; set; } = "";
    public string Folder { get; set; } = "";
    public bool IsProtected { get; set; }
    public string? SealedContent { get; set; }
    public VaultLink? VaultLink { get; set; }   // linked: content is read live from the vault
    public int UseCount { get; set; }
    public DateTime? LastUsedAt { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    [JsonIgnore] public string DisplayTitle => string.IsNullOrEmpty(Title) ? Keyword : Title;
    [JsonIgnore] public string Preview => VaultLink != null ? "Linked to vault · always current" : IsProtected ? "•••••• protected" : Regex.Replace(Content, @"\s+", " ");
    /// Using it needs the vault (protected or linked).
    [JsonIgnore] public bool NeedsVault => IsProtected || VaultLink != null;

    public Snippet Clone() => (Snippet)MemberwiseClone();

    /// Fuzzy score for suggestion ranking; null = no match. Mirrors the Mac app.
    public int? Score(string query)
    {
        var q = query.Trim().ToLowerInvariant();
        if (q.Length == 0) return 1 + Math.Min(UseCount, 50);
        var k = Keyword.ToLowerInvariant();
        var t = Title.ToLowerInvariant();
        int? s = null;
        if (k == q) s = 1000;
        else if (k.StartsWith(q)) s = 800 - k.Length;
        else if (t.StartsWith(q)) s = 700 - t.Length;
        else if (t.Split(' ').Any(w => w.StartsWith(q))) s = 600;
        else if (k.Contains(q) || t.Contains(q)) s = 500;
        else if (!IsProtected && Content.ToLowerInvariant().Contains(q)) s = 300;
        else if (q.Contains(' ') && SearchQuery.Matches(q, Array.Empty<string>(), k, t, Folder, IsProtected ? null : Content)) s = 250;
        else if (IsSubsequence(q, k + " " + t)) s = 200;
        return s is int v ? v + Math.Min(UseCount, 50) : null;
    }

    /// A short keyword for a vault field, e.g. "GitHub" + "Password" → "github-pw" (same as the Mac app).
    /// Made unique with a number ("github-pw2") when it's already used.
    public static string SuggestedKeyword(string title, string field, Func<string, bool> isTaken)
    {
        var codes = new Dictionary<string, string>
        {
            ["password"] = "pw", ["username"] = "user", ["account"] = "user", ["website"] = "url", ["note"] = "note", ["notes"] = "note",
            ["number"] = "card", ["security code"] = "cvv", ["pin"] = "pin", ["expiry"] = "exp", ["cardholder"] = "name"
        };
        static string Slug(string s, int max)
        {
            var t = new string(s.ToLowerInvariant().Where(c => c < 128 && char.IsLetterOrDigit(c)).ToArray());
            return t.Length > max ? t[..max] : t;
        }
        var f = codes.TryGetValue(field.ToLowerInvariant(), out var code) ? code : Slug(field, 8);
        var b = string.Join("-", new[] { Slug(title, 12), f }.Where(x => x.Length > 0));
        if (b.Length == 0) b = "vault";
        var k = b;
        for (var n = 2; isTaken(k); n++) k = b + n;
        return k;
    }

    private static bool IsSubsequence(string q, string s)
    {
        int i = 0;
        foreach (var c in s) { if (i < q.Length && q[i] == c) i++; }
        return i == q.Length;
    }
}

// ───────────────────────────── Vault ─────────────────────────────

public enum VaultItemKind { Login, Otp, Note, Card }

public static class VaultKindInfo
{
    public static string Label(this VaultItemKind k) => k switch
    {
        VaultItemKind.Login => "Login", VaultItemKind.Otp => "2FA Code", VaultItemKind.Note => "Secure Note", _ => "Card"
    };
    public static string Plural(this VaultItemKind k) => k switch
    {
        VaultItemKind.Login => "Logins", VaultItemKind.Otp => "2FA Codes", VaultItemKind.Note => "Secure Notes", _ => "Cards"
    };
}

public sealed class CustomField
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "";
    public string Value { get; set; } = "";
    public bool Hidden { get; set; }
}

public sealed class PasswordHistoryEntry
{
    public string Password { get; set; } = "";
    public DateTime ChangedAt { get; set; } = DateTime.UtcNow;
}

/// Same shape as the Mac app's VaultItem (the encrypted payload is interchangeable).
public sealed class VaultItem
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public VaultItemKind Kind { get; set; } = VaultItemKind.Login;
    public string Title { get; set; } = "";
    public string Username { get; set; } = "";
    public string Password { get; set; } = "";
    public List<string> Urls { get; set; } = new();
    public string TotpSecret { get; set; } = "";
    public string Notes { get; set; } = "";
    public List<string> Tags { get; set; } = new();
    public bool Favorite { get; set; }
    public List<CustomField> CustomFields { get; set; } = new();
    public string Cardholder { get; set; } = "";
    public string CardNumber { get; set; } = "";
    public string CardExpiry { get; set; } = "";
    [JsonPropertyName("cardCVV")] public string CardCvv { get; set; } = "";
    [JsonPropertyName("cardPIN")] public string CardPin { get; set; } = "";
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? PasswordChangedAt { get; set; }
    public DateTime? LastUsedAt { get; set; }
    public List<PasswordHistoryEntry> PasswordHistory { get; set; } = new();

    [JsonIgnore] public bool HasTotp => !string.IsNullOrWhiteSpace(TotpSecret);

    [JsonIgnore]
    public string Subtitle => Kind switch
    {
        VaultItemKind.Login or VaultItemKind.Otp => !string.IsNullOrEmpty(Username) ? Username : (Urls.FirstOrDefault() ?? ""),
        VaultItemKind.Note => Notes.Split('\n').FirstOrDefault() ?? "",
        _ => CardDigits.Length >= 4 ? "•••• " + CardDigits[^4..] : "Card"
    };

    [JsonIgnore] public string CardDigits => new(CardNumber.Where(char.IsDigit).ToArray());

    // Stable field keys for vault-linked snippets (same as the Mac app): "username", "password", "notes", "cardholder",
    // "cardNumber", "cardExpiry", "cardCVV", "cardPIN", "url:<index>", "custom:<field id>".
    public string? ValueOf(string key) => key switch
    {
        "username" => Username, "password" => Password, "notes" => Notes, "cardholder" => Cardholder,
        "cardNumber" => CardNumber, "cardExpiry" => CardExpiry, "cardCVV" => CardCvv, "cardPIN" => CardPin,
        _ when key.StartsWith("url:") => int.TryParse(key[4..], out var i) && i >= 0 && i < Urls.Count ? Urls[i] : null,
        _ => Custom(key)?.Value
    };

    public string LabelOf(string key) => key switch
    {
        "username" => Kind == VaultItemKind.Otp ? "Account" : "Username", "password" => "Password", "notes" => "Note",
        "cardholder" => "Cardholder", "cardNumber" => "Number", "cardExpiry" => "Expiry", "cardCVV" => "Security code", "cardPIN" => "PIN",
        _ when key.StartsWith("url:") => "Website",
        _ => Custom(key)?.Name ?? "Field"
    };

    /// Secrets become protected (encrypted) snippets if the link is turned into a plain copy.
    public bool IsSecretField(string key) => key switch
    {
        "password" or "cardNumber" or "cardCVV" or "cardPIN" => true,
        "notes" => Kind == VaultItemKind.Note,
        _ => Custom(key)?.Hidden ?? false
    };

    public static string CustomKey(CustomField f) => "custom:" + f.Id.ToString().ToUpperInvariant();

    private CustomField? Custom(string key) =>
        key.StartsWith("custom:") && Guid.TryParse(key[7..], out var id) ? CustomFields.FirstOrDefault(f => f.Id == id) : null;

    public VaultItem Clone()
    {
        var json = JsonSerializer.Serialize(this, Json.Options);
        return JsonSerializer.Deserialize<VaultItem>(json, Json.Options)!;
    }

    /// Also searches notes and custom fields; passwords, card numbers and hidden custom values are never searched.
    public bool Matches(string query) => SearchQuery.Matches(query, Tags,
        new string?[] { Title, Username, Notes, Cardholder }.Concat(Urls).Concat(CustomFields.SelectMany(f => new[] { f.Name, f.Hidden ? null : f.Value })).ToArray());
}

/// On-disk vault format (identical to the Mac app).
public sealed class VaultFile
{
    public string Format { get; set; } = "copia-vault";
    public int Version { get; set; } = 1;
    public KdfParams Kdf { get; set; } = new();
    public string WrappedKey { get; set; } = "";
    public string Payload { get; set; } = "";
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

public sealed class KdfParams
{
    public string Algorithm { get; set; } = "PBKDF2-SHA256";
    public int Iterations { get; set; } = 600_000;
    public string Salt { get; set; } = "";
}

public sealed class GeneratorOptions
{
    public string Mode { get; set; } = "random";       // random | passphrase | pin
    public int Length { get; set; } = 20;
    public bool Uppercase { get; set; } = true;
    public bool Lowercase { get; set; } = true;
    public bool Digits { get; set; } = true;
    public bool Symbols { get; set; } = true;
    public bool AvoidAmbiguous { get; set; } = true;
    public int Words { get; set; } = 5;
    public string Separator { get; set; } = "-";
    public bool CapitalizeWords { get; set; } = true;
    public bool IncludeNumber { get; set; } = true;
    public int PinLength { get; set; } = 6;
}

// ───────────────────────────── Backup ─────────────────────────────

/// Same as the Mac app's CopiaBackup — a Mac backup restores on Windows and vice versa.
public sealed class CopiaBackup
{
    public string Format { get; set; } = "copia-backup";
    public int Version { get; set; } = 1;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public string? AppVersion { get; set; }
    public AppSettings? Settings { get; set; }
    public List<ClipItem>? Clipboard { get; set; }
    public Dictionary<string, string>? Images { get; set; }
    public List<Snippet>? Snippets { get; set; }
    public VaultFile? Vault { get; set; }

    [JsonIgnore]
    public IEnumerable<string> Sections
    {
        get
        {
            if (Clipboard != null) yield return $"Clipboard ({Clipboard.Count})";
            if (Snippets != null) yield return $"Snippets ({Snippets.Count})";
            if (Vault != null) yield return "Vault (encrypted)";
            if (Settings != null) yield return "Settings";
        }
    }
}
