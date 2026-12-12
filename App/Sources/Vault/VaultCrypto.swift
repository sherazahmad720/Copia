import Foundation
import CryptoKit
import CommonCrypto
import Security

/// Key hierarchy:
///   master password ──PBKDF2-SHA256(600k)──▶ KEK ──AES-GCM──▶ wraps the random 256-bit vault key (VK)
///   VK ──AES-GCM──▶ encrypts the whole item list (and protected snippets)
/// Changing the master password only re-wraps VK; data is never re-keyed.
enum VaultCrypto {
    static let defaultIterations = 600_000

    enum Failure: LocalizedError {
        case kdf, wrongPassword, corrupt
        var errorDescription: String? {
            switch self {
            case .kdf: return "Key derivation failed."
            case .wrongPassword: return "Wrong master password."
            case .corrupt: return "The vault file is damaged."
            }
        }
    }

    static func randomBytes(_ count: Int) -> Data {
        var data = Data(count: count)
        let status = data.withUnsafeMutableBytes { SecRandomCopyBytes(kSecRandomDefault, count, $0.baseAddress!) }
        precondition(status == errSecSuccess, "SecRandomCopyBytes failed")
        return data
    }

    static func deriveKey(password: String, salt: Data, iterations: Int) throws -> SymmetricKey {
        let pw = Array(password.utf8)
        var derived = [UInt8](repeating: 0, count: 32)
        let status = salt.withUnsafeBytes { saltPtr in
            CCKeyDerivationPBKDF(CCPBKDFAlgorithm(kCCPBKDF2),
                                 pw.map { Int8(bitPattern: $0) }, pw.count,
                                 saltPtr.bindMemory(to: UInt8.self).baseAddress, salt.count,
                                 CCPseudoRandomAlgorithm(kCCPRFHmacAlgSHA256), UInt32(iterations),
                                 &derived, derived.count)
        }
        guard status == kCCSuccess else { throw Failure.kdf }
        defer { _ = derived.withUnsafeMutableBytes { memset($0.baseAddress!, 0, $0.count) } }
        return SymmetricKey(data: derived)
    }

    static func seal(_ data: Data, key: SymmetricKey, aad: Data = Data()) throws -> Data {
        guard let combined = try AES.GCM.seal(data, using: key, authenticating: aad).combined else { throw Failure.corrupt }
        return combined
    }

    static func open(_ combined: Data, key: SymmetricKey, aad: Data = Data()) throws -> Data {
        let box = try AES.GCM.SealedBox(combined: combined)
        return try AES.GCM.open(box, using: key, authenticating: aad)
    }

    static func keyData(_ key: SymmetricKey) -> Data { key.withUnsafeBytes { Data($0) } }
}
