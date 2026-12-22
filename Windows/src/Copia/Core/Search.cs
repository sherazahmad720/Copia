namespace Copia.Core;

/// Search shared by the clipboard, snippets and vault: every word must match somewhere, in any order.
/// "#tag" words match tags only. Same rules as the Mac app.
public static class SearchQuery
{
    public static string[] Words(string? query) => (query ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);

    /// True when every word is found in one of the fields (or, for "#word", starts one of the tags).
    public static bool Matches(string? query, IReadOnlyCollection<string> tags, params string?[] fields) =>
        Words(query).All(w =>
        {
            if (w[0] == '#')
                return w.Length == 1 ? tags.Count > 0 : tags.Any(t => t.StartsWith(w[1..], StringComparison.OrdinalIgnoreCase));
            return fields.Any(f => f != null && f.Contains(w, StringComparison.OrdinalIgnoreCase))
                || tags.Any(t => t.Contains(w, StringComparison.OrdinalIgnoreCase));
        });

    /// The part of `text` worth showing in a row: starts near the first match when that match is far in.
    public static string Excerpt(string text, string? query, int visible = 60)
    {
        var at = Words(query).Where(w => w[0] != '#').Select(w => text.IndexOf(w, StringComparison.OrdinalIgnoreCase)).FirstOrDefault(i => i >= 0, -1);
        if (at <= visible) return text;
        var from = at - 20;
        var space = text.IndexOf(' ', from, at - from);   // start on a whole word
        return "…" + text[(space >= 0 ? space + 1 : from)..];
    }

    /// Splits `text` into pieces, marking the ones that match a searched word.
    public static List<(string Text, bool Hit)> Pieces(string text, string? query)
    {
        var hit = new bool[text.Length];
        foreach (var w in Words(query).Where(w => w[0] != '#'))
            for (var i = text.IndexOf(w, StringComparison.OrdinalIgnoreCase); i >= 0; i = text.IndexOf(w, i + w.Length, StringComparison.OrdinalIgnoreCase))
                Array.Fill(hit, true, i, w.Length);
        var result = new List<(string, bool)>();
        for (var i = 0; i < text.Length;)
        {
            var j = i;
            while (j < text.Length && hit[j] == hit[i]) j++;
            result.Add((text[i..j], hit[i]));
            i = j;
        }
        return result;
    }
}

public static class Words
{
    /// "1 line", "3 lines"
    public static string Counted(int n, string noun) => $"{n} {noun}{(n == 1 ? "" : "s")}";
}
