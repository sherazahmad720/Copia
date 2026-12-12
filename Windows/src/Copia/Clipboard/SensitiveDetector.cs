using System.Text.RegularExpressions;

namespace Copia.Clipboard;

/// Spots things that should not linger in a clipboard history: card numbers, API keys,
/// private keys, tokens. Conservative on purpose — false positives only shorten an item's life.
public static class SensitiveDetector
{
    private static readonly Regex[] Patterns = new[]
    {
        @"-----BEGIN [A-Z ]*PRIVATE KEY-----",
        @"\bAKIA[0-9A-Z]{16}\b",                          // AWS access key
        @"\bgh[pousr]_[A-Za-z0-9]{36,}\b",                 // GitHub tokens
        @"\bgithub_pat_[A-Za-z0-9_]{40,}\b",
        @"\b(sk|rk)_(live|test)_[A-Za-z0-9]{20,}\b",       // Stripe
        @"\bsk-[A-Za-z0-9_-]{32,}\b",                      // OpenAI-style / Anthropic-style keys
        @"\bxox[baprs]-[A-Za-z0-9-]{10,}\b",               // Slack
        @"\bAIza[0-9A-Za-z_-]{35}\b",                      // Google API key
        @"\beyJ[A-Za-z0-9_-]{10,}\.[A-Za-z0-9_-]{10,}\.[A-Za-z0-9_-]{10,}\b", // JWT
    }.Select(p => new Regex(p, RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(250))).ToArray();

    public static bool IsSensitive(string text)
    {
        var t = (text ?? "").Trim();
        if (t.Length == 0 || t.Length >= 20_000) return false;
        foreach (var p in Patterns)
        {
            try { if (p.IsMatch(t)) return true; }
            catch (RegexMatchTimeoutException) { }
        }
        return LooksLikeCard(t);
    }

    /// 13–19 digits (spaces/dashes allowed) passing the Luhn check, and nothing else.
    private static bool LooksLikeCard(string t)
    {
        if (t.Length > 23) return false;
        if (t.Any(c => !(c is >= '0' and <= '9' or ' ' or '-'))) return false;
        var digits = t.Where(c => c is >= '0' and <= '9').Select(c => c - '0').ToList();
        if (digits.Count < 13 || digits.Count > 19) return false;
        int sum = 0;
        for (int i = 0; i < digits.Count; i++)
        {
            int d = digits[digits.Count - 1 - i];
            if (i % 2 == 1)
            {
                int x = d * 2;
                sum += x > 9 ? x - 9 : x;
            }
            else sum += d;
        }
        return sum % 10 == 0;
    }
}
