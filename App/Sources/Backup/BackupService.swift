import AppKit
import Observation

/// Plain-JSON backups. Combined = one file; separate = one file per section in a dated folder.
/// The vault section is always the encrypted vault file — backups never contain plaintext secrets
/// unless the user explicitly exports a decrypted copy.
struct CopiaBackup: Codable {
    var format = "copia-backup"
    var version = 1
    var createdAt = Date()
    var appVersion: String?
    var settings: AppSettings?
    var clipboard: [ClipItem]?
    var images: [String: String]?   // file name → base64 PNG
    var snippets: [Snippet]?
    var vault: VaultFile?

    var sections: [String] {
        var s: [String] = []
        if clipboard != nil { s.append("Clipboard (\(clipboard!.count))") }
        if snippets != nil { s.append("Snippets (\(snippets!.count))") }
        if vault != nil { s.append("Vault (encrypted)") }
        if settings != nil { s.append("Settings") }
        return s
    }
}

/// Decrypted vault export for moving to another password manager.
struct PlainVaultExport: Codable {
    var format = "copia-vault-plain"
    var version = 1
    var exportedAt = Date()
    var warning = "This file contains unencrypted passwords. Delete it after use."
    var items: [VaultItem]
}

@MainActor
@Observable
final class BackupService {
    private(set) var lastError: String?
    private(set) var isRunning = false

    @ObservationIgnored private let settings: SettingsStore
    @ObservationIgnored private let clipboard: ClipboardStore
    @ObservationIgnored private let snippets: SnippetStore
    @ObservationIgnored private let vault: VaultStore
    @ObservationIgnored private var timer: Timer?

    init(settings: SettingsStore, clipboard: ClipboardStore, snippets: SnippetStore, vault: VaultStore) {
        self.settings = settings
        self.clipboard = clipboard
        self.snippets = snippets
        self.vault = vault
    }

    func startSchedule() {
        timer?.invalidate()
        timer = Timer.scheduledTimer(withTimeInterval: 3600, repeats: true) { [weak self] _ in
            Task { @MainActor in self?.runIfDue() }
        }
        DispatchQueue.main.asyncAfter(deadline: .now() + 20) { self.runIfDue() }
    }

    func runIfDue() {
        let s = settings.value
        guard s.autoBackupEnabled else { return }
        if let last = s.lastBackupAt, Date().timeIntervalSince(last) < s.backupFrequency.interval { return }
        _ = try? runBackup()
    }

    private var stamp: String {
        let f = DateFormatter()
        f.dateFormat = "yyyy-MM-dd_HHmm"
        return f.string(from: Date())
    }

    private func snapshot(includeImages: Bool) -> CopiaBackup {
        clipboard.flush(); snippets.flush(); settings.flush()
        var b = CopiaBackup()
        b.appVersion = Bundle.main.object(forInfoDictionaryKey: "CFBundleShortVersionString") as? String
        b.settings = settings.value
        b.clipboard = clipboard.items.filter { !$0.isSensitive }
        b.snippets = snippets.snippets
        b.vault = vault.currentFile
        if includeImages {
            var imgs: [String: String] = [:]
            for item in b.clipboard ?? [] {
                if let name = item.imageFile, let data = ImageStore.data(name) { imgs[name] = data.base64EncodedString() }
            }
            b.images = imgs
        }
        return b
    }

    /// Writes a backup into the configured folder and prunes old ones. Returns the written URL.
    @discardableResult
    func runBackup(to folderOverride: URL? = nil, mode modeOverride: BackupMode? = nil) throws -> URL {
        isRunning = true
        defer { isRunning = false }
        let s = settings.value
        let folder = folderOverride ?? s.backupFolder
        let mode = modeOverride ?? s.backupMode
        AppPaths.ensureDirectory(folder)
        let full = snapshot(includeImages: s.includeImagesInBackup)
        let url: URL
        do {
            switch mode {
            case .combined:
                url = folder.appendingPathComponent("copia-backup-\(stamp).json")
                try JSONIO.write(full, to: url, pretty: true)
            case .separate:
                url = folder.appendingPathComponent("copia-backup-\(stamp)", isDirectory: true)
                AppPaths.ensureDirectory(url)
                var c = CopiaBackup(); c.appVersion = full.appVersion; c.clipboard = full.clipboard; c.images = full.images
                var sn = CopiaBackup(); sn.appVersion = full.appVersion; sn.snippets = full.snippets
                var st = CopiaBackup(); st.appVersion = full.appVersion; st.settings = full.settings
                try JSONIO.write(c, to: url.appendingPathComponent("clipboard.json"), pretty: true)
                try JSONIO.write(sn, to: url.appendingPathComponent("snippets.json"), pretty: true)
                try JSONIO.write(st, to: url.appendingPathComponent("settings.json"), pretty: true)
                if let v = full.vault {
                    var vb = CopiaBackup(); vb.appVersion = full.appVersion; vb.vault = v
                    try JSONIO.write(vb, to: url.appendingPathComponent("vault.json"), pretty: true)
                }
            }
            if s.qrBackupEnabled {
                // QR copy next to the JSON (inside the folder in "separate" mode).
                let qrURL = mode == .combined
                    ? folder.appendingPathComponent("copia-backup-\(stamp)-qr.pdf")
                    : url.appendingPathComponent("qr-backup.pdf")
                let payloads = try QRBackup.payloads(for: full)
                let note = "\(payloads.count) codes · created \(Date().formatted(date: .abbreviated, time: .shortened)) · snippets, settings, pinned clips, vault (encrypted)"
                try QRBackup.writePDF(payloads, to: qrURL, subtitle: note)
            }
            lastError = nil
        } catch {
            lastError = error.localizedDescription
            throw error
        }
        if folderOverride == nil {
            settings.value.lastBackupAt = Date()
            prune(folder: folder, keep: max(1, s.backupKeepCount))
        }
        return url
    }

    private func prune(folder: URL, keep: Int) {
        let fm = FileManager.default
        guard let names = try? fm.contentsOfDirectory(atPath: folder.path) else { return }
        // Group the JSON and its QR PDF by timestamp so "keep N" means N backups, not N files.
        let backups = names.filter { $0.hasPrefix("copia-backup-") }
        let stampOf: (String) -> String = { String($0.dropFirst("copia-backup-".count).prefix(15)) }   // yyyy-MM-dd_HHmm
        let stamps = Array(Set(backups.map(stampOf))).sorted(by: >)
        let keepStamps = Set(stamps.prefix(keep))
        for name in backups where !keepStamps.contains(stampOf(name)) {
            try? fm.removeItem(at: folder.appendingPathComponent(name))
        }
    }

    // MARK: Restore

    func read(_ url: URL) throws -> CopiaBackup {
        let data = try Data(contentsOf: url)
        if let raw = try? JSONSerialization.jsonObject(with: data) as? [String: Any], raw["format"] as? String == "copia-vault" {
            var b = CopiaBackup()
            b.vault = try JSONIO.decoder.decode(VaultFile.self, from: data)
            return b
        }
        let b = try JSONIO.decoder.decode(CopiaBackup.self, from: data)
        guard b.format == "copia-backup" else { throw CocoaError(.fileReadCorruptFile) }
        return b
    }

    struct RestoreOptions {
        var clipboard = true
        var snippets = true
        var settings = false
        var vault = true
        var replace = false
        var vaultPassword = ""
    }

    /// Applies a backup. Vault merge needs the backup's master password and an unlocked vault.
    func restore(_ b: CopiaBackup, options o: RestoreOptions) async throws -> String {
        var done: [String] = []
        if o.clipboard, let items = b.clipboard {
            for (name, b64) in b.images ?? [:] {
                if let d = Data(base64Encoded: b64) { try? JSONIO.writeData(d, to: ImageStore.url(name)) }
            }
            let usable = items.filter { $0.kind != .image || ($0.imageFile.map { FileManager.default.fileExists(atPath: ImageStore.url($0).path) } ?? false) }
            clipboard.importItems(usable, replace: o.replace)
            done.append("\(usable.count) clipboard items")
        }
        if o.snippets, let s = b.snippets {
            snippets.importSnippets(s, replace: o.replace)
            done.append("\(s.count) snippets")
        }
        if o.settings, var s = b.settings {
            s.lastBackupAt = settings.value.lastBackupAt
            s.onboardingDone = true
            settings.value = s
            done.append("settings")
        }
        if o.vault, let v = b.vault {
            if o.replace || vault.state == .missing {
                try vault.replaceFile(with: v)
                done.append("vault (unlock it with the backup's master password)")
            } else {
                guard vault.isUnlocked else { throw RestoreError.vaultLocked }
                let items = try await vault.decryptExternal(v, password: o.vaultPassword)
                let n = vault.importItems(items, replace: false)
                done.append("\(n) vault items")
            }
        }
        return done.isEmpty ? "Nothing to restore." : "Restored " + done.joined(separator: ", ") + "."
    }

    enum RestoreError: LocalizedError {
        case vaultLocked
        var errorDescription: String? { "Unlock your vault first to merge vault items." }
    }

    // MARK: Plain vault export

    func exportPlainVault(to url: URL) throws {
        try JSONIO.write(PlainVaultExport(items: vault.items), to: url, pretty: true)
    }

    func importPlainVault(_ url: URL) throws -> [VaultItem] {
        let data = try Data(contentsOf: url)
        if let export = try? JSONIO.decoder.decode(PlainVaultExport.self, from: data) { return export.items }
        if let text = String(data: data, encoding: .utf8) { return CSVImporter.importLogins(from: text) }
        return []
    }
}
