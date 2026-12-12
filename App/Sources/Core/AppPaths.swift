import Foundation

/// Every file Copia writes lives under one folder so backups and wipes are trivial.
/// `~/Library/Application Support/Copia/`
enum AppPaths {
    static let bundleID = "com.copia.app"
    static let bridgeHostName = "com.copia.bridge"
    /// Fixed ID of the bundled Chrome extension (derived from the public key in its manifest).
    static let chromeExtensionID = "fbhjoniipjepphnhacejoggpinopeclc"

    static let root: URL = {
        let base: URL
        if let override = ProcessInfo.processInfo.environment["COPIA_DATA_DIR"], !override.isEmpty {
            base = URL(fileURLWithPath: override, isDirectory: true)
        } else {
            base = FileManager.default.urls(for: .applicationSupportDirectory, in: .userDomainMask)[0]
                .appendingPathComponent("Copia", isDirectory: true)
        }
        ensureDirectory(base)
        return base
    }()

    static let images: URL = {
        let url = root.appendingPathComponent("Images", isDirectory: true)
        ensureDirectory(url)
        return url
    }()

    static var clipboardFile: URL { root.appendingPathComponent("clipboard.json") }
    static var snippetsFile: URL { root.appendingPathComponent("snippets.json") }
    static var vaultFile: URL { root.appendingPathComponent("vault.json") }
    static var settingsFile: URL { root.appendingPathComponent("settings.json") }
    static var socketPath: String { root.appendingPathComponent("bridge.sock").path }

    static var defaultBackupFolder: URL {
        FileManager.default.urls(for: .documentDirectory, in: .userDomainMask)[0]
            .appendingPathComponent("Copia Backups", isDirectory: true)
    }

    /// Path of the native-messaging helper embedded in the app bundle.
    static var bridgeExecutable: URL {
        Bundle.main.bundleURL.appendingPathComponent("Contents/MacOS/copia-bridge")
    }

    static var bundledExtensionFolder: URL? {
        Bundle.main.url(forResource: "ChromeExtension", withExtension: nil)
    }

    static func ensureDirectory(_ url: URL) {
        let fm = FileManager.default
        if !fm.fileExists(atPath: url.path) {
            try? fm.createDirectory(at: url, withIntermediateDirectories: true,
                                    attributes: [.posixPermissions: 0o700])
        }
    }

    static func directorySize(_ url: URL) -> Int64 {
        guard let e = FileManager.default.enumerator(at: url, includingPropertiesForKeys: [.fileSizeKey]) else { return 0 }
        var total: Int64 = 0
        for case let file as URL in e {
            total += Int64((try? file.resourceValues(forKeys: [.fileSizeKey]).fileSize) ?? 0)
        }
        return total
    }
}
