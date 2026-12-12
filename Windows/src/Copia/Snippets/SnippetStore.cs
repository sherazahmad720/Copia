using System.Globalization;
using System.Text.RegularExpressions;
using Copia.Core;

namespace Copia.Snippets;

/// Snippets (same snippets.json as the Mac app).
public sealed class SnippetStore
{
    private sealed class FileShape { public int Version { get; set; } = 1; public List<Snippet> Snippets { get; set; } = new(); }

    private readonly List<Snippet> _snippets = new();
    private readonly DebouncedSaver _saver;
    public event Action? Changed;

    public SnippetStore()
    {
        FileShape? f = null;
        try { f = Json.Read<FileShape>(AppPaths.SnippetsFile); } catch { }
        if (f != null) _snippets.AddRange(f.Snippets);
        else
        {
            _snippets.AddRange(new[]
            {
                new Snippet { Keyword = "date", Title = "Today's date", Content = "{date}", Folder = "Examples" },
                new Snippet { Keyword = "sig", Title = "Email signature", Content = "Best regards,\n{cursor}", Folder = "Examples" },
                new Snippet { Keyword = "addr", Title = "Home address", Content = "House #, Street, City", Folder = "Examples" },
            });
            Save();
        }
        _saver = new DebouncedSaver(Save);
    }

    public IReadOnlyList<Snippet> Snippets => _snippets;
    public void Save() => Json.Write(AppPaths.SnippetsFile, new FileShape { Snippets = _snippets });
    public void Flush() => _saver.Flush();
    private void OnChanged() { _saver.Schedule(); Changed?.Invoke(); }

    public List<string> Folders => _snippets.Select(s => s.Folder).Where(f => f.Length > 0).Distinct().OrderBy(f => f).ToList();

    public List<Snippet> Search(string query, int limit = 8) =>
        _snippets.Select(s => (s, score: s.Score(query)))
            .Where(x => x.score != null)
            .OrderByDescending(x => x.score).ThenByDescending(x => x.s.LastUsedAt ?? DateTime.MinValue)
            .Take(limit).Select(x => x.s).ToList();

    public Snippet? Exact(string keyword) => _snippets.FirstOrDefault(s => s.Keyword.Equals(keyword, StringComparison.OrdinalIgnoreCase));

    public bool HasLongerKeyword(string prefix) =>
        _snippets.Any(s => s.Keyword.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && s.Keyword.Length > prefix.Length);

    public bool IsKeywordTaken(string keyword, Guid? except) =>
        _snippets.Any(s => s.Keyword.Equals(keyword, StringComparison.OrdinalIgnoreCase) && s.Id != except);

    public void Upsert(Snippet snippet)
    {
        snippet.UpdatedAt = DateTime.UtcNow;
        var i = _snippets.FindIndex(s => s.Id == snippet.Id);
        if (i >= 0) _snippets[i] = snippet; else _snippets.Insert(0, snippet);
        OnChanged();
    }

    public void Delete(Guid id) { _snippets.RemoveAll(s => s.Id == id); OnChanged(); }

    public void MarkUsed(Guid id)
    {
        var s = _snippets.FirstOrDefault(x => x.Id == id);
        if (s == null) return;
        s.UseCount++;
        s.LastUsedAt = DateTime.UtcNow;
        OnChanged();
    }

    public void Import(IEnumerable<Snippet> incoming, bool replace)
    {
        if (replace) { _snippets.Clear(); _snippets.AddRange(incoming); }
        else
        {
            foreach (var s in incoming)
            {
                var i = _snippets.FindIndex(x => x.Id == s.Id);
                if (i >= 0) { if (s.UpdatedAt > _snippets[i].UpdatedAt) _snippets[i] = s; }
                else if (!IsKeywordTaken(s.Keyword, null)) _snippets.Add(s);
            }
        }
        OnChanged();
    }
}

/// Dynamic tokens inside snippet content (same set as the Mac app).
public static class Placeholders
{
    public static readonly (string Token, string Help)[] Help =
    {
        ("{date}", "Today, e.g. 24 Nov 2026"),
        ("{time}", "Current time, e.g. 14:05"),
        ("{datetime}", "Date and time"),
        ("{date:yyyy-MM-dd}", "Any custom date format"),
        ("{clipboard}", "Current clipboard text"),
        ("{uuid}", "A random UUID"),
        ("{cursor}", "Where the caret lands after inserting"),
    };

    /// Returns the expanded text and how many characters the caret must move left afterwards.
    /// Values linked from the vault are typed literally — a password containing "{date}" must not be expanded.
    public static (string Text, int CursorOffset) ExpandFor(Snippet s, string content, string? clipboard) =>
        s.VaultLink != null ? (content, 0) : Expand(content, clipboard);

    public static (string Text, int CursorOffset) Expand(string template, string? clipboard)
    {
        var now = DateTime.Now;
        var c = CultureInfo.CurrentCulture;
        var s = template
            .Replace("{date}", now.ToString("d MMM yyyy", c))
            .Replace("{time}", now.ToString("t", c))
            .Replace("{datetime}", now.ToString("d MMM yyyy, t", c))
            .Replace("{clipboard}", clipboard ?? "");
        while (s.Contains("{uuid}"))
        {
            var i = s.IndexOf("{uuid}", StringComparison.Ordinal);
            s = s[..i] + Guid.NewGuid().ToString("D").ToUpperInvariant() + s[(i + 6)..];
        }
        s = Regex.Replace(s, @"\{date:([^}]+)\}", m =>
        {
            // Accept Swift/ICU style formats (yyyy-MM-dd, HH:mm) — they map directly to .NET.
            try { return now.ToString(m.Groups[1].Value, c); } catch { return m.Value; }
        });
        var offset = 0;
        var idx = s.IndexOf("{cursor}", StringComparison.Ordinal);
        if (idx >= 0)
        {
            s = s.Remove(idx, 8);
            offset = new StringInfo(s[idx..]).LengthInTextElements;
            s = s.Replace("{cursor}", "");
        }
        return (s, offset);
    }
}
