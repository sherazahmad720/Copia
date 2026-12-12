import AppKit

/// Answers requests from the browser extension. Secrets only leave the app for an explicit
/// fill/copy request on an unlocked vault; listing never includes passwords.
@MainActor
final class BridgeHandler {
    private let vault: VaultStore
    private let paste: PasteService
    private let settings: SettingsStore
    var showUnlockUI: () -> Void = {}

    init(vault: VaultStore, paste: PasteService, settings: SettingsStore) {
        self.vault = vault
        self.paste = paste
        self.settings = settings
    }

    func handle(_ msg: [String: Any]) async -> [String: Any] {
        guard settings.value.browserIntegrationEnabled else { return fail("disabled") }
        let type = msg["type"] as? String ?? ""
        switch type {
        case "status", "hello":
            return status()
        case "unlock":
            if vault.state == .locked, vault.canUseBiometrics {
                NSApp.activate(ignoringOtherApps: true)
                _ = await vault.unlockWithBiometrics()
            }
            if !vault.isUnlocked { showUnlockUI() }
            return status()
        case "lock":
            vault.lock()
            return status()
        case "generate":
            return ["ok": true, "password": PasswordGenerator.generate(settings.value.generator)]
        default:
            break
        }

        guard vault.isUnlocked else { return fail("locked") }
        vault.touch()

        switch type {
        case "list":
            let url = msg["url"] as? String ?? ""
            let site = DomainMatcher.host(of: url).map(DomainMatcher.registrableDomain) ?? ""
            return ["ok": true, "items": vault.logins(for: url).map(summary),
                    "others": vault.otherSiteLogins(for: url).map(summary), "site": site]
        case "search":
            let q = (msg["query"] as? String ?? "").trimmingCharacters(in: .whitespaces)
            let found = vault.items.filter { $0.kind == .login && $0.matches(q) }.prefix(50)
            return ["ok": true, "items": found.map(summary)]
        case "codes":
            // 2FA codes: for a page (url) or across the vault (query). Includes the live code.
            let q = (msg["query"] as? String ?? "").trimmingCharacters(in: .whitespaces)
            let list: [VaultItem]
            if !q.isEmpty {
                list = Array(vault.items.filter { $0.hasTOTP && $0.matches(q) }.prefix(30))
            } else if let url = msg["url"] as? String, !url.isEmpty {
                list = vault.codes(for: url)
            } else {
                list = Array(vault.items.filter(\.hasTOTP).prefix(30))
            }
            return ["ok": true, "items": list.compactMap(codeSummary)]
        case "credential":
            guard let item = lookup(msg) else { return fail("not_found") }
            vault.markUsed(item.id)
            var out: [String: Any] = ["ok": true, "username": item.username, "password": item.password]
            if let cfg = TOTPConfig.parse(item.totpSecret), item.hasTOTP { out["totp"] = cfg.code() }
            return out
        case "totp":
            guard let item = lookup(msg), let cfg = TOTPConfig.parse(item.totpSecret) else { return fail("no_totp") }
            vault.markUsed(item.id)
            return ["ok": true, "code": cfg.code(), "remaining": cfg.secondsRemaining()]
        case "copy":
            guard let item = lookup(msg) else { return fail("not_found") }
            let field = msg["field"] as? String ?? "password"
            let value: String
            switch field {
            case "username": value = item.username
            case "totp": value = TOTPConfig.parse(item.totpSecret)?.code() ?? ""
            default: value = item.password
            }
            guard !value.isEmpty else { return fail("empty") }
            if field == "username" { paste.writeText(value) } else {
                paste.copySecret(value, clearAfter: settings.value.clipboardClearSeconds)
            }
            vault.markUsed(item.id)
            return ["ok": true]
        case "check":
            let url = msg["url"] as? String ?? ""
            let username = msg["username"] as? String ?? ""
            let password = msg["password"] as? String ?? ""
            let existing = vault.logins(for: url).first { $0.username == username }
            let state = existing == nil ? "new" : (existing!.password == password ? "same" : "changed")
            return ["ok": true, "status": state]
        case "save":
            let url = msg["url"] as? String ?? ""
            let username = msg["username"] as? String ?? ""
            let password = msg["password"] as? String ?? ""
            let title = msg["title"] as? String
            guard !url.isEmpty, !password.isEmpty else { return fail("invalid") }
            let changed = vault.saveLogin(url: url, username: username, password: password, title: title)
            if changed { Toast.shared.show("Saved login for \(DomainMatcher.host(of: url) ?? url)", icon: "key.fill") }
            return ["ok": true, "saved": changed]
        default:
            return fail("unknown_type")
        }
    }

    private func status() -> [String: Any] {
        let state: String
        switch vault.state {
        case .missing: state = "missing"
        case .locked: state = "locked"
        case .unlocked: state = "unlocked"
        }
        let version = Bundle.main.object(forInfoDictionaryKey: "CFBundleShortVersionString") as? String ?? "1.0"
        return ["ok": true, "state": state, "version": version, "biometrics": vault.canUseBiometrics]
    }

    private func lookup(_ msg: [String: Any]) -> VaultItem? {
        guard let s = msg["itemId"] as? String, let id = UUID(uuidString: s) else { return nil }
        return vault.item(id)
    }

    private func codeSummary(_ item: VaultItem) -> [String: Any]? {
        guard let cfg = TOTPConfig.parse(item.totpSecret) else { return nil }
        return ["id": item.id.uuidString, "title": item.title, "username": item.username, "kind": item.kind.rawValue,
                "code": cfg.code(), "remaining": cfg.secondsRemaining(), "period": cfg.period]
    }

    private func summary(_ item: VaultItem) -> [String: Any] {
        ["id": item.id.uuidString, "title": item.title, "username": item.username,
         "url": item.urls.first ?? "", "hasTotp": item.hasTOTP, "favorite": item.favorite]
    }

    private func fail(_ code: String) -> [String: Any] { ["ok": false, "error": code] }
}

/// Writes the native-messaging manifest for every installed Chromium browser, so the extension
/// can reach `copia-bridge`. Idempotent; re-run at every launch so a moved app keeps working.
enum NativeHostInstaller {
    struct Browser: Identifiable {
        let name: String
        let supportDir: String   // relative to ~/Library/Application Support
        var id: String { name }
        var root: URL {
            FileManager.default.homeDirectoryForCurrentUser
                .appendingPathComponent("Library/Application Support").appendingPathComponent(supportDir)
        }
        var manifestURL: URL {
            root.appendingPathComponent("NativeMessagingHosts").appendingPathComponent(AppPaths.bridgeHostName + ".json")
        }
        var isInstalled: Bool { FileManager.default.fileExists(atPath: root.path) }
        var isConnected: Bool { FileManager.default.fileExists(atPath: manifestURL.path) }
    }

    static let browsers: [Browser] = [
        Browser(name: "Google Chrome", supportDir: "Google/Chrome"),
        Browser(name: "Chrome Beta", supportDir: "Google/Chrome Beta"),
        Browser(name: "Chrome Canary", supportDir: "Google/Chrome Canary"),
        Browser(name: "Chromium", supportDir: "Chromium"),
        Browser(name: "Brave", supportDir: "BraveSoftware/Brave-Browser"),
        Browser(name: "Microsoft Edge", supportDir: "Microsoft Edge"),
        Browser(name: "Vivaldi", supportDir: "Vivaldi"),
        Browser(name: "Arc", supportDir: "Arc/User Data")
    ]

    @discardableResult
    static func installAll() -> [String] {
        let manifest: [String: Any] = [
            "name": AppPaths.bridgeHostName,
            "description": "Copia — local password vault bridge",
            "path": AppPaths.bridgeExecutable.path,
            "type": "stdio",
            "allowed_origins": ["chrome-extension://\(AppPaths.chromeExtensionID)/"]
        ]
        guard let data = try? JSONSerialization.data(withJSONObject: manifest, options: [.prettyPrinted, .withoutEscapingSlashes]) else { return [] }
        var done: [String] = []
        for b in browsers where b.isInstalled {
            let dir = b.manifestURL.deletingLastPathComponent()
            try? FileManager.default.createDirectory(at: dir, withIntermediateDirectories: true)
            if (try? data.write(to: b.manifestURL, options: .atomic)) != nil { done.append(b.name) }
        }
        return done
    }

    static func uninstallAll() {
        for b in browsers { try? FileManager.default.removeItem(at: b.manifestURL) }
    }

    /// Copies the bundled extension to Application Support (a stable path for "Load unpacked").
    @discardableResult
    static func exportExtension() -> URL? {
        guard let src = AppPaths.bundledExtensionFolder else { return nil }
        let dst = AppPaths.root.appendingPathComponent("ChromeExtension", isDirectory: true)
        let fm = FileManager.default
        try? fm.removeItem(at: dst)
        do { try fm.copyItem(at: src, to: dst) } catch { return nil }
        return dst
    }

    static var exportedExtensionFolder: URL { AppPaths.root.appendingPathComponent("ChromeExtension", isDirectory: true) }
}
