using System.Globalization;

namespace Copia.Vault;

/// Host / registrable-domain helpers for matching logins to websites (port of VaultModels.swift).
public static class DomainMatcher
{
    private static readonly HashSet<string> MultiPartSuffixes = new(StringComparer.Ordinal)
    {
        "co.uk", "org.uk", "ac.uk", "gov.uk", "com.au", "net.au", "org.au", "co.nz", "co.in", "co.jp", "co.kr",
        "com.pk", "org.pk", "net.pk", "edu.pk", "gov.pk", "com.br", "com.mx", "com.tr", "com.sa", "com.eg",
        "co.za", "com.sg", "com.my", "com.cn", "com.hk", "com.tw", "ac.in", "gov.in", "com.ar", "com.co"
    };

    /// Lower-cased host without a leading "www.", or null. Bare domains ("github.com/login") are accepted.
    public static string? Host(string value)
    {
        var s = (value ?? "").Trim();
        if (s.Length == 0) return null;
        if (!s.Contains("://", StringComparison.Ordinal)) s = "https://" + s;
        if (!Uri.TryCreate(s, UriKind.Absolute, out var uri)) return null;
        string host;
        try { host = uri.Host; } catch (InvalidOperationException) { return null; }
        if (host.Length >= 2 && host[0] == '[' && host[^1] == ']') host = host[1..^1];   // IPv6 literal, like Foundation
        if (host.Length == 0) return null;
        host = host.ToLowerInvariant();
        return host.StartsWith("www.", StringComparison.Ordinal) ? host[4..] : host;
    }

    public static string RegistrableDomain(string host)
    {
        var parts = host.Split('.', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length <= 2) return host;
        var lastTwo = parts[^2] + "." + parts[^1];
        if (MultiPartSuffixes.Contains(lastTwo)) return parts[^3] + "." + lastTwo;
        return lastTwo;
    }

    /// 2 = same host, 1 = same site (registrable domain), 0 = no match.
    /// 3 = same host · 2 = saved for the whole domain (google.com covers accounts.google.com)
    /// 1 = a different subdomain of the same domain (a separate app; shown only under "More from …") · 0 = unrelated
    public static int MatchScore(string itemUrl, string pageUrl)
    {
        var a = Host(itemUrl);
        var b = Host(pageUrl);
        if (a == null || b == null) return 0;
        if (a == b) return 3;
        var site = RegistrableDomain(a);
        if (site != RegistrableDomain(b)) return 0;
        return a == site ? 2 : 1;
    }

    /// Score ≥ 2: belongs to this exact site.
    public static bool IsSameSite(int score) => score >= 2;
}

/// Card network from the leading digits; returns the display label ("Visa", "Mastercard", … or "Card").
public static class CardBrand
{
    public static string Detect(string digits)
    {
        digits ??= "";
        if (digits.StartsWith('4')) return "Visa";
        if (TryPrefix(digits, 2, out var two))
        {
            if (two is >= 51 and <= 55) return "Mastercard";
            if (two == 34 || two == 37) return "Amex";
            if (two == 62) return "UnionPay";
            if (two == 35) return "JCB";
        }
        if (TryPrefix(digits, 4, out var four) && four is >= 2221 and <= 2720) return "Mastercard";
        if (digits.StartsWith("6011", StringComparison.Ordinal) || digits.StartsWith("65", StringComparison.Ordinal)) return "Discover";
        return "Card";
    }

    // Swift: Int(digits.prefix(n)) — parses whatever prefix exists (may be shorter than n).
    private static bool TryPrefix(string digits, int n, out int value)
    {
        var p = digits.Length > n ? digits[..n] : digits;
        return int.TryParse(p, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out value);
    }
}
