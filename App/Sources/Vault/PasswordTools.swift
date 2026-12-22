import Foundation
import CryptoKit
import Security

// MARK: - Generator

struct GeneratorOptions: Codable, Equatable {
    enum Mode: String, Codable, CaseIterable, Identifiable {
        case random, passphrase, pin
        var id: String { rawValue }
        var label: String {
            switch self {
            case .random: return "Random"
            case .passphrase: return "Passphrase"
            case .pin: return "PIN"
            }
        }
    }
    var mode: Mode = .random
    var length = 20
    var uppercase = true
    var lowercase = true
    var digits = true
    var symbols = true
    var avoidAmbiguous = true
    var words = 5
    var separator = "-"
    var capitalizeWords = true
    var includeNumber = true
    var pinLength = 6

    init() {}
    init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        let d = GeneratorOptions()
        mode = c.value(.mode, d.mode); length = c.value(.length, d.length)
        uppercase = c.value(.uppercase, d.uppercase); lowercase = c.value(.lowercase, d.lowercase)
        digits = c.value(.digits, d.digits); symbols = c.value(.symbols, d.symbols)
        avoidAmbiguous = c.value(.avoidAmbiguous, d.avoidAmbiguous); words = c.value(.words, d.words)
        separator = c.value(.separator, d.separator); capitalizeWords = c.value(.capitalizeWords, d.capitalizeWords)
        includeNumber = c.value(.includeNumber, d.includeNumber); pinLength = c.value(.pinLength, d.pinLength)
    }
}

enum PasswordGenerator {
    private static func uniform(_ upper: Int) -> Int {
        // rejection sampling → no modulo bias
        precondition(upper > 0)
        let limit = UInt32.max - UInt32.max % UInt32(upper)
        while true {
            var r: UInt32 = 0
            _ = withUnsafeMutableBytes(of: &r) { SecRandomCopyBytes(kSecRandomDefault, 4, $0.baseAddress!) }
            if r < limit { return Int(r % UInt32(upper)) }
        }
    }

    static func generate(_ o: GeneratorOptions) -> String {
        switch o.mode {
        case .pin:
            return String((0..<max(4, o.pinLength)).map { _ in Character(String(uniform(10))) })
        case .passphrase:
            let list = WordList.words
            var words = (0..<max(3, o.words)).map { _ in list[uniform(list.count)] }
            if o.capitalizeWords { words = words.map { $0.prefix(1).uppercased() + $0.dropFirst() } }
            if o.includeNumber { let i = uniform(words.count); words[i] += String(uniform(10)) }
            return words.joined(separator: o.separator)
        case .random:
            var sets: [String] = []
            let amb = Set("Il1O0o|`'\"")
            func clean(_ s: String) -> String { o.avoidAmbiguous ? String(s.filter { !amb.contains($0) }) : s }
            if o.lowercase { sets.append(clean("abcdefghijklmnopqrstuvwxyz")) }
            if o.uppercase { sets.append(clean("ABCDEFGHIJKLMNOPQRSTUVWXYZ")) }
            if o.digits { sets.append(clean("0123456789")) }
            if o.symbols { sets.append(clean("!@#$%^&*()-_=+[]{};:,.?/~")) }
            if sets.isEmpty { sets = ["abcdefghijklmnopqrstuvwxyz"] }
            let all = Array(sets.joined())
            let length = max(o.length, sets.count)
            var chars = sets.map { set -> Character in let a = Array(set); return a[uniform(a.count)] }
            while chars.count < length { chars.append(all[uniform(all.count)]) }
            // Fisher–Yates so required characters are not always first
            for i in stride(from: chars.count - 1, to: 0, by: -1) { chars.swapAt(i, uniform(i + 1)) }
            return String(chars)
        }
    }
}

enum WordList {
    /// Common 4–7 letter words from the system dictionary (≈ 13–14 bits each), with a built-in fallback.
    static let words: [String] = {
        if let raw = try? String(contentsOfFile: "/usr/share/dict/words", encoding: .utf8) {
            let list = raw.split(separator: "\n").map(String.init).filter {
                (4...7).contains($0.count) && $0.allSatisfy { $0.isLowercase && $0.isASCII && $0.isLetter }
            }
            if list.count > 2000 { return list }
        }
        return "apple river stone cloud amber maple tiger orbit pixel lemon candle forest silver rocket garden planet ocean violet thunder copper velvet harbor meadow falcon winter summer autumn spring breeze canyon desert island jungle lagoon marble nectar opal prairie quartz raven sierra tundra urban valley willow zephyr anchor bamboo cactus dragon ember feather glacier hazel ivory jasmine koala lantern mango nimbus olive pepper quiver rumble saffron tulip umber vortex walnut yonder zinnia".split(separator: " ").map(String.init)
    }()
}

// MARK: - Strength

struct PasswordStrength {
    let score: Int          // 0…4
    let entropyBits: Double
    var label: String { ["Very weak", "Weak", "Fair", "Strong", "Excellent"][score] }

    private static let common: Set<String> = [
        "password", "123456", "12345678", "123456789", "qwerty", "abc123", "111111", "letmein", "welcome", "admin",
        "iloveyou", "monkey", "dragon", "football", "baseball", "master", "sunshine", "princess", "password1",
        "qwerty123", "1q2w3e4r", "pakistan", "000000", "1234567890", "zaq12wsx", "asdfgh", "passw0rd"
    ]

    static func evaluate(_ pw: String) -> PasswordStrength {
        if pw.isEmpty { return PasswordStrength(score: 0, entropyBits: 0) }
        if common.contains(pw.lowercased()) { return PasswordStrength(score: 0, entropyBits: 5) }
        var pool = 0
        if pw.contains(where: \.isLowercase) { pool += 26 }
        if pw.contains(where: \.isUppercase) { pool += 26 }
        if pw.contains(where: \.isNumber) { pool += 10 }
        if pw.contains(where: { !$0.isLetter && !$0.isNumber }) { pool += 32 }
        var bits = Double(pw.count) * log2(Double(max(pool, 2)))
        // penalise repeats and sequences
        let unique = Set(pw).count
        if unique < pw.count / 2 { bits *= 0.6 }
        let lower = pw.lowercased()
        for seq in ["abcdef", "123456", "qwerty", "asdf", "zxcv"] where lower.contains(seq) { bits *= 0.7 }
        let score: Int
        switch bits {
        case ..<28: score = 0
        case ..<40: score = 1
        case ..<60: score = 2
        case ..<80: score = 3
        default: score = 4
        }
        return PasswordStrength(score: score, entropyBits: bits)
    }
}

// MARK: - TOTP (RFC 6238)

struct TOTPConfig {
    var secret: Data
    var digits = 6
    var period = 30
    var algorithm = "SHA1"

    /// Accepts a raw base32 secret or a full `otpauth://totp/…` URI.
    static func parse(_ input: String) -> TOTPConfig? {
        let s = input.trimmingCharacters(in: .whitespacesAndNewlines)
        if s.lowercased().hasPrefix("otpauth://"), let comps = URLComponents(string: s) {
            let q = Dictionary((comps.queryItems ?? []).map { ($0.name.lowercased(), $0.value ?? "") }, uniquingKeysWith: { a, _ in a })
            guard let secret = q["secret"].flatMap(Base32.decode) else { return nil }
            var c = TOTPConfig(secret: secret)
            if let d = q["digits"].flatMap(Int.init), (6...8).contains(d) { c.digits = d }
            if let p = q["period"].flatMap(Int.init), p > 0 { c.period = p }
            if let a = q["algorithm"]?.uppercased(), ["SHA1", "SHA256", "SHA512"].contains(a) { c.algorithm = a }
            return c
        }
        guard let secret = Base32.decode(s), !secret.isEmpty else { return nil }
        return TOTPConfig(secret: secret)
    }

    func code(at date: Date = Date()) -> String {
        var counter = UInt64(date.timeIntervalSince1970 / Double(period)).bigEndian
        let msg = withUnsafeBytes(of: &counter) { Data($0) }
        let key = SymmetricKey(data: secret)
        let mac: Data
        switch algorithm {
        case "SHA256": mac = Data(HMAC<SHA256>.authenticationCode(for: msg, using: key))
        case "SHA512": mac = Data(HMAC<SHA512>.authenticationCode(for: msg, using: key))
        default: mac = Data(HMAC<Insecure.SHA1>.authenticationCode(for: msg, using: key))
        }
        let offset = Int(mac[mac.count - 1] & 0x0f)
        let bin = (UInt32(mac[offset] & 0x7f) << 24) | (UInt32(mac[offset + 1]) << 16)
            | (UInt32(mac[offset + 2]) << 8) | UInt32(mac[offset + 3])
        let mod = UInt32(pow(10, Double(digits)))
        let num = String(bin % mod)
        return String(repeating: "0", count: max(0, digits - num.count)) + num
    }

    /// "123456" → "123 456"
    static func grouped(_ code: String) -> String {
        code.count >= 6 ? String(code.prefix(code.count / 2)) + " " + String(code.suffix(code.count - code.count / 2)) : code
    }

    func secondsRemaining(at date: Date = Date()) -> Int {
        period - Int(date.timeIntervalSince1970) % period
    }
}

enum Base32 {
    private static let alphabet = Array("ABCDEFGHIJKLMNOPQRSTUVWXYZ234567")
    static func decode(_ input: String) -> Data? {
        let clean = input.uppercased().filter { !"= -".contains($0) }
        var bits = 0, value = 0
        var out = Data()
        for ch in clean {
            guard let idx = alphabet.firstIndex(of: ch) else { return nil }
            value = (value << 5) | idx
            bits += 5
            if bits >= 8 {
                out.append(UInt8((value >> (bits - 8)) & 0xff))
                bits -= 8
            }
        }
        return out.isEmpty ? nil : out
    }
}
