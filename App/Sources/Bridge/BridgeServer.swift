import Foundation
import Darwin

/// Unix-domain socket the `copia-bridge` helper connects to. Messages are framed as
/// 4-byte little-endian length + UTF-8 JSON, the same framing Chrome native messaging uses.
/// Only the helper binary inside this app bundle may connect (checked via the peer's PID).
final class BridgeServer: @unchecked Sendable {
    typealias Handler = @MainActor ([String: Any]) async -> [String: Any]

    private let path: String
    private let handler: Handler
    private var listenFD: Int32 = -1
    private var source: DispatchSourceRead?
    private let queue = DispatchQueue(label: "copia.bridge.accept")

    init(path: String, handler: @escaping Handler) {
        self.path = path
        self.handler = handler
    }

    func start() {
        stop()
        unlink(path)
        let fd = socket(AF_UNIX, SOCK_STREAM, 0)
        guard fd >= 0 else { return }
        var addr = sockaddr_un()
        addr.sun_family = sa_family_t(AF_UNIX)
        let bytes = Array(path.utf8)
        guard bytes.count < MemoryLayout.size(ofValue: addr.sun_path) else { close(fd); return }
        withUnsafeMutableBytes(of: &addr.sun_path) { raw in
            raw.copyBytes(from: bytes)
            raw[bytes.count] = 0
        }
        let len = socklen_t(MemoryLayout<sockaddr_un>.size)
        let ok = withUnsafePointer(to: &addr) {
            $0.withMemoryRebound(to: sockaddr.self, capacity: 1) { bind(fd, $0, len) }
        }
        guard ok == 0 else { NSLog("Copia bridge: bind failed \(errno)"); close(fd); return }
        chmod(path, 0o600)
        guard listen(fd, 8) == 0 else { close(fd); return }
        listenFD = fd

        let src = DispatchSource.makeReadSource(fileDescriptor: fd, queue: queue)
        src.setEventHandler { [weak self] in self?.acceptClient() }
        src.setCancelHandler { close(fd) }
        src.resume()
        source = src
    }

    func stop() {
        source?.cancel()
        source = nil
        listenFD = -1
        unlink(path)
    }

    private func acceptClient() {
        let client = accept(listenFD, nil, nil)
        guard client >= 0 else { return }
        var one: Int32 = 1
        setsockopt(client, SOL_SOCKET, SO_NOSIGPIPE, &one, socklen_t(MemoryLayout<Int32>.size))
        guard Self.peerIsTrusted(client) else {
            NSLog("Copia bridge: rejected untrusted client")
            close(client)
            return
        }
        let thread = Thread { [weak self] in self?.serve(client) }
        thread.name = "copia.bridge.client"
        thread.start()
    }

    private func serve(_ fd: Int32) {
        let conn = ClientConnection(fd: fd)
        defer { conn.close() }
        while let data = Self.readFrame(fd) {
            guard let msg = (try? JSONSerialization.jsonObject(with: data)) as? [String: Any] else { continue }
            let handler = self.handler
            let box = MessageBox(msg)
            Task { @MainActor in
                var reply = await handler(box.value)
                if let id = box.value["id"] { reply["id"] = id }
                if let out = try? JSONSerialization.data(withJSONObject: reply) { conn.send(out) }
            }
        }
    }

    // MARK: Framing

    static func readFrame(_ fd: Int32) -> Data? {
        guard let header = readExactly(fd, 4) else { return nil }
        let length = header.withUnsafeBytes { $0.loadUnaligned(as: UInt32.self) }.littleEndian
        guard length > 0, length < 8 * 1_048_576 else { return nil }
        return readExactly(fd, Int(length))
    }

    static func writeFrame(_ fd: Int32, _ data: Data) {
        var len = UInt32(data.count).littleEndian
        var frame = Data(bytes: &len, count: 4)
        frame.append(data)
        frame.withUnsafeBytes { raw in
            var offset = 0
            while offset < raw.count {
                let n = write(fd, raw.baseAddress! + offset, raw.count - offset)
                if n <= 0 { return }
                offset += n
            }
        }
    }

    private static func readExactly(_ fd: Int32, _ count: Int) -> Data? {
        var buf = [UInt8](repeating: 0, count: count)
        var got = 0
        while got < count {
            let n = buf.withUnsafeMutableBytes { read(fd, $0.baseAddress! + got, count - got) }
            if n <= 0 { return nil }
            got += n
        }
        return Data(buf)
    }

    // MARK: Peer check

    private static func peerIsTrusted(_ fd: Int32) -> Bool {
        #if DEBUG   // test hook; never compiled into release builds
        if ProcessInfo.processInfo.environment["COPIA_BRIDGE_ALLOW_ANY"] == "1" { return true }
        #endif
        var pid: pid_t = 0
        var size = socklen_t(MemoryLayout<pid_t>.size)
        guard getsockopt(fd, SOL_LOCAL, LOCAL_PEERPID, &pid, &size) == 0, pid > 0 else { return false }
        var buf = [CChar](repeating: 0, count: 4096)
        guard proc_pidpath(pid, &buf, UInt32(buf.count)) > 0 else { return false }
        let peer = URL(fileURLWithPath: String(cString: buf)).resolvingSymlinksInPath().path
        let expected = AppPaths.bridgeExecutable.resolvingSymlinksInPath().path
        return peer == expected
    }
}

/// Lets a non-Sendable dictionary cross into the main actor.
private final class MessageBox: @unchecked Sendable {
    let value: [String: Any]
    init(_ v: [String: Any]) { value = v }
}

/// Serialises writes and makes sure nothing is written after the socket closed
/// (a recycled descriptor number could otherwise receive stray data).
private final class ClientConnection: @unchecked Sendable {
    private let fd: Int32
    private let lock = NSLock()
    private var closed = false
    init(fd: Int32) { self.fd = fd }

    func send(_ data: Data) {
        lock.lock(); defer { lock.unlock() }
        guard !closed else { return }
        BridgeServer.writeFrame(fd, data)
    }

    func close() {
        lock.lock(); defer { lock.unlock() }
        guard !closed else { return }
        closed = true
        Darwin.close(fd)
    }
}
