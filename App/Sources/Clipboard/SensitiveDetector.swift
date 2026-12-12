import Foundation

/// Spots things that should not linger in a clipboard history: card numbers, API keys,
/// private keys, tokens. Conservative on purpose — false positives only shorten an item's life.
enum SensitiveDetector {
    private static let patterns: [NSRegularExpression] = [
        "-----BEGIN [A-Z ]*PRIVATE KEY-----",
        "\\bAKIA[0-9A-Z]{16}\\b",                          // AWS access key
        "\\bgh[pousr]_[A-Za-z0-9]{36,}\\b",                 // GitHub tokens
        "\\bgithub_pat_[A-Za-z0-9_]{40,}\\b",
        "\\b(sk|rk)_(live|test)_[A-Za-z0-9]{20,}\\b",       // Stripe
        "\\bsk-[A-Za-z0-9_-]{32,}\\b",                      // OpenAI-style / Anthropic-style keys
        "\\bxox[baprs]-[A-Za-z0-9-]{10,}\\b",               // Slack
        "\\bAIza[0-9A-Za-z_-]{35}\\b",                      // Google API key
        "\\beyJ[A-Za-z0-9_-]{10,}\\.[A-Za-z0-9_-]{10,}\\.[A-Za-z0-9_-]{10,}\\b" // JWT
    ].compactMap { try? NSRegularExpression(pattern: $0) }

    static func isSensitive(_ text: String) -> Bool {
        let t = text.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !t.isEmpty, t.count < 20_000 else { return false }
        let range = NSRange(t.startIndex..., in: t)
        if patterns.contains(where: { $0.firstMatch(in: t, range: range) != nil }) { return true }
        if looksLikeCard(t) { return true }
        return false
    }

    /// 13–19 digits (spaces/dashes allowed) passing the Luhn check, and nothing else.
    private static func looksLikeCard(_ t: String) -> Bool {
        guard t.count <= 23 else { return false }
        let allowed = CharacterSet(charactersIn: "0123456789 -")
        guard t.unicodeScalars.allSatisfy({ allowed.contains($0) }) else { return false }
        let digits = t.compactMap { $0.wholeNumberValue }
        guard (13...19).contains(digits.count) else { return false }
        var sum = 0
        for (i, d) in digits.reversed().enumerated() {
            if i % 2 == 1 {
                let x = d * 2
                sum += x > 9 ? x - 9 : x
            } else {
                sum += d
            }
        }
        return sum % 10 == 0
    }
}
