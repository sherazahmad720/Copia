import Foundation
import CryptoKit

enum ClipKind: String, Codable, CaseIterable, Identifiable {
    case text, link, color, image, file
    var id: String { rawValue }
    var label: String {
        switch self {
        case .text: return "Text"
        case .link: return "Links"
        case .color: return "Colors"
        case .image: return "Images"
        case .file: return "Files"
        }
    }
    var symbol: String {
        switch self {
        case .text: return "text.alignleft"
        case .link: return "link"
        case .color: return "paintpalette"
        case .image: return "photo"
        case .file: return "doc"
        }
    }
}

struct ClipItem: Codable, Identifiable, Hashable {
    var id = UUID()
    var kind: ClipKind
    var text: String?            // plain text (files: newline separated paths)
    var rtf: Data?               // formatting, when captured
    var html: String?
    var imageFile: String?       // file name inside Images/
    var imageWidth: Int?
    var imageHeight: Int?
    var imageBytes: Int?
    var sourceBundleID: String?
    var sourceAppName: String?
    var createdAt = Date()
    var copiedAt = Date()        // last time it was copied/used → ordering
    var useCount = 0
    var isPinned = false
    var pinnedAt: Date?
    var tags: [String] = []
    var title: String?           // optional custom name
    var hash: String
    var isSensitive = false
    var expiresAt: Date?

    init(kind: ClipKind, text: String? = nil, hash: String) {
        self.kind = kind
        self.text = text
        self.hash = hash
    }

    init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        id = c.value(.id, UUID())
        kind = c.value(.kind, .text)
        text = c.value(.text, nil)
        rtf = c.value(.rtf, nil)
        html = c.value(.html, nil)
        imageFile = c.value(.imageFile, nil)
        imageWidth = c.value(.imageWidth, nil)
        imageHeight = c.value(.imageHeight, nil)
        imageBytes = c.value(.imageBytes, nil)
        sourceBundleID = c.value(.sourceBundleID, nil)
        sourceAppName = c.value(.sourceAppName, nil)
        createdAt = c.value(.createdAt, Date())
        copiedAt = c.value(.copiedAt, createdAt)
        useCount = c.value(.useCount, 0)
        isPinned = c.value(.isPinned, false)
        pinnedAt = c.value(.pinnedAt, nil)
        tags = c.value(.tags, [])
        title = c.value(.title, nil)
        hash = c.value(.hash, UUID().uuidString)
        isSensitive = c.value(.isSensitive, false)
        expiresAt = c.value(.expiresAt, nil)
    }

    /// Single-line label for lists.
    var displayTitle: String {
        if let title, !title.isEmpty { return title }
        switch kind {
        case .image:
            if let w = imageWidth, let h = imageHeight { return "Image \(w)×\(h)" }
            return "Image"
        case .file:
            let paths = (text ?? "").split(separator: "\n")
            let first = paths.first.map { URL(fileURLWithPath: String($0)).lastPathComponent } ?? "File"
            return paths.count > 1 ? "\(first) +\(paths.count - 1) more" : first
        default:
            let t = (text ?? "").trimmingCharacters(in: .whitespacesAndNewlines)
            let collapsed = t.replacingOccurrences(of: "\\s+", with: " ", options: .regularExpression)
            return collapsed.isEmpty ? "(whitespace)" : String(collapsed.prefix(300))
        }
    }

    var fileURLs: [URL] {
        guard kind == .file else { return [] }
        return (text ?? "").split(separator: "\n").map { URL(fileURLWithPath: String($0)) }
    }

    var characterCount: Int { text?.count ?? 0 }

    func matches(_ query: String) -> Bool {
        SearchQuery.matches(query, tags: tags, fields: [title, text, sourceAppName])
    }

    /// The row label while searching: shows the matching part of a long text.
    func label(matching query: String) -> String {
        guard !query.isEmpty, kind == .text || kind == .link, title?.isEmpty ?? true, let text else { return displayTitle }
        let flat = String(text.prefix(20_000)).trimmingCharacters(in: .whitespacesAndNewlines)
            .replacingOccurrences(of: "\\s+", with: " ", options: .regularExpression)
        return flat.isEmpty ? displayTitle : String(SearchQuery.excerpt(flat, query: query).prefix(300))
    }

    /// Drawn in the mono font when the text reads like code.
    var looksLikeCode: Bool {
        guard kind == .text, let t = text?.prefix(4000) else { return false }
        let markers = ["{", "}", ";", "=>", "func ", "def ", "const ", "</", "SELECT ", " --", "$("]
        return markers.lazy.filter { t.contains($0) }.prefix(2).count >= 2
    }

    var linkURL: URL? {
        guard kind == .link, let t = text else { return nil }
        return URL(string: t.trimmingCharacters(in: .whitespacesAndNewlines))
    }

    /// "62 characters · 3 lines", "1200×800 · 240 KB", "2 files"
    var stats: String {
        switch kind {
        case .image: return "\(imageWidth ?? 0)×\(imageHeight ?? 0) · \(Int64(imageBytes ?? 0).byteString)"
        case .file: return counted(fileURLs.count, "file")
        case .color, .link: return ""
        case .text:
            let t = text ?? ""
            let lines = t.split(separator: "\n", omittingEmptySubsequences: false).count
            return counted(t.count, "character") + (lines > 1 ? " · " + counted(lines, "line") : "")
        }
    }

    static func hash(of data: Data) -> String {
        SHA256.hash(data: data).prefix(16).map { String(format: "%02x", $0) }.joined()
    }

    static func hash(of string: String) -> String { hash(of: Data(string.utf8)) }
}

enum ClipFilter: Hashable, Identifiable {
    case all, pinned, kind(ClipKind), tag(String)
    var id: String {
        switch self {
        case .all: return "all"
        case .pinned: return "pinned"
        case .kind(let k): return "kind-\(k.rawValue)"
        case .tag(let t): return "tag-\(t)"
        }
    }
    var label: String {
        switch self {
        case .all: return "All"
        case .pinned: return "Pinned"
        case .kind(let k): return k.label
        case .tag(let t): return "#\(t)"
        }
    }
    func accepts(_ item: ClipItem) -> Bool {
        switch self {
        case .all: return true
        case .pinned: return item.isPinned
        case .kind(let k): return item.kind == k
        case .tag(let t): return item.tags.contains(t)
        }
    }
}
