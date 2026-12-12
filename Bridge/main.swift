// copia-bridge — Chrome native-messaging host.
// Chrome starts this process and talks to it over stdin/stdout (4-byte length + JSON).
// It relays each message to the running Copia app over a private Unix socket.
import Foundation
import Darwin

let socketPath: String = {
    if let override = ProcessInfo.processInfo.environment["COPIA_DATA_DIR"], !override.isEmpty {
        return (override as NSString).appendingPathComponent("bridge.sock")
    }
    let base = FileManager.default.urls(for: .applicationSupportDirectory, in: .userDomainMask)[0]
    return base.appendingPathComponent("Copia/bridge.sock").path
}()

let stdoutLock = NSLock()

func readExactly(_ fd: Int32, _ count: Int) -> Data? {
    var buf = [UInt8](repeating: 0, count: count)
    var got = 0
    while got < count {
        let n = buf.withUnsafeMutableBytes { read(fd, $0.baseAddress! + got, count - got) }
        if n <= 0 { return nil }
        got += n
    }
    return Data(buf)
}

func readFrame(_ fd: Int32) -> Data? {
    guard let header = readExactly(fd, 4) else { return nil }
    let len = header.withUnsafeBytes { $0.loadUnaligned(as: UInt32.self) }.littleEndian
    guard len > 0, len < 8 * 1_048_576 else { return nil }
    return readExactly(fd, Int(len))
}

func writeFrame(_ fd: Int32, _ data: Data) {
    var len = UInt32(data.count).littleEndian
    var frame = Data(bytes: &len, count: 4)
    frame.append(data)
    frame.withUnsafeBytes { raw in
        var off = 0
        while off < raw.count {
            let n = write(fd, raw.baseAddress! + off, raw.count - off)
            if n <= 0 { return }
            off += n
        }
    }
}

func reply(_ object: [String: Any]) {
    guard let data = try? JSONSerialization.data(withJSONObject: object) else { return }
    stdoutLock.lock()
    writeFrame(STDOUT_FILENO, data)
    stdoutLock.unlock()
}

func connectToApp() -> Int32? {
    let fd = socket(AF_UNIX, SOCK_STREAM, 0)
    guard fd >= 0 else { return nil }
    var one: Int32 = 1
    setsockopt(fd, SOL_SOCKET, SO_NOSIGPIPE, &one, socklen_t(MemoryLayout<Int32>.size))
    var addr = sockaddr_un()
    addr.sun_family = sa_family_t(AF_UNIX)
    let bytes = Array(socketPath.utf8)
    guard bytes.count < MemoryLayout.size(ofValue: addr.sun_path) else { close(fd); return nil }
    withUnsafeMutableBytes(of: &addr.sun_path) { raw in
        raw.copyBytes(from: bytes)
        raw[bytes.count] = 0
    }
    let ok = withUnsafePointer(to: &addr) {
        $0.withMemoryRebound(to: sockaddr.self, capacity: 1) { connect(fd, $0, socklen_t(MemoryLayout<sockaddr_un>.size)) }
    }
    if ok != 0 { close(fd); return nil }
    return fd
}

/// Opens Copia.app (this binary lives at Copia.app/Contents/MacOS/copia-bridge).
func launchApp() {
    let exe = URL(fileURLWithPath: CommandLine.arguments[0]).resolvingSymlinksInPath()
    let appURL = exe.deletingLastPathComponent().deletingLastPathComponent().deletingLastPathComponent()
    let p = Process()
    p.executableURL = URL(fileURLWithPath: "/usr/bin/open")
    p.arguments = appURL.pathExtension == "app" ? ["-g", appURL.path] : ["-g", "-b", "com.copia.app"]
    try? p.run()
}

signal(SIGPIPE, SIG_IGN)

var appFD: Int32? = nil
let appLock = NSLock()

func startReader(_ fd: Int32) {
    let t = Thread {
        while let data = readFrame(fd) {
            stdoutLock.lock()
            writeFrame(STDOUT_FILENO, data)
            stdoutLock.unlock()
        }
        appLock.lock()
        if appFD == fd { appFD = nil }
        appLock.unlock()
        close(fd)
    }
    t.start()
}

func ensureConnection() -> Int32? {
    appLock.lock()
    defer { appLock.unlock() }
    if let fd = appFD { return fd }
    guard let fd = connectToApp() else { return nil }
    appFD = fd
    startReader(fd)
    return fd
}

// Main loop: Chrome → app
while let data = readFrame(STDIN_FILENO) {
    let message = (try? JSONSerialization.jsonObject(with: data)) as? [String: Any] ?? [:]
    let id = message["id"] ?? NSNull()
    if message["type"] as? String == "launchApp" {
        launchApp()
        reply(["id": id, "ok": true])
        continue
    }
    if let fd = ensureConnection() {
        writeFrame(fd, data)
    } else {
        reply(["id": id, "ok": false, "error": "app_not_running"])
    }
}
exit(0)
