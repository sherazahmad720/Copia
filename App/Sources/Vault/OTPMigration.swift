import Foundation
import AppKit
import CoreImage
import CoreImage.CIFilterBuiltins

// MARK: - Base32 encoding (RFC 4648, no padding)

extension Base32 {
    private static let encodeAlphabet = Array("ABCDEFGHIJKLMNOPQRSTUVWXYZ234567")

    static func encode(_ data: Data) -> String {
        var out = ""
        out.reserveCapacity((data.count * 8 + 4) / 5)
        var buffer = 0, bits = 0
        for byte in data {
            buffer = (buffer << 8) | Int(byte)
            bits += 8
            while bits >= 5 {
                out.append(encodeAlphabet[(buffer >> (bits - 5)) & 0x1f])
                bits -= 5
            }
            buffer &= (1 << bits) - 1
        }
        if bits > 0 { out.append(encodeAlphabet[(buffer << (5 - bits)) & 0x1f]) }
        return out
    }
}

// MARK: - Account model

struct OTPAccount: Equatable, Identifiable {
    var id = UUID()
    var issuer: String
    var name: String          // account, e.g. "me@gmail.com"
    var secret: Data
    var algorithm: String     // "SHA1" | "SHA256" | "SHA512" | "MD5"
    var digits: Int           // 6 or 8
    var period: Int           // 30 default
    var isHOTP: Bool
    var counter: UInt64

    init(id: UUID = UUID(), issuer: String, name: String, secret: Data, algorithm: String = "SHA1",
         digits: Int = 6, period: Int = 30, isHOTP: Bool = false, counter: UInt64 = 0) {
        self.id = id; self.issuer = issuer; self.name = name; self.secret = secret
        self.algorithm = algorithm; self.digits = digits; self.period = period
        self.isHOTP = isHOTP; self.counter = counter
    }

    /// Compares everything except `id`.
    static func == (a: OTPAccount, b: OTPAccount) -> Bool {
        a.issuer == b.issuer && a.name == b.name && a.secret == b.secret && a.algorithm == b.algorithm
            && a.digits == b.digits && a.period == b.period && a.isHOTP == b.isHOTP && a.counter == b.counter
    }
}

// MARK: - Minimal protobuf

private struct ProtoWriter {
    private(set) var buf: [UInt8] = []

    mutating func varint(_ v: UInt64) {
        var v = v
        while v >= 0x80 { buf.append(UInt8(v & 0x7f) | 0x80); v >>= 7 }
        buf.append(UInt8(v))
    }
    mutating func tag(_ field: Int, _ wire: Int) { varint(UInt64(field << 3 | wire)) }
    /// int32/int64/enum fields: negative values are sign-extended to 64 bits (10-byte varint), like protobuf.
    mutating func int(_ field: Int, _ v: Int64) {
        guard v != 0 else { return }           // proto3: defaults are omitted
        tag(field, 0); varint(UInt64(bitPattern: v))
    }
    mutating func uint(_ field: Int, _ v: UInt64) {
        guard v != 0 else { return }
        tag(field, 0); varint(v)
    }
    mutating func bytes(_ field: Int, _ data: [UInt8]) {
        tag(field, 2); varint(UInt64(data.count)); buf.append(contentsOf: data)
    }
    mutating func string(_ field: Int, _ s: String) {
        guard !s.isEmpty else { return }
        bytes(field, Array(s.utf8))
    }
}

private enum ProtoValue {
    case varint(UInt64)
    case bytes(ArraySlice<UInt8>)
    case fixed       // 32/64-bit values; not used by this schema
}

private enum ProtoReader {
    /// Parses one message level into (field, value) pairs. Returns nil on malformed input.
    static func fields(_ buf: ArraySlice<UInt8>) -> [(Int, ProtoValue)]? {
        var out: [(Int, ProtoValue)] = []
        var i = buf.startIndex
        let end = buf.endIndex

        func readVarint() -> UInt64? {
            var result: UInt64 = 0, shift: UInt64 = 0
            while i < end {
                let b = buf[i]; i += 1
                if shift == 63 && b > 1 { return nil }          // overflows 64 bits
                result |= UInt64(b & 0x7f) << shift
                if b & 0x80 == 0 { return result }
                shift += 7
                if shift > 63 { return nil }
            }
            return nil                                          // truncated
        }

        while i < end {
            guard let key = readVarint() else { return nil }
            let field = Int(truncatingIfNeeded: key >> 3)
            let wire = Int(key & 7)
            guard field > 0 else { return nil }
            switch wire {
            case 0:
                guard let v = readVarint() else { return nil }
                out.append((field, .varint(v)))
            case 1:
                guard end - i >= 8 else { return nil }
                i += 8; out.append((field, .fixed))
            case 2:
                guard let len = readVarint(), len <= UInt64(end - i) else { return nil }
                let n = Int(len)
                out.append((field, .bytes(buf[i..<(i + n)])))
                i += n
            case 5:
                guard end - i >= 4 else { return nil }
                i += 4; out.append((field, .fixed))
            default:
                return nil                                      // groups (3/4) and invalid wire types
            }
        }
        return out
    }
}

// MARK: - Google Authenticator migration + otpauth URIs

enum OTPMigration {
    private static let algorithms = ["SHA1", "SHA256", "SHA512", "MD5"]   // proto enum 1...4

    // MARK: Parsing

    /// Accepts any of: an `otpauth-migration://offline?data=...` URI (Google Authenticator export; data is URL-encoded base64 of a protobuf MigrationPayload), one or more `otpauth://totp/...` or `otpauth://hotp/...` URIs, or several of these separated by whitespace/newlines. Unknown/invalid parts are skipped. Never crashes on garbage input.
    static func parse(_ text: String) -> [OTPAccount] {
        var result: [OTPAccount] = []
        for line in uriChunks(text) {
            let chunk = cutAtWhitespace(line)
            if chunk.lowercased().hasPrefix("otpauth-migration:") {
                let found = parseMigration(chunk)
                // Fallback: the base64 '+' may have been turned into spaces (form-decoding) — use the whole line.
                result += found.isEmpty && chunk != line ? parseMigration(line) : found
            } else if let a = parseOTPAuth(chunk) {
                result.append(a)
            }
        }
        return result
    }

    /// Finds every `otpauth://` / `otpauth-migration://` occurrence and cuts out the URI that starts there.
    private static func uriChunks(_ text: String) -> [String] {
        var starts: [String.Index] = []
        var searchFrom = text.startIndex
        while let r = text.range(of: "otpauth", options: .caseInsensitive, range: searchFrom..<text.endIndex) {
            let rest = text[r.upperBound...].lowercased()
            if rest.hasPrefix("://") || rest.hasPrefix("-migration://") { starts.append(r.lowerBound) }
            searchFrom = r.upperBound
        }
        var chunks: [String] = []
        for (n, start) in starts.enumerated() {
            let stop = n + 1 < starts.count ? starts[n + 1] : text.endIndex
            var s = Substring(text[start..<stop])
            if let nl = s.firstIndex(where: { $0.isNewline }) { s = s[..<nl] }   // a URI never spans lines
            let trimmed = trimJunk(s)
            if !trimmed.isEmpty { chunks.append(trimmed) }
        }
        return chunks
    }

    /// A URI ends at the first whitespace after its '?' (labels pasted unencoded may contain spaces).
    private static func cutAtWhitespace(_ s: String) -> String {
        guard let q = s.firstIndex(of: "?"), let ws = s[q...].firstIndex(where: { $0.isWhitespace }) else { return s }
        return trimJunk(s[..<ws])
    }

    private static func trimJunk(_ s: Substring) -> String {
        s.trimmingCharacters(in: CharacterSet.whitespaces.union(CharacterSet(charactersIn: "\"'<>,;")))
    }

    /// Splits "a=b&c=d" into raw (still percent-encoded) pairs; names lowercased. First occurrence wins.
    private static func rawQuery(_ query: Substring) -> [String: String] {
        var q: [String: String] = [:]
        for part in query.split(separator: "&") {
            let kv = part.split(separator: "=", maxSplits: 1, omittingEmptySubsequences: false)
            let key = (String(kv[0]).removingPercentEncoding ?? String(kv[0])).lowercased()
            if q[key] == nil { q[key] = kv.count > 1 ? String(kv[1]) : "" }
        }
        return q
    }

    private static func decodePercent(_ s: Substring) -> String { String(s).removingPercentEncoding ?? String(s) }

    private static func parseMigration(_ uri: String) -> [OTPAccount] {
        guard let qi = uri.firstIndex(of: "?") else { return [] }
        guard let raw = rawQuery(uri[uri.index(after: qi)...])["data"] else { return [] }
        var b64 = raw.removingPercentEncoding ?? raw
        b64 = b64.replacingOccurrences(of: " ", with: "+")         // '+' that got form-decoded to space
            .replacingOccurrences(of: "-", with: "+")
            .replacingOccurrences(of: "_", with: "/")
            .filter { !$0.isWhitespace && $0 != "=" }
        if b64.count % 4 == 1 { return [] }
        b64 += String(repeating: "=", count: (4 - b64.count % 4) % 4)
        guard let data = Data(base64Encoded: b64) else { return [] }
        return decodePayload([UInt8](data))
    }

    /// Decodes a protobuf MigrationPayload. Invalid OtpParameters entries are skipped.
    private static func decodePayload(_ bytes: [UInt8]) -> [OTPAccount] {
        guard let top = ProtoReader.fields(bytes[...]) else { return [] }
        var accounts: [OTPAccount] = []
        for case let (1, .bytes(sub)) in top {
            guard let f = ProtoReader.fields(sub) else { continue }
            var secret = Data(), name = "", issuer = ""
            var alg: UInt64 = 0, digits: UInt64 = 0, type: UInt64 = 0, counter: UInt64 = 0
            for (field, value) in f {
                switch (field, value) {
                case (1, .bytes(let b)): secret = Data(b)
                case (2, .bytes(let b)): name = String(decoding: b, as: UTF8.self)
                case (3, .bytes(let b)): issuer = String(decoding: b, as: UTF8.self)
                case (4, .varint(let v)): alg = v
                case (5, .varint(let v)): digits = v
                case (6, .varint(let v)): type = v
                case (7, .varint(let v)): counter = v
                default: break
                }
            }
            guard !secret.isEmpty else { continue }
            (issuer, name) = splitName(name, issuer: issuer)
            accounts.append(OTPAccount(
                issuer: issuer, name: name, secret: secret,
                algorithm: (1...4).contains(alg) ? algorithms[Int(alg) - 1] : "SHA1",
                digits: digits == 2 ? 8 : 6,
                period: 30,
                isHOTP: type == 1,
                counter: counter))
        }
        return accounts
    }

    /// Google's `name` is sometimes "Issuer:account". Split when issuer is empty; drop a redundant "Issuer:" prefix.
    private static func splitName(_ name: String, issuer: String) -> (String, String) {
        if issuer.isEmpty, let c = name.firstIndex(of: ":") {
            let pre = name[..<c].trimmingCharacters(in: .whitespaces)
            let acct = name[name.index(after: c)...].trimmingCharacters(in: .whitespaces)
            return (pre, acct)
        }
        if !issuer.isEmpty, name.hasPrefix(issuer + ":") {
            return (issuer, name.dropFirst(issuer.count + 1).trimmingCharacters(in: .whitespaces))
        }
        return (issuer, name)
    }

    private static func parseOTPAuth(_ uri: String) -> OTPAccount? {
        guard let schemeEnd = uri.range(of: "://") else { return nil }
        let afterScheme = uri[schemeEnd.upperBound...]
        guard let slash = afterScheme.firstIndex(of: "/") else { return nil }
        let type = afterScheme[..<slash].lowercased()
        guard type == "totp" || type == "hotp" else { return nil }
        let rest = afterScheme[afterScheme.index(after: slash)...]
        let qi = rest.firstIndex(of: "?") ?? rest.endIndex
        let rawLabel = rest[..<qi]
        let q = qi < rest.endIndex ? rawQuery(rest[rest.index(after: qi)...]) : [:]

        guard let secretRaw = q["secret"], let secret = Base32.decode(decodePercent(Substring(secretRaw))),
              !secret.isEmpty else { return nil }

        // Label: "Issuer:account" (separator may be literal ':' or %3A) or just "account".
        var prefix = "", account: String
        if let c = rawLabel.firstIndex(of: ":") {
            prefix = decodePercent(rawLabel[..<c])
            account = decodePercent(rawLabel[rawLabel.index(after: c)...])
        } else {
            let label = decodePercent(rawLabel)
            if q["issuer"] == nil, let c = label.firstIndex(of: ":") {
                prefix = String(label[..<c]); account = String(label[label.index(after: c)...])
            } else {
                account = label
            }
        }
        account = account.trimmingCharacters(in: .whitespaces)
        let issuer = q["issuer"].map { decodePercent(Substring($0)) } ?? prefix.trimmingCharacters(in: .whitespaces)

        var a = OTPAccount(issuer: issuer, name: account, secret: secret, isHOTP: type == "hotp")
        if let alg = q["algorithm"].map({ decodePercent(Substring($0)).uppercased().replacingOccurrences(of: "-", with: "") }),
           algorithms.contains(alg) { a.algorithm = alg }
        if let d = q["digits"].flatMap({ Int($0) }), (6...8).contains(d) { a.digits = d }
        if let p = q["period"].flatMap({ Int($0) }), p > 0, p <= 86_400 { a.period = p }
        if let c = q["counter"].flatMap({ UInt64($0) }) { a.counter = c }
        return a
    }

    // MARK: Export

    /// Google-Authenticator-compatible export payloads, `batchSize` accounts per QR, with version=1, batch_size, batch_index, batch_id set like Google does.
    /// Note: the migration format cannot carry period (always 30) or digits other than 6/8 (others export as 6).
    static func migrationURIs(for accounts: [OTPAccount], batchSize: Int = 8) -> [String] {
        guard !accounts.isEmpty else { return [] }
        let per = max(1, batchSize)
        let batches = stride(from: 0, to: accounts.count, by: per).map { Array(accounts[$0..<min($0 + per, accounts.count)]) }
        let batchID = Int64(Int32.random(in: 1...Int32.max))
        return batches.enumerated().map { index, batch in
            var w = ProtoWriter()
            for a in batch {
                var p = ProtoWriter()
                p.bytes(1, [UInt8](a.secret))
                p.string(2, a.name)
                p.string(3, a.issuer)
                p.int(4, Int64((algorithms.firstIndex(of: a.algorithm.uppercased()) ?? 0) + 1))
                p.int(5, a.digits == 8 ? 2 : 1)
                p.int(6, a.isHOTP ? 1 : 2)
                if a.isHOTP { p.uint(7, a.counter) }
                w.bytes(1, p.buf)
            }
            w.int(2, 1)                       // version
            w.int(3, Int64(batches.count))    // batch_size = number of QR codes in the set
            w.int(4, Int64(index))            // batch_index
            w.int(5, batchID)                 // batch_id, shared by all codes in the set
            let b64 = Data(w.buf).base64EncodedString()
            return "otpauth-migration://offline?data=" + percentEncode(b64)
        }
    }

    /// Standard key-URI: otpauth://totp/Issuer:name?secret=BASE32&issuer=Issuer&algorithm=SHA1&digits=6&period=30 (percent-encode label & params properly; hotp uses counter=).
    static func otpauthURI(_ a: OTPAccount) -> String {
        let label = a.issuer.isEmpty ? percentEncode(a.name) : percentEncode(a.issuer) + ":" + percentEncode(a.name)
        var params = ["secret=" + Base32.encode(a.secret)]
        // An empty issuer= keeps a ':' inside the account name from being read back as an issuer prefix.
        if !a.issuer.isEmpty || a.name.contains(":") { params.append("issuer=" + percentEncode(a.issuer)) }
        params.append("algorithm=" + percentEncode(a.algorithm.uppercased()))
        params.append("digits=\(a.digits)")
        params.append(a.isHOTP ? "counter=\(a.counter)" : "period=\(a.period)")
        return "otpauth://\(a.isHOTP ? "hotp" : "totp")/\(label)?" + params.joined(separator: "&")
    }

    private static let unreserved = CharacterSet(charactersIn:
        "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-._~")

    private static func percentEncode(_ s: String) -> String {
        s.addingPercentEncoding(withAllowedCharacters: unreserved) ?? s
    }
}

// MARK: - QR rendering

enum QRCode {
    private static let context = CIContext(options: [.useSoftwareRenderer: false])

    /// Crisp QR NSImage via CoreImage CIFilter.qrCodeGenerator (correction level "M"), scaled with nearest-neighbour so it is sharp; `size` is the output edge in points.
    static func image(_ string: String, size: CGFloat) -> NSImage? {
        guard size > 0, size.isFinite, let message = string.data(using: .utf8) else { return nil }
        let filter = CIFilter.qrCodeGenerator()
        filter.message = message
        filter.correctionLevel = "M"
        guard let output = filter.outputImage,
              let qr = context.createCGImage(output, from: output.extent.integral) else { return nil }

        // Render at 2x for Retina, integral pixels per module, plus extra white quiet zone.
        let quiet = 2
        let modules = qr.width + quiet * 2
        let targetPixels = Int((size * 2).rounded(.up))
        let scale = max(1, Int((Double(targetPixels) / Double(modules)).rounded(.up)))
        let px = modules * scale
        guard let ctx = CGContext(data: nil, width: px, height: px, bitsPerComponent: 8, bytesPerRow: 0,
                                  space: CGColorSpaceCreateDeviceRGB(),
                                  bitmapInfo: CGImageAlphaInfo.noneSkipLast.rawValue) else { return nil }
        ctx.setFillColor(CGColor(red: 1, green: 1, blue: 1, alpha: 1))
        ctx.fill(CGRect(x: 0, y: 0, width: px, height: px))
        ctx.interpolationQuality = .none
        ctx.setShouldAntialias(false)
        ctx.draw(qr, in: CGRect(x: quiet * scale, y: quiet * scale, width: qr.width * scale, height: qr.height * scale))
        guard let cg = ctx.makeImage() else { return nil }
        return NSImage(cgImage: cg, size: NSSize(width: size, height: size))
    }
}
