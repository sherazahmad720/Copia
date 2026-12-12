using System.Globalization;
using System.Text;
using Copia.Core;

namespace Copia.Vault;

/// Imports password CSVs exported by Chrome, Safari/Passwords, Firefox, Bitwarden, 1Password, LastPass, Edge.
public static class CsvImporter
{
    public static List<string[]> Parse(string text)
    {
        var rows = new List<string[]>();
        var row = new List<string>();
        var field = new StringBuilder();
        bool inQuotes = false;
        var chars = (text ?? "").Replace("\r\n", "\n");
        int i = chars.Length > 0 && chars[0] == '﻿' ? 1 : 0;
        for (; i < chars.Length; i++)
        {
            var c = chars[i];
            if (inQuotes)
            {
                if (c == '"')
                {
                    if (i + 1 < chars.Length && chars[i + 1] == '"') { field.Append('"'); i++; }
                    else inQuotes = false;
                }
                else field.Append(c);
            }
            else
            {
                switch (c)
                {
                    case '"': inQuotes = true; break;
                    case ',': row.Add(field.ToString()); field.Clear(); break;
                    case '\n':
                    case '\r':
                        row.Add(field.ToString()); field.Clear();
                        rows.Add(row.ToArray()); row.Clear();
                        break;
                    default: field.Append(c); break;
                }
            }
        }
        if (field.Length > 0 || row.Count > 0) { row.Add(field.ToString()); rows.Add(row.ToArray()); }
        return rows.Where(r => !(r.Length == 1 && r[0].Length == 0)).ToList();
    }

    public static List<VaultItem> ImportLogins(string text)
    {
        var rows = Parse(text);
        if (rows.Count == 0) return new List<VaultItem>();
        var header = rows[0].Select(h => TrimSpaces(h).ToLowerInvariant()).ToList();
        int? Col(params string[] names)
        {
            foreach (var n in names)
            {
                var idx = header.IndexOf(n);
                if (idx >= 0) return idx;
            }
            return null;
        }
        var title = Col("name", "title", "account");
        var url = Col("url", "login_uri", "website", "web site", "login url");
        var user = Col("username", "login_username", "user name", "login", "email");
        var pass = Col("password", "login_password");
        var note = Col("note", "notes", "extra", "comments");
        var totp = Col("totp", "login_totp", "otpauth", "one-time password", "otp");
        if (pass == null && note == null) return new List<VaultItem>();

        var result = new List<VaultItem>();
        foreach (var r in rows.Skip(1))
        {
            string V(int? i) => i is int k && k < r.Length ? TrimSpaces(r[k]) : "";
            var password = V(pass);
            var username = V(user);
            var site = V(url);
            if (password.Length == 0 && username.Length == 0 && V(note).Length == 0) continue;
            var name = V(title);
            if (name.Length == 0) name = DomainMatcher.Host(site) ?? "Imported login";
            var item = new VaultItem
            {
                Kind = password.Length == 0 && username.Length == 0 ? VaultItemKind.Note : VaultItemKind.Login,
                Title = name,
                Username = username,
                Password = password,
                Notes = V(note),
                TotpSecret = V(totp),
                Tags = new List<string> { "imported" },
            };
            if (site.Length > 0) item.Urls = new List<string> { site };
            result.Add(item);
        }
        return result;
    }

    /// Swift's `.whitespaces`: spaces and tabs (not newlines).
    internal static string TrimSpaces(string s)
    {
        int start = 0, end = s.Length;
        while (start < end && IsSpace(s[start])) start++;
        while (end > start && IsSpace(s[end - 1])) end--;
        return s[start..end];
    }

    private static bool IsSpace(char c) => c == '\t' || CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.SpaceSeparator;
}
