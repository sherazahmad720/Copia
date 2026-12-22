import AppKit
import Observation

enum MainSection: String, CaseIterable, Identifiable {
    case clipboard, snippets, vault, settings
    var id: String { rawValue }
    var label: String {
        switch self {
        case .clipboard: return "Clipboard"
        case .snippets: return "Snippets"
        case .vault: return "Vault"
        case .settings: return "Settings"
        }
    }
    var symbol: String {
        switch self {
        case .clipboard: return "clipboard"
        case .snippets: return "character.cursor.ibeam"
        case .vault: return "lock.shield"
        case .settings: return "gearshape"
        }
    }
}

/// Owns every service and the cross-cutting actions UI pieces share.
@MainActor
@Observable
final class AppEnvironment {
    static var shared: AppEnvironment!

    let settings: SettingsStore
    let theme: ThemeController
    let permissions: PermissionMonitor
    let clipboard: ClipboardStore
    let monitor: ClipboardMonitor
    let paste: PasteService
    let snippets: SnippetStore
    let engine: SnippetEngine
    let vault: VaultStore
    let backup: BackupService
    let bridge: BridgeHandler

    // Navigation state for the main window
    var section: MainSection = .clipboard
    var selectedClipID: UUID?
    var selectedSnippetID: UUID?
    var snippetDraft: Snippet?
    var selectedVaultID: UUID?
    var vaultDraft: VaultItem?
    var settingsTab: SettingsTab = .general
    var showOnboarding = false
    var showVaultImport = false
    var vaultImportTab = 0
    var showQRBackup = false
    var vaultShowAllForDraft = false
    var pendingRestore: CopiaBackup?
    var vaultTagFilter: String?
    var showQRRestore = false
    /// Bumped by ⌘F; the visible screen moves the cursor to its search field.
    var searchToken = 0

    @ObservationIgnored private var bridgeServer: BridgeServer?
    @ObservationIgnored lazy var quickPanel = QuickPanelController(env: self)
    @ObservationIgnored lazy var mainWindow = MainWindowController(env: self)
    @ObservationIgnored var statusBar: StatusBarController?

    init() {
        settings = SettingsStore()
        theme = ThemeController(id: settings.value.theme)
        permissions = PermissionMonitor()
        clipboard = ClipboardStore()
        monitor = ClipboardMonitor(store: clipboard, settings: settings)
        paste = PasteService()
        snippets = SnippetStore()
        engine = SnippetEngine(store: snippets, settings: settings, paste: paste)
        vault = VaultStore(settings: settings)
        backup = BackupService(settings: settings, clipboard: clipboard, snippets: snippets, vault: vault)
        bridge = BridgeHandler(vault: vault, paste: paste, settings: settings)
    }

    // MARK: Lifecycle

    func start() {
        let s = settings
        clipboard.limitProvider = { s.value.historyLimit }
        clipboard.pinnedOnTopProvider = { s.value.pinnedOnTop }
        clipboard.applyLimit()
        paste.onInternalWrite = { [weak self] in self?.monitor.skipCurrentChange() }
        Toast.shared.themeProvider = { [weak self] in self?.theme.theme ?? .day }
        engine.panel.themeProvider = { [weak self] in self?.theme.theme ?? .day }
        engine.resolveContent = { [weak self] snippet, done in self?.resolveSnippet(snippet, done: done) }
        bridge.showUnlockUI = { [weak self] in self?.quickPanel.show(mode: .vault) }
        vault.onLockChange = { [weak self] locked in
            if locked { self?.vaultDraft = nil }
            self?.statusBar?.refresh()
            if !locked { DispatchQueue.main.asyncAfter(deadline: .now() + 0.4) { self?.offerQuickUnlock() } }
        }
        permissions.onGranted = { [weak self] in
            self?.engine.start()
            self?.statusBar?.refresh()
        }
        settings.onChange = { [weak self] old, new in self?.settingsChanged(old, new) }

        vault.autoUnlockIfKept()
        vault.resumeAfterQuickRestart()
        monitor.start()
        engine.start()
        applyHotkeys()
        applyDockPolicy()
        statusBar = StatusBarController(env: self)

        let server = BridgeServer(path: AppPaths.socketPath) { [weak self] msg in
            guard let self else { return ["ok": false, "error": "shutting_down"] }
            return await self.bridge.handle(msg)
        }
        server.start()
        bridgeServer = server
        if settings.value.browserIntegrationEnabled {
            NativeHostInstaller.installAll()
            NativeHostInstaller.exportExtension()
        }
        backup.startSchedule()

        if !settings.value.onboardingDone {
            showOnboarding = true
            openMain(.clipboard)
        } else if let show = ProcessInfo.processInfo.environment["COPIA_SHOW"], let sec = MainSection(rawValue: show) {
            openMain(sec)   // used by scripts/screenshots
        }
    }

    func willTerminate() {
        if settings.value.clearUnpinnedOnQuit { clipboard.clear(keepPinned: true) }
        clipboard.flush()
        snippets.flush()
        settings.flush()
        vault.rememberForQuickRestart()
        vault.lock()
        bridgeServer?.stop()
        engine.stop()
    }

    private func settingsChanged(_ old: AppSettings, _ new: AppSettings) {
        if old.theme != new.theme { theme.set(new.theme) }
        if old.hotkeyClipboard != new.hotkeyClipboard || old.hotkeyVault != new.hotkeyVault
            || old.hotkeySnippets != new.hotkeySnippets || old.hotkeyCodes != new.hotkeyCodes { applyHotkeys() }
        if old.historyLimit != new.historyLimit || old.pinnedOnTop != new.pinnedOnTop { clipboard.applyLimit() }
        if old.snippetsEnabled != new.snippetsEnabled { new.snippetsEnabled ? engine.start() : engine.stop() }
        if old.snippetTrigger != new.snippetTrigger { engine.cancel(resetBuffer: true) }
        if old.showInDock != new.showInDock { applyDockPolicy() }
        if old.browserIntegrationEnabled != new.browserIntegrationEnabled {
            if new.browserIntegrationEnabled { NativeHostInstaller.installAll() } else { NativeHostInstaller.uninstallAll() }
        }
        if old.touchIDEnabled != new.touchIDEnabled || old.keepVaultUnlocked != new.keepVaultUnlocked {
            if new.touchIDEnabled || new.keepVaultUnlocked { _ = vault.storeKeyForQuickAccess() } else { _ = vault.setTouchID(false) }
        }
    }

    func applyHotkeys() {
        let s = settings.value
        let hk = HotkeyCenter.shared
        hk.register(.clipboard, combo: s.hotkeyClipboard.active) { [weak self] in self?.quickPanel.toggle(mode: .clipboard) }
        hk.register(.vault, combo: s.hotkeyVault.active) { [weak self] in self?.quickPanel.toggle(mode: .vault) }
        hk.register(.snippets, combo: s.hotkeySnippets.active) { [weak self] in self?.quickPanel.toggle(mode: .snippets) }
        hk.register(.codes, combo: s.hotkeyCodes.active) { [weak self] in self?.quickPanel.toggle(mode: .codes) }
    }

    func applyDockPolicy() {
        let visible = mainWindow.isVisible
        NSApp.setActivationPolicy(settings.value.showInDock || visible ? .regular : .accessory)
    }

    /// After the first password unlock, offer the faster ways in — once.
    private func offerQuickUnlock() {
        let s = settings.value
        guard vault.isUnlocked, !s.quickUnlockOffered, !s.touchIDEnabled, !s.keepVaultUnlocked, BiometricKeyStore.isAvailable else { return }
        settings.value.quickUnlockOffered = true
        NSApp.activate(ignoringOtherApps: true)
        let alert = NSAlert()
        alert.messageText = "Unlock faster next time?"
        alert.informativeText = "Quick Unlock opens your vault with \(BiometricKeyStore.hasBiometrics ? "Touch ID, your Apple Watch" : "your Apple Watch") or your Mac login password — like a passkey — instead of typing the master password.\n\nOr keep the vault unlocked whenever you're logged in to this Mac."
        alert.addButton(withTitle: "Use Quick Unlock")
        alert.addButton(withTitle: "Keep vault unlocked")
        alert.addButton(withTitle: "Not now")
        switch alert.runModal() {
        case .alertFirstButtonReturn:
            settings.value.touchIDEnabled = true
            settings.value.requirePasswordOnLaunch = false
            Toast.shared.show("Quick Unlock is on", icon: "touchid")
        case .alertSecondButtonReturn:
            settings.value.keepVaultUnlocked = true
            Toast.shared.show("Vault stays unlocked while you're logged in", icon: "lock.open.fill")
        default:
            break
        }
    }

    // MARK: Navigation

    func openMain(_ section: MainSection? = nil) {
        if let section { self.section = section }
        mainWindow.show()
        applyDockPolicy()
    }

    func openSettings(_ tab: SettingsTab = .general) {
        settingsTab = tab
        openMain(.settings)
    }

    // MARK: Clipboard actions

    /// Deletes clips; ⌘Z in the panel or the main window brings them back for a minute.
    func deleteClips(_ ids: Set<UUID>) {
        clipboard.deleteWithUndo(ids)
        let undo = mainWindow.undoManager
        undo.removeAllActions(withTarget: clipboard)
        undo.registerUndo(withTarget: clipboard) { [weak self] _ in self?.undoDeleteClips() }
        undo.setActionName("Delete")
        if !quickPanel.isVisible { Toast.shared.show("Deleted — ⌘Z to undo", icon: "trash") }
    }

    func undoDeleteClips() {
        mainWindow.undoManager.removeAllActions(withTarget: clipboard)
        if let id = clipboard.undoDelete() { selectedClipID = id }
    }

    func copy(_ item: ClipItem, plain: Bool = false) {
        paste.write(item, plainText: plain)
        clipboard.markUsed(item.id)
    }

    /// From the quick panel: put on the pasteboard and paste into the previous app.
    func pasteFromPanel(_ item: ClipItem, plain: Bool) {
        let direct = settings.value.pasteDirectly
        let pasted = paste.paste(item, plainText: plain, direct: direct)
        clipboard.markUsed(item.id)
        if direct && !pasted { Toast.shared.show("Copied — press ⌘V (grant Accessibility to paste automatically)", icon: "doc.on.doc.fill", duration: 2.4) }
        else if !direct { Toast.shared.show("Copied") }
    }

    func pasteText(_ text: String) {
        if settings.value.pasteDirectly, paste.canPostEvents {
            paste.writeText(text)
            DispatchQueue.main.asyncAfter(deadline: .now() + 0.08) { self.paste.postPaste() }
        } else {
            paste.writeText(text)
            Toast.shared.show("Copied")
        }
    }

    func saveAsSnippet(_ item: ClipItem) {
        var s = Snippet(keyword: "", title: String(item.displayTitle.prefix(40)), content: item.text ?? "")
        s.folder = ""
        snippetDraft = s
        selectedSnippetID = nil
        openMain(.snippets)
    }

    /// Turns a vault field into a snippet typed anywhere with the trigger (e.g. ///github-pw).
    /// The snippet is *linked*: it stores no copy and always types the field's current value from the vault.
    func saveVaultFieldAsSnippet(_ item: VaultItem, field: String) {
        guard let value = item.value(forField: field), !value.isEmpty else { return }
        let label = item.label(forField: field)
        let keyword = Snippet.suggestedKeyword(title: item.title, field: label) { snippets.isKeywordTaken($0, except: nil) }
        var s = Snippet(keyword: keyword, title: "\(item.title) · \(label)", content: "", folder: "Vault")
        s.vaultLink = VaultLink(itemID: item.id, field: field)
        snippetDraft = s
        selectedSnippetID = nil
        openMain(.snippets)
    }

    func moveToVault(_ item: ClipItem) {
        var v = VaultItem(kind: .note, title: String(item.displayTitle.prefix(40)))
        v.notes = item.text ?? ""
        vaultDraft = v
        selectedVaultID = nil
        openMain(.vault)
    }

    func recognizeText(_ item: ClipItem) {
        guard let name = item.imageFile, let img = ImageStore.image(name) else { return }
        Task {
            if let text = await VisionService.recognizeText(in: img) {
                var new = ClipItem(kind: .text, text: text, hash: ClipItem.hash(of: text))
                new.sourceAppName = "Text from image"
                new.sourceBundleID = AppPaths.bundleID
                clipboard.insert(new)
                paste.writeText(text)
                Toast.shared.show("Text extracted and copied", icon: "text.viewfinder")
            } else {
                Toast.shared.show("No text found in image", icon: "exclamationmark.triangle.fill")
            }
        }
    }

    // MARK: Vault actions

    func copySecret(_ value: String, label: String) {
        guard !value.isEmpty else { return }
        let secs = settings.value.clipboardClearSeconds
        paste.copySecret(value, clearAfter: secs)
        vault.touch()
        Toast.shared.show(secs > 0 ? "\(label) copied · clears in \(secs)s" : "\(label) copied", icon: "key.fill")
    }

    /// Content for a snippet: plain, protected (sealed) or linked (read live from the vault).
    /// Unlocks with Touch ID when it can; shows a toast and returns nil when it can't.
    func resolveSnippet(_ snippet: Snippet, done: @escaping (String?) -> Void) {
        guard snippet.needsVault else { done(snippet.content); return }
        if vault.isUnlocked { done(vaultContent(of: snippet)); return }
        if vault.canUseBiometrics {
            Task {
                if await vault.unlockWithBiometrics() { done(vaultContent(of: snippet)) } else {
                    Toast.shared.show("Unlock the vault to use this snippet", icon: "lock.fill")
                    done(nil)
                }
            }
            return
        }
        Toast.shared.show("Unlock the vault to use this snippet", icon: "lock.fill")
        done(nil)
        quickPanel.show(mode: .vault)
    }

    private func vaultContent(of snippet: Snippet) -> String? {
        if let link = snippet.vaultLink {
            guard let item = vault.items.first(where: { $0.id == link.itemID }) else {
                Toast.shared.show("The vault item this snippet links to was deleted", icon: "exclamationmark.triangle.fill")
                return nil
            }
            guard let value = item.value(forField: link.field), !value.isEmpty else {
                Toast.shared.show("“\(item.title)” has no \(item.label(forField: link.field).lowercased()) now", icon: "exclamationmark.triangle.fill")
                return nil
            }
            vault.markUsed(item.id)
            return value
        }
        guard let sealed = snippet.sealedContent, let plain = vault.openString(sealed) else {
            Toast.shared.show("Couldn't open this protected snippet", icon: "exclamationmark.triangle.fill")
            return nil
        }
        return plain
    }

    /// "GitHub · Password" for a linked snippet (needs the vault unlocked; item names are encrypted).
    func linkDescription(_ link: VaultLink) -> String? {
        guard vault.isUnlocked else { return nil }
        guard let item = vault.items.first(where: { $0.id == link.itemID }) else { return "Deleted vault item" }
        return "\(item.title) · \(item.label(forField: link.field))"
    }
}
