import SwiftUI

/// Search shared by the clipboard, snippets and vault: every word must match somewhere, in any order.
/// "#tag" words match tags only.
enum SearchQuery {
    static func words(_ query: String) -> [String] {
        query.split(whereSeparator: \.isWhitespace).map(String.init)
    }

    /// True when every word is found in one of the fields (or, for "#word", starts one of the tags).
    static func matches(_ query: String, tags: [String], fields: [String?]) -> Bool {
        words(query).allSatisfy { w in
            if w.hasPrefix("#") {
                let t = w.dropFirst()
                return t.isEmpty ? !tags.isEmpty : tags.contains { $0.range(of: t, options: [.caseInsensitive, .anchored]) != nil }
            }
            return fields.contains { $0?.localizedCaseInsensitiveContains(w) ?? false }
                || tags.contains { $0.localizedCaseInsensitiveContains(w) }
        }
    }

    /// The part of `text` worth showing in a row: starts near the first match when that match is far in.
    static func excerpt(_ text: String, query: String, visible: Int = 60) -> String {
        guard let r = words(query).lazy.filter({ !$0.hasPrefix("#") })
            .compactMap({ text.range(of: $0, options: .caseInsensitive) }).first,
              text.distance(from: text.startIndex, to: r.lowerBound) > visible else { return text }
        let from = text.index(r.lowerBound, offsetBy: -20)
        // Start on a whole word.
        let start = text[from..<r.lowerBound].firstIndex(where: \.isWhitespace).map { text.index(after: $0) } ?? from
        return "…" + text[start...]
    }

    static func highlighted(_ text: String, query: String, color: Color, ink: Color?) -> AttributedString {
        var out = AttributedString(text)
        for w in words(query) where !w.hasPrefix("#") {
            var from = text.startIndex
            while from < text.endIndex, let r = text.range(of: w, options: .caseInsensitive, range: from..<text.endIndex) {
                if let a = Range(r, in: out) {
                    out[a].backgroundColor = color
                    if let ink { out[a].foregroundColor = ink }
                }
                from = r.upperBound
            }
        }
        return out
    }
}

private struct SearchTextKey: EnvironmentKey { static let defaultValue = "" }
extension EnvironmentValues {
    /// What the user is searching for in the surrounding list; rows highlight it.
    var searchText: String {
        get { self[SearchTextKey.self] }
        set { self[SearchTextKey.self] = newValue }
    }
}

/// Text that marks the words being searched for.
struct MatchText: View {
    let text: String
    @Environment(\.theme) private var theme
    @Environment(\.searchText) private var query

    init(_ text: String) { self.text = text }

    var body: some View {
        if query.isEmpty { Text(text) }
        else { Text(SearchQuery.highlighted(text, query: query, color: theme.matchFill, ink: theme.text)) }
    }
}

/// "1 line", "3 lines"
func counted(_ n: Int, _ noun: String) -> String { "\(n) \(noun)\(n == 1 ? "" : "s")" }
