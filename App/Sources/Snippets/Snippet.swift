import Foundation
import Observation

/// Points a snippet at a vault field instead of storing a copy, so it always types the current value.
struct VaultLink: Codable, Hashable {
    var itemID: UUID
    var field: String       // see VaultItem.value(forField:)
}

struct Snippet: Codable, Identifiable, Hashable {
    var id = UUID()
    var keyword: String          // typed after the trigger, e.g. "mb"
    var title: String            // shown in suggestions, e.g. "Bank account"
    var content: String          // empty when protected
    var folder: String = ""
    var isProtected = false
    var sealedContent: String?   // base64 AES-GCM with the vault key, when protected
    var vaultLink: VaultLink?    // linked to a vault field: content is read live from the vault
    var useCount = 0
    var lastUsedAt: Date?
    var createdAt = Date()
    var updatedAt = Date()

    init(keyword: String, title: String, content: String, folder: String = "") {
        self.keyword = keyword
        self.title = title
        self.content = content
        self.folder = folder
    }

    init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        id = c.value(.id, UUID())
        keyword = c.value(.keyword, "")
        title = c.value(.title, "")
        content = c.value(.content, "")
        folder = c.value(.folder, "")
        isProtected = c.value(.isProtected, false)
        sealedContent = c.value(.sealedContent, nil)
        vaultLink = c.value(.vaultLink, nil)
        useCount = c.value(.useCount, 0)
        lastUsedAt = c.value(.lastUsedAt, nil)
        createdAt = c.value(.createdAt, Date())
        updatedAt = c.value(.updatedAt, Date())
    }

    var displayTitle: String { title.isEmpty ? keyword : title }

    /// Using it needs the vault (protected or linked).
    var needsVault: Bool { isProtected || vaultLink != nil }

    /// Final text to insert. Values linked from the vault are typed literally — a password containing
    /// "{date}" must not be expanded.
    func expand(_ content: String, clipboard: String?) -> (String, Int) {
        vaultLink != nil ? (content, 0) : Placeholders.expand(content, clipboard: clipboard)
    }

    var preview: String {
        if vaultLink != nil { return "Linked to vault · always current" }
        if isProtected { return "•••••• protected" }
        return content.replacingOccurrences(of: "\\s+", with: " ", options: .regularExpression)
    }

    /// Fuzzy score for suggestion ranking; nil = no match.
    func score(_ query: String) -> Int? {
        let q = query.lowercased().trimmingCharacters(in: .whitespaces)
        if q.isEmpty { return 1 + min(useCount, 50) }
        let k = keyword.lowercased(), t = title.lowercased()
        var s: Int?
        if k == q { s = 1000 }
        else if k.hasPrefix(q) { s = 800 - k.count }
        else if t.hasPrefix(q) { s = 700 - t.count }
        else if t.split(separator: " ").contains(where: { $0.hasPrefix(q) }) { s = 600 }
        else if k.contains(q) || t.contains(q) { s = 500 }
        else if !isProtected, content.lowercased().contains(q) { s = 300 }
        else if q.contains(" "), SearchQuery.matches(q, tags: [], fields: [k, t, folder, isProtected ? nil : content]) { s = 250 }
        else if Snippet.subsequence(q, in: k + " " + t) { s = 200 }
        guard let base = s else { return nil }
        return base + min(useCount, 50)
    }

    /// A short keyword for a vault field, e.g. "GitHub" + "Password" → "github-pw".
    /// Made unique with a number ("github-pw2") when it's already used.
    static func suggestedKeyword(title: String, field: String, isTaken: (String) -> Bool) -> String {
        let codes = ["password": "pw", "username": "user", "account": "user", "website": "url", "note": "note", "notes": "note",
                     "number": "card", "security code": "cvv", "pin": "pin", "expiry": "exp", "cardholder": "name"]
        func slug(_ s: String, _ max: Int) -> String {
            String(s.lowercased().filter { $0.isASCII && ($0.isLetter || $0.isNumber) }.prefix(max))
        }
        let f = codes[field.lowercased()] ?? slug(field, 8)
        var base = [slug(title, 12), f].filter { !$0.isEmpty }.joined(separator: "-")
        if base.isEmpty { base = "vault" }
        var k = base, n = 2
        while isTaken(k) { k = "\(base)\(n)"; n += 1 }
        return k
    }

    private static func subsequence(_ q: String, in s: String) -> Bool {
        var it = s.makeIterator()
        for ch in q {
            var found = false
            while let c = it.next() { if c == ch { found = true; break } }
            if !found { return false }
        }
        return true
    }
}

private struct SnippetFile: Codable {
    var version = 1
    var snippets: [Snippet]
}

@MainActor
@Observable
final class SnippetStore {
    private(set) var snippets: [Snippet] = []
    @ObservationIgnored private lazy var saver = DebouncedSaver { [weak self] in self?.save() }

    init() {
        if let file = try? JSONIO.read(SnippetFile.self, from: AppPaths.snippetsFile) {
            snippets = file.snippets
        } else {
            snippets = SnippetStore.starter
            save()
        }
    }

    static let starter: [Snippet] = [
        Snippet(keyword: "date", title: "Today's date", content: "{date}", folder: "Examples"),
        Snippet(keyword: "sig", title: "Email signature", content: "Best regards,\n{cursor}", folder: "Examples"),
        Snippet(keyword: "addr", title: "Home address", content: "House #, Street, City", folder: "Examples")
    ]

    func save() { try? JSONIO.write(SnippetFile(snippets: snippets), to: AppPaths.snippetsFile) }
    func flush() { saver.flush() }

    var folders: [String] {
        Array(Set(snippets.map(\.folder).filter { !$0.isEmpty })).sorted()
    }

    func search(_ query: String, limit: Int = 8) -> [Snippet] {
        snippets.compactMap { s in s.score(query).map { (s, $0) } }
            .sorted { $0.1 != $1.1 ? $0.1 > $1.1 : ($0.0.lastUsedAt ?? .distantPast) > ($1.0.lastUsedAt ?? .distantPast) }
            .prefix(limit).map(\.0)
    }

    func exact(_ keyword: String) -> Snippet? {
        let k = keyword.lowercased()
        return snippets.first { $0.keyword.lowercased() == k }
    }

    func hasLongerKeyword(startingWith k: String) -> Bool {
        let k = k.lowercased()
        return snippets.contains { $0.keyword.lowercased().hasPrefix(k) && $0.keyword.count > k.count }
    }

    func isKeywordTaken(_ keyword: String, except id: UUID?) -> Bool {
        let k = keyword.lowercased()
        return snippets.contains { $0.keyword.lowercased() == k && $0.id != id }
    }

    func upsert(_ snippet: Snippet) {
        var s = snippet
        s.updatedAt = Date()
        if let i = snippets.firstIndex(where: { $0.id == s.id }) { snippets[i] = s } else { snippets.insert(s, at: 0) }
        saver.schedule()
    }

    func delete(_ id: UUID) {
        snippets.removeAll { $0.id == id }
        saver.schedule()
    }

    func markUsed(_ id: UUID) {
        guard let i = snippets.firstIndex(where: { $0.id == id }) else { return }
        snippets[i].useCount += 1
        snippets[i].lastUsedAt = Date()
        saver.schedule()
    }

    func importSnippets(_ incoming: [Snippet], replace: Bool) {
        if replace {
            snippets = incoming
        } else {
            for s in incoming {
                if let i = snippets.firstIndex(where: { $0.id == s.id }) {
                    if s.updatedAt > snippets[i].updatedAt { snippets[i] = s }
                } else if !isKeywordTaken(s.keyword, except: nil) {
                    snippets.append(s)
                }
            }
        }
        saver.schedule()
    }
}

/// Dynamic tokens inside snippet content.
enum Placeholders {
    static let help: [(String, String)] = [
        ("{date}", "Today, e.g. 23 Nov 2026"),
        ("{time}", "Current time, e.g. 14:05"),
        ("{datetime}", "Date and time"),
        ("{date:yyyy-MM-dd}", "Any custom date format"),
        ("{clipboard}", "Current clipboard text"),
        ("{uuid}", "A random UUID"),
        ("{cursor}", "Where the caret lands after inserting")
    ]

    /// Returns expanded text and how many characters the caret must move left afterwards.
    static func expand(_ template: String, clipboard: String?) -> (String, Int) {
        var out = template
        let now = Date()
        out = out.replacingOccurrences(of: "{date}", with: now.formatted(date: .abbreviated, time: .omitted))
        out = out.replacingOccurrences(of: "{time}", with: now.formatted(date: .omitted, time: .shortened))
        out = out.replacingOccurrences(of: "{datetime}", with: now.formatted(date: .abbreviated, time: .shortened))
        out = out.replacingOccurrences(of: "{clipboard}", with: clipboard ?? "")
        while out.contains("{uuid}") {
            if let r = out.range(of: "{uuid}") { out.replaceSubrange(r, with: UUID().uuidString) }
        }
        if let regex = try? NSRegularExpression(pattern: "\\{date:([^}]+)\\}") {
            let ns = out as NSString
            let matches = regex.matches(in: out, range: NSRange(location: 0, length: ns.length)).reversed()
            var mutable = out
            for m in matches {
                let fmt = ns.substring(with: m.range(at: 1))
                let df = DateFormatter()
                df.dateFormat = fmt
                if let r = Range(m.range, in: mutable) { mutable.replaceSubrange(r, with: df.string(from: now)) }
            }
            out = mutable
        }
        var offset = 0
        if let r = out.range(of: "{cursor}") {
            offset = out[r.upperBound...].count
            out.removeSubrange(r)
            out = out.replacingOccurrences(of: "{cursor}", with: "")
        }
        return (out, offset)
    }
}
