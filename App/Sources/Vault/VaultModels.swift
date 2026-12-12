import Foundation

enum VaultItemKind: String, Codable, CaseIterable, Identifiable {
    case login, otp, note, card
    var id: String { rawValue }
    var label: String {
        switch self {
        case .login: return "Login"
        case .otp: return "2FA Code"
        case .note: return "Secure Note"
        case .card: return "Card"
        }
    }
    var plural: String {
        switch self {
        case .login: return "Logins"
        case .otp: return "2FA Codes"
        case .note: return "Secure Notes"
        case .card: return "Cards"
        }
    }
    var symbol: String {
        switch self {
        case .login: return "key.fill"
        case .otp: return "clock.badge.checkmark"
        case .note: return "note.text"
        case .card: return "creditcard.fill"
        }
    }
}

struct CustomField: Codable, Hashable, Identifiable {
    var id = UUID()
    var name: String
    var value: String
    var hidden: Bool
}

struct PasswordHistoryEntry: Codable, Hashable {
    var password: String
    var changedAt: Date
}

struct VaultItem: Codable, Identifiable, Hashable {
    var id = UUID()
    var kind: VaultItemKind
    var title: String
    var username = ""
    var password = ""
    var urls: [String] = []
    var totpSecret = ""
    var notes = ""
    var tags: [String] = []
    var favorite = false
    var customFields: [CustomField] = []
    // card
    var cardholder = ""
    var cardNumber = ""
    var cardExpiry = ""   // MM/YY
    var cardCVV = ""
    var cardPIN = ""
    // metadata
    var createdAt = Date()
    var updatedAt = Date()
    var passwordChangedAt: Date?
    var lastUsedAt: Date?
    var passwordHistory: [PasswordHistoryEntry] = []

    init(kind: VaultItemKind, title: String) {
        self.kind = kind
        self.title = title
    }

    init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        id = c.value(.id, UUID())
        kind = c.value(.kind, .login)
        title = c.value(.title, "")
        username = c.value(.username, "")
        password = c.value(.password, "")
        urls = c.value(.urls, [])
        totpSecret = c.value(.totpSecret, "")
        notes = c.value(.notes, "")
        tags = c.value(.tags, [])
        favorite = c.value(.favorite, false)
        customFields = c.value(.customFields, [])
        cardholder = c.value(.cardholder, "")
        cardNumber = c.value(.cardNumber, "")
        cardExpiry = c.value(.cardExpiry, "")
        cardCVV = c.value(.cardCVV, "")
        cardPIN = c.value(.cardPIN, "")
        createdAt = c.value(.createdAt, Date())
        updatedAt = c.value(.updatedAt, Date())
        passwordChangedAt = c.value(.passwordChangedAt, nil)
        lastUsedAt = c.value(.lastUsedAt, nil)
        passwordHistory = c.value(.passwordHistory, [])
    }

    var subtitle: String {
        switch kind {
        case .login, .otp: return username.isEmpty ? (primaryHost ?? "") : username
        case .note: return notes.split(separator: "\n").first.map(String.init) ?? ""
        case .card:
            let digits = cardNumber.filter(\.isNumber)
            return digits.count >= 4 ? "\(CardBrand.detect(digits).label) •••• \(digits.suffix(4))" : CardBrand.detect(digits).label
        }
    }

    var primaryHost: String? { urls.first.flatMap { DomainMatcher.host(of: $0) } }
    var hasTOTP: Bool { !totpSecret.trimmingCharacters(in: .whitespaces).isEmpty }

    func matches(_ q: String) -> Bool {
        guard !q.isEmpty else { return true }
        // "#work" → items tagged work (prefix match: "#wo" also finds them)
        if q.hasPrefix("#") {
            let t = String(q.dropFirst()).lowercased()
            return t.isEmpty ? !tags.isEmpty : tags.contains { $0.lowercased().hasPrefix(t) }
        }
        // Also searches notes and custom fields (so "203.0.113" finds the login whose notes say which server it's on).
        // Passwords, card numbers and hidden custom values are never searched — typing part of a secret reveals nothing.
        return title.localizedCaseInsensitiveContains(q) || username.localizedCaseInsensitiveContains(q)
            || urls.contains { $0.localizedCaseInsensitiveContains(q) } || tags.contains { $0.localizedCaseInsensitiveContains(q) }
            || notes.localizedCaseInsensitiveContains(q) || cardholder.localizedCaseInsensitiveContains(q)
            || customFields.contains { $0.name.localizedCaseInsensitiveContains(q) || (!$0.hidden && $0.value.localizedCaseInsensitiveContains(q)) }
    }
}

/// Stable keys for an item's fields, used by snippets linked to the vault:
/// "username", "password", "notes", "cardholder", "cardNumber", "cardExpiry", "cardCVV", "cardPIN",
/// "url:<index>" and "custom:<field id>". Same keys in the Windows app.
extension VaultItem {
    func value(forField key: String) -> String? {
        switch key {
        case "username": return username
        case "password": return password
        case "notes": return notes
        case "cardholder": return cardholder
        case "cardNumber": return cardNumber
        case "cardExpiry": return cardExpiry
        case "cardCVV": return cardCVV
        case "cardPIN": return cardPIN
        default:
            if key.hasPrefix("url:"), let i = Int(key.dropFirst(4)), urls.indices.contains(i) { return urls[i] }
            return customField(key)?.value
        }
    }

    func label(forField key: String) -> String {
        switch key {
        case "username": return kind == .otp ? "Account" : "Username"
        case "password": return "Password"
        case "notes": return "Note"
        case "cardholder": return "Cardholder"
        case "cardNumber": return "Number"
        case "cardExpiry": return "Expiry"
        case "cardCVV": return "Security code"
        case "cardPIN": return "PIN"
        default:
            if key.hasPrefix("url:") { return "Website" }
            return customField(key)?.name ?? "Field"
        }
    }

    /// Secrets become protected (encrypted) snippets if the link is turned into a plain copy.
    func isSecret(field key: String) -> Bool {
        switch key {
        case "password", "cardNumber", "cardCVV", "cardPIN": return true
        case "notes": return kind == .note
        default: return customField(key)?.hidden ?? false
        }
    }

    static func customKey(_ f: CustomField) -> String { "custom:" + f.id.uuidString }

    private func customField(_ key: String) -> CustomField? {
        guard key.hasPrefix("custom:"), let id = UUID(uuidString: String(key.dropFirst(7))) else { return nil }
        return customFields.first { $0.id == id }
    }
}

enum CardBrand {
    case visa, mastercard, amex, discover, unionpay, jcb, other
    static func detect(_ digits: String) -> CardBrand {
        if digits.hasPrefix("4") { return .visa }
        if let two = Int(digits.prefix(2)) {
            if (51...55).contains(two) { return .mastercard }
            if two == 34 || two == 37 { return .amex }
            if two == 62 { return .unionpay }
            if two == 35 { return .jcb }
        }
        if let four = Int(digits.prefix(4)), (2221...2720).contains(four) { return .mastercard }
        if digits.hasPrefix("6011") || digits.hasPrefix("65") { return .discover }
        return .other
    }
    var label: String {
        switch self {
        case .visa: return "Visa"
        case .mastercard: return "Mastercard"
        case .amex: return "Amex"
        case .discover: return "Discover"
        case .unionpay: return "UnionPay"
        case .jcb: return "JCB"
        case .other: return "Card"
        }
    }
}

/// On-disk format. Everything except KDF parameters is ciphertext.
struct VaultFile: Codable {
    var format = "copia-vault"
    var version = 1
    var kdf: KDFParams
    var wrappedKey: String      // base64(AES-GCM(VK, KEK))
    var payload: String         // base64(AES-GCM(JSON [VaultItem], VK))
    var updatedAt: Date

    struct KDFParams: Codable {
        var algorithm = "PBKDF2-SHA256"
        var iterations: Int
        var salt: String
    }
}

/// Host / registrable-domain helpers for matching logins to websites.
enum DomainMatcher {
    private static let multiPartSuffixes: Set<String> = [
        "co.uk", "org.uk", "ac.uk", "gov.uk", "com.au", "net.au", "org.au", "co.nz", "co.in", "co.jp", "co.kr",
        "com.pk", "org.pk", "net.pk", "edu.pk", "gov.pk", "com.br", "com.mx", "com.tr", "com.sa", "com.eg",
        "co.za", "com.sg", "com.my", "com.cn", "com.hk", "com.tw", "ac.in", "gov.in", "com.ar", "com.co"
    ]

    static func host(of string: String) -> String? {
        var s = string.trimmingCharacters(in: .whitespacesAndNewlines)
        if s.isEmpty { return nil }
        if !s.contains("://") { s = "https://" + s }
        guard let host = URL(string: s)?.host?.lowercased() else { return nil }
        return host.hasPrefix("www.") ? String(host.dropFirst(4)) : host
    }

    static func registrableDomain(_ host: String) -> String {
        let parts = host.split(separator: ".").map(String.init)
        guard parts.count > 2 else { return host }
        let lastTwo = parts.suffix(2).joined(separator: ".")
        if multiPartSuffixes.contains(lastTwo) { return parts.suffix(3).joined(separator: ".") }
        return lastTwo
    }

    /// How well a saved website matches the page you're on:
    ///  3 = same host (app.example.com ↔ app.example.com)
    ///  2 = saved for the whole domain (google.com covers accounts.google.com)
    ///  1 = a different subdomain of the same domain (staging.example.com vs app.example.com) —
    ///      a separate app, offered only under "More from example.com"
    ///  0 = unrelated
    static func matchScore(itemURL: String, pageURL: String) -> Int {
        guard let a = host(of: itemURL), let b = host(of: pageURL) else { return 0 }
        if a == b { return 3 }
        let site = registrableDomain(a)
        guard site == registrableDomain(b) else { return 0 }
        return a == site ? 2 : 1
    }

    /// Score ≥ 2: belongs to this exact site.
    static func isSameSite(_ score: Int) -> Bool { score >= 2 }
}
