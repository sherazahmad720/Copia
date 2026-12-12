import Foundation

enum JSONIO {
    static func encoder(pretty: Bool = false) -> JSONEncoder {
        let e = JSONEncoder()
        e.dateEncodingStrategy = .iso8601
        e.outputFormatting = pretty ? [.prettyPrinted, .sortedKeys, .withoutEscapingSlashes] : [.withoutEscapingSlashes]
        return e
    }

    static var decoder: JSONDecoder {
        let d = JSONDecoder()
        d.dateDecodingStrategy = .iso8601
        return d
    }

    static func read<T: Decodable>(_ type: T.Type, from url: URL) throws -> T {
        let data = try Data(contentsOf: url)
        return try decoder.decode(T.self, from: data)
    }

    /// Atomic write with owner-only permissions.
    static func write<T: Encodable>(_ value: T, to url: URL, pretty: Bool = false) throws {
        let data = try encoder(pretty: pretty).encode(value)
        try writeData(data, to: url)
    }

    static func writeData(_ data: Data, to url: URL) throws {
        AppPaths.ensureDirectory(url.deletingLastPathComponent())
        try data.write(to: url, options: [.atomic])
        try? FileManager.default.setAttributes([.posixPermissions: 0o600], ofItemAtPath: url.path)
    }
}

/// Coalesces many quick changes into a single disk write.
@MainActor
final class DebouncedSaver {
    private let delay: TimeInterval
    private let action: () -> Void
    private var work: DispatchWorkItem?

    init(delay: TimeInterval = 0.6, action: @escaping () -> Void) {
        self.delay = delay
        self.action = action
    }

    func schedule() {
        work?.cancel()
        let item = DispatchWorkItem { [weak self] in self?.flush() }
        work = item
        DispatchQueue.main.asyncAfter(deadline: .now() + delay, execute: item)
    }

    func flush() {
        work?.cancel()
        work = nil
        action()
    }
}

extension KeyedDecodingContainer {
    /// Decode with a default so older/newer files never fail to load.
    func value<T: Decodable>(_ key: Key, _ fallback: T) -> T {
        (try? decodeIfPresent(T.self, forKey: key)) ?? fallback
    }
}
