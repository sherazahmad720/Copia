import AppKit
import SwiftUI
import Carbon.HIToolbox
import Observation

/// Key-capable panel that never activates Copia, so the app you were typing in stays frontmost
/// and receives the paste.
final class QuickPanelWindow: NSPanel {
    override var canBecomeKey: Bool { true }
    override var canBecomeMain: Bool { false }
}

struct PanelAction: Identifiable {
    let id = UUID()
    let title: String
    let symbol: String
    var shortcut: String = ""
    var destructive = false
    let run: () -> Void
}

@MainActor
@Observable
final class QuickPanelModel {
    enum Mode: Int, CaseIterable, Identifiable {
        case clipboard, snippets, codes, vault
        var id: Int { rawValue }
        var label: String { ["Clipboard", "Snippets", "Codes", "Vault"][rawValue] }
        var symbol: String { ["clipboard", "character.cursor.ibeam", "ellipsis.rectangle", "lock.shield"][rawValue] }
        var needsVault: Bool { self == .codes || self == .vault }
    }

    var mode: Mode = .clipboard { didSet { if mode != oldValue { selected = 0; query = ""; showActions = false } } }
    var query = "" { didSet { if query != oldValue { selected = 0 } } }
    var filter: ClipFilter = .all { didSet { selected = 0 } }
    var selected = 0
    var showActions = false { didSet { if showActions != oldValue { actionQuery = ""; actionSelected = 0 } } }
    /// Typing while the ⌘K menu is open filters it.
    var actionQuery = "" { didSet { actionSelected = 0 } }
    var actionSelected = 0
    var focusToken = 0
    var unlockPassword = ""
    var unlockError: String?
    var showPreview = true

    @ObservationIgnored unowned let env: AppEnvironment

    init(env: AppEnvironment) { self.env = env }

    var clipResults: [ClipItem] {
        _ = env.clipboard.revision
        return env.clipboard.filtered(query: query, filter: filter)
    }

    var snippetResults: [Snippet] { env.snippets.search(query, limit: 200) }

    var codeResults: [VaultItem] {
        _ = env.vault.revision
        guard env.vault.isUnlocked else { return [] }
        let q = query.trimmingCharacters(in: .whitespaces)
        return env.vault.items.filter { $0.hasTOTP && $0.matches(q) }.sorted { a, b in
            if a.favorite != b.favorite { return a.favorite }
            return (a.lastUsedAt ?? .distantPast) > (b.lastUsedAt ?? .distantPast)
        }
    }

    var vaultResults: [VaultItem] {
        _ = env.vault.revision
        guard env.vault.isUnlocked else { return [] }
        let q = query.trimmingCharacters(in: .whitespaces)
        let items = env.vault.items.filter { $0.matches(q) }
        return items.sorted { a, b in
            if a.favorite != b.favorite { return a.favorite }
            return (a.lastUsedAt ?? a.updatedAt) > (b.lastUsedAt ?? b.updatedAt)
        }
    }

    var count: Int {
        switch mode {
        case .clipboard: return clipResults.count
        case .snippets: return snippetResults.count
        case .codes: return codeResults.count
        case .vault: return vaultResults.count
        }
    }

    var selectedCode: VaultItem? { let r = codeResults; return r.indices.contains(selected) ? r[selected] : nil }

    var selectedClip: ClipItem? { let r = clipResults; return r.indices.contains(selected) ? r[selected] : nil }
    var selectedSnippet: Snippet? { let r = snippetResults; return r.indices.contains(selected) ? r[selected] : nil }
    var selectedVault: VaultItem? { let r = vaultResults; return r.indices.contains(selected) ? r[selected] : nil }

    func move(_ delta: Int) {
        if showActions {
            let n = visibleActions.count
            guard n > 0 else { return }
            actionSelected = (actionSelected + delta + n) % n
            return
        }
        let n = count
        guard n > 0 else { return }
        selected = min(max(0, selected + delta), n - 1)
    }

    var filters: [ClipFilter] {
        let used = env.clipboard.usedFilters(maxTags: 6)
        return used.contains(filter) ? used : used + [filter]
    }

    /// ← → with nothing typed: next or previous filter.
    func moveFilter(_ delta: Int) {
        let f = filters
        guard f.count > 1 else { return }
        let i = f.firstIndex(of: filter) ?? 0
        filter = f[(i + delta + f.count) % f.count]
    }

    var visibleActions: [PanelAction] {
        actions.filter { SearchQuery.matches(actionQuery, tags: [], fields: [$0.title]) }
    }

    // MARK: Actions (⌘K)

    var actions: [PanelAction] {
        let c = env.quickPanel
        switch mode {
        case .clipboard:
            guard let item = selectedClip else { return [] }
            var a: [PanelAction] = [
                PanelAction(title: "Paste", symbol: "clipboard", shortcut: "↩") { c.pasteClip(item, plain: false) },
                PanelAction(title: "Copy to clipboard", symbol: "doc.on.doc", shortcut: "⌘C") { c.copyClip(item) },
                PanelAction(title: item.isPinned ? "Unpin" : "Pin", symbol: item.isPinned ? "pin.slash" : "pin", shortcut: "⌘P") {
                    self.env.clipboard.togglePin(item.id)
                }
            ]
            if item.kind == .text || item.kind == .link || item.kind == .color {
                a.insert(PanelAction(title: "Paste as plain text", symbol: "textformat", shortcut: "⇧↩") { c.pasteClip(item, plain: true) }, at: 1)
                for t in TextTransform.allCases where t != .plain {
                    if let text = item.text, let out = t.apply(text), out != text {
                        a.append(PanelAction(title: "Paste as \(t.label)", symbol: t.symbol) { c.pasteText(out) })
                    }
                }
                a.append(PanelAction(title: "Save as snippet…", symbol: "character.cursor.ibeam") { c.hide(); self.env.saveAsSnippet(item) })
                a.append(PanelAction(title: "Move to vault as secure note…", symbol: "lock.doc") { c.hide(); self.env.moveToVault(item) })
            }
            if item.kind == .image {
                a.append(PanelAction(title: "Extract text (OCR)", symbol: "text.viewfinder") { c.hide(); self.env.recognizeText(item) })
            }
            if item.kind == .link, let url = item.text.flatMap({ URL(string: $0.trimmingCharacters(in: .whitespacesAndNewlines)) }) {
                a.append(PanelAction(title: "Open link", symbol: "safari") { c.hide(); NSWorkspace.shared.open(url) })
            }
            if item.kind == .file, let first = item.fileURLs.first {
                a.append(PanelAction(title: "Reveal in Finder", symbol: "folder") { c.hide(); NSWorkspace.shared.activateFileViewerSelecting([first]) })
            }
            a.append(PanelAction(title: "Edit in Copia…", symbol: "square.and.pencil", shortcut: "⌘O") {
                c.hide(); self.env.selectedClipID = item.id; self.env.openMain(.clipboard)
            })
            a.append(PanelAction(title: "Delete", symbol: "trash", shortcut: "⌘⌫", destructive: true) { c.deleteSelected() })
            return a
        case .snippets:
            guard let s = selectedSnippet else { return [] }
            return [
                PanelAction(title: "Insert", symbol: "text.insert", shortcut: "↩") { c.insertSnippet(s) },
                PanelAction(title: "Copy to clipboard", symbol: "doc.on.doc", shortcut: "⌘C") { c.copySnippet(s) },
                PanelAction(title: "Edit in Copia…", symbol: "square.and.pencil", shortcut: "⌘O") {
                    c.hide(); self.env.selectedSnippetID = s.id; self.env.openMain(.snippets)
                }
            ]
        case .codes:
            guard let v = selectedCode else { return [] }
            return [
                PanelAction(title: "Type code into app", symbol: "keyboard", shortcut: "↩") { c.typeCode(v) },
                PanelAction(title: "Copy code", symbol: "doc.on.doc", shortcut: "⌘C") { c.vaultCopyTOTP(v) },
                PanelAction(title: "Open in Copia…", symbol: "square.and.pencil", shortcut: "⌘O") {
                    c.hide(); self.env.selectedVaultID = v.id; self.env.openMain(.vault)
                }
            ]
        case .vault:
            guard let v = selectedVault else { return [] }
            var a: [PanelAction] = []
            if v.kind == .login {
                a.append(PanelAction(title: "Copy password", symbol: "key", shortcut: "↩") { c.vaultPrimary(v) })
                a.append(PanelAction(title: "Copy username", symbol: "person", shortcut: "⇧↩") { c.vaultCopyUsername(v) })
                if v.hasTOTP { a.append(PanelAction(title: "Copy one-time code", symbol: "ellipsis.rectangle", shortcut: "⌥↩") { c.vaultCopyTOTP(v) }) }
                a.append(PanelAction(title: "Fill username & password", symbol: "rectangle.and.pencil.and.ellipsis", shortcut: "⌃↩") { c.vaultFill(v) })
                if let u = v.urls.first, let url = URL(string: u.contains("://") ? u : "https://" + u) {
                    a.append(PanelAction(title: "Open website", symbol: "safari") { c.hide(); NSWorkspace.shared.open(url) })
                }
            } else if v.kind == .otp {
                a.append(PanelAction(title: "Type code into app", symbol: "keyboard", shortcut: "↩") { c.typeCode(v) })
                a.append(PanelAction(title: "Copy code", symbol: "doc.on.doc", shortcut: "⌥↩") { c.vaultCopyTOTP(v) })
            } else if v.kind == .card {
                a.append(PanelAction(title: "Copy card number", symbol: "creditcard", shortcut: "↩") { c.vaultPrimary(v) })
                a.append(PanelAction(title: "Copy security code", symbol: "lock") { self.env.copySecret(v.cardCVV, label: "Security code"); c.hide() })
                a.append(PanelAction(title: "Copy expiry", symbol: "calendar") { self.env.paste.writeText(v.cardExpiry); c.hide() })
            } else {
                a.append(PanelAction(title: "Copy note", symbol: "note.text", shortcut: "↩") { c.vaultPrimary(v) })
            }
            a.append(PanelAction(title: "Open in Copia…", symbol: "square.and.pencil", shortcut: "⌘O") {
                c.hide(); self.env.selectedVaultID = v.id; self.env.openMain(.vault)
            })
            return a
        }
    }
}

@MainActor
final class QuickPanelController: NSObject, NSWindowDelegate {
    private unowned let env: AppEnvironment
    let model: QuickPanelModel
    private var panel: QuickPanelWindow?
    private var monitor: Any?
    var suppressAutoHide = false

    init(env: AppEnvironment) {
        self.env = env
        self.model = QuickPanelModel(env: env)
        super.init()
    }

    var isVisible: Bool { panel?.isVisible ?? false }

    func toggle(mode: QuickPanelModel.Mode) {
        if isVisible && model.mode == mode { hide() } else { show(mode: mode) }
    }

    func show(mode: QuickPanelModel.Mode) {
        model.mode = mode
        model.query = ""
        model.selected = 0
        model.showActions = false
        model.unlockPassword = ""
        model.unlockError = nil
        model.showPreview = env.settings.value.showPreviewPane
        if mode == .clipboard { model.filter = .all }

        let panel = self.panel ?? makePanel()
        self.panel = panel
        panel.appearance = env.theme.theme.nsAppearance
        let size = NSSize(width: model.showPreview ? 800 : 500, height: 500)
        panel.setContentSize(size)
        panel.setFrameOrigin(origin(for: size))
        let fade = !panel.isVisible && !NSWorkspace.shared.accessibilityDisplayShouldReduceMotion
        panel.alphaValue = fade ? 0 : 1
        panel.makeKeyAndOrderFront(nil)
        if fade {
            NSAnimationContext.runAnimationGroup { ctx in
                ctx.duration = 0.09
                panel.animator().alphaValue = 1
            }
        }
        installMonitor()
        model.focusToken &+= 1

        if mode.needsVault, env.vault.state == .locked, env.vault.canUseBiometrics {
            unlockWithBiometrics()
        }
    }

    func hide() {
        removeMonitor()
        if let panel, env.settings.value.panelPosition == .lastPosition {
            env.settings.value.lastPanelOrigin = [Double(panel.frame.origin.x), Double(panel.frame.origin.y)]
        }
        panel?.orderOut(nil)
        model.showActions = false
    }

    func resizeForPreview() {
        guard let panel else { return }
        var f = panel.frame
        let newWidth: CGFloat = model.showPreview ? 800 : 500
        f.size.width = newWidth
        panel.setFrame(f, display: true, animate: true)
    }

    private func makePanel() -> QuickPanelWindow {
        let p = QuickPanelWindow(contentRect: NSRect(x: 0, y: 0, width: 800, height: 500),
                                 styleMask: [.borderless, .nonactivatingPanel, .fullSizeContentView],
                                 backing: .buffered, defer: true)
        p.isOpaque = false
        p.backgroundColor = .clear
        p.hasShadow = true
        p.level = .floating
        p.isMovableByWindowBackground = true
        p.hidesOnDeactivate = false
        p.collectionBehavior = [.canJoinAllSpaces, .fullScreenAuxiliary, .transient]
        p.delegate = self
        let root = QuickPanelRoot(env: env, model: model)
        p.contentView = NSHostingView(rootView: root)
        return p
    }

    private func origin(for size: NSSize) -> NSPoint {
        let screen = NSScreen.withMouse ?? NSScreen.main
        let vf = screen?.visibleFrame ?? NSRect(x: 0, y: 0, width: 1440, height: 900)
        var p: NSPoint
        switch env.settings.value.panelPosition {
        case .cursor:
            let m = NSEvent.mouseLocation
            p = NSPoint(x: m.x - 40, y: m.y - size.height + 20)
        case .center:
            p = NSPoint(x: vf.midX - size.width / 2, y: vf.midY - size.height / 2 + vf.height * 0.08)
        case .lastPosition:
            if let o = env.settings.value.lastPanelOrigin, o.count == 2 {
                p = NSPoint(x: o[0], y: o[1])
            } else {
                p = NSPoint(x: vf.midX - size.width / 2, y: vf.midY - size.height / 2)
            }
        }
        p.x = min(max(p.x, vf.minX + 8), vf.maxX - size.width - 8)
        p.y = min(max(p.y, vf.minY + 8), vf.maxY - size.height - 8)
        return p
    }

    nonisolated func windowDidResignKey(_ notification: Notification) {
        MainActor.assumeIsolated {
            if !suppressAutoHide { hide() }
        }
    }

    // MARK: Keyboard

    private func installMonitor() {
        removeMonitor()
        monitor = NSEvent.addLocalMonitorForEvents(matching: .keyDown) { [weak self] event in
            guard let self, let panel = self.panel, event.window === panel else { return event }
            return self.handle(event) ? nil : event
        }
    }

    private func removeMonitor() {
        if let monitor { NSEvent.removeMonitor(monitor) }
        monitor = nil
    }

    /// Returns true when the key was handled.
    private func handle(_ e: NSEvent) -> Bool {
        let flags = e.modifierFlags.intersection(.deviceIndependentFlagsMask)
        let cmd = flags.contains(.command), shift = flags.contains(.shift)
        let opt = flags.contains(.option), ctrl = flags.contains(.control)
        let code = Int(e.keyCode)
        let vaultLocked = model.mode.needsVault && !env.vault.isUnlocked

        switch code {
        case kVK_Escape:
            if model.showActions { model.showActions = false } else if !model.query.isEmpty { model.query = "" } else { hide() }
            return true
        case kVK_DownArrow: model.move(1); return true
        case kVK_UpArrow: model.move(-1); return true
        case kVK_LeftArrow where canStepFilter(flags): model.moveFilter(-1); return true
        case kVK_RightArrow where canStepFilter(flags): model.moveFilter(1); return true
        case kVK_PageDown: model.move(8); return true
        case kVK_PageUp: model.move(-8); return true
        case kVK_Tab where !cmd:
            let all = QuickPanelModel.Mode.allCases
            let next = (model.mode.rawValue + (shift ? -1 : 1) + all.count) % all.count
            model.mode = all[next]
            model.focusToken &+= 1
            if model.mode.needsVault, env.vault.state == .locked, env.vault.canUseBiometrics { unlockWithBiometrics() }
            return true
        case kVK_Return, kVK_ANSI_KeypadEnter:
            if vaultLocked { return false }   // the password field submits
            if model.showActions {
                let acts = model.visibleActions
                if acts.indices.contains(model.actionSelected) { acts[model.actionSelected].run() }
                model.showActions = false
                return true
            }
            primary(shift: shift, option: opt, control: ctrl, command: cmd)
            return true
        default:
            break
        }

        guard cmd, let chars = e.charactersIgnoringModifiers?.lowercased() else { return false }
        if let digit = Int(chars), (1...9).contains(digit), !vaultLocked {
            if digit - 1 < model.count {
                model.selected = digit - 1
                primary(shift: shift, option: false, control: false, command: false)
            }
            return true
        }
        switch chars {
        case "k":
            if !model.actions.isEmpty || model.showActions { model.showActions.toggle() }
            return true
        case "p":
            if model.mode == .clipboard, let item = model.selectedClip { env.clipboard.togglePin(item.id) }
            return true
        case "c":
            if (panel?.firstResponder as? NSTextView)?.selectedRange().length ?? 0 > 0 { return false }
            switch model.mode {
            case .clipboard: if let i = model.selectedClip { copyClip(i) }
            case .snippets: if let s = model.selectedSnippet { copySnippet(s) }
            case .codes: if let v = model.selectedCode { vaultCopyTOTP(v) }
            case .vault: if let v = model.selectedVault { vaultPrimary(v) }
            }
            return true
        case "o":
            model.actions.first { $0.title.hasPrefix("Edit in") || $0.title.hasPrefix("Open in") }?.run()
            if model.actions.isEmpty { hide(); env.openMain() }
            return true
        case "y":
            model.showPreview.toggle()
            env.settings.value.showPreviewPane = model.showPreview
            resizeForPreview()
            return true
        case "z" where !shift && model.query.isEmpty && !model.showActions && model.mode == .clipboard && env.clipboard.canUndoDelete:
            env.undoDeleteClips()
            if let id = env.selectedClipID, let i = model.clipResults.firstIndex(where: { $0.id == id }) { model.selected = i }
            return true
        case ",":
            hide(); env.openSettings()
            return true
        case "l":
            if model.mode == .vault { env.vault.lock() }
            return true
        default:
            break
        }
        if code == kVK_Delete || code == kVK_ForwardDelete {
            deleteSelected()
            return true
        }
        return false
    }

    /// ← → belong to the text cursor as soon as something is typed.
    private func canStepFilter(_ flags: NSEvent.ModifierFlags) -> Bool {
        model.mode == .clipboard && model.query.isEmpty && !model.showActions
            && flags.isDisjoint(with: [.command, .option, .control, .shift])
    }

    func deleteSelected() {
        guard model.mode == .clipboard, let item = model.selectedClip else { return }
        env.deleteClips([item.id])
        model.selected = min(model.selected, max(0, model.count - 1))
    }

    private func primary(shift: Bool, option: Bool, control: Bool, command: Bool) {
        switch model.mode {
        case .clipboard:
            guard let item = model.selectedClip else { return }
            pasteClip(item, plain: shift)
        case .snippets:
            guard let s = model.selectedSnippet else { return }
            insertSnippet(s)
        case .codes:
            guard let v = model.selectedCode else { return }
            if command || option { vaultCopyTOTP(v) } else { typeCode(v) }
        case .vault:
            guard let v = model.selectedVault else { return }
            if control { vaultFill(v) }
            else if option { vaultCopyTOTP(v) }
            else if shift { vaultCopyUsername(v) }
            else { vaultPrimary(v) }
        }
    }

    // MARK: Operations

    func pasteClip(_ item: ClipItem, plain: Bool) {
        hide()
        env.pasteFromPanel(item, plain: plain)
    }

    func copyClip(_ item: ClipItem) {
        env.copy(item)
        hide()
        Toast.shared.show("Copied")
    }

    func pasteText(_ text: String) {
        hide()
        env.pasteText(text)
    }

    func insertSnippet(_ s: Snippet) {
        hide()
        resolve(s) { [weak self] content in
            guard let self, let content else { return }
            let (text, offset) = s.expand(content, clipboard: NSPasteboard.general.string(forType: .string))
            DispatchQueue.main.asyncAfter(deadline: .now() + 0.05) {
                self.env.paste.insert(text, cursorOffsetFromEnd: offset)
            }
            self.env.snippets.markUsed(s.id)
        }
    }

    func copySnippet(_ s: Snippet) {
        hide()
        resolve(s) { [weak self] content in
            guard let self, let content else { return }
            let (text, _) = s.expand(content, clipboard: NSPasteboard.general.string(forType: .string))
            if s.vaultLink != nil { self.env.copySecret(text, label: "Snippet") } else {
                self.env.paste.writeText(text)
                Toast.shared.show("Snippet copied")
            }
        }
    }

    private func resolve(_ s: Snippet, done: @escaping (String?) -> Void) {
        env.resolveSnippet(s, done: done)
    }

    func vaultPrimary(_ v: VaultItem) {
        hide()
        env.vault.markUsed(v.id)
        switch v.kind {
        case .login: env.copySecret(v.password, label: "Password")
        case .otp: typeCode(v)
        case .card: env.copySecret(v.cardNumber.filter(\.isNumber), label: "Card number")
        case .note: env.copySecret(v.notes, label: "Note")
        }
    }

    func vaultCopyUsername(_ v: VaultItem) {
        hide()
        env.paste.writeText(v.username)
        Toast.shared.show("Username copied", icon: "person.fill")
    }

    func vaultCopyTOTP(_ v: VaultItem) {
        hide()
        guard let cfg = TOTPConfig.parse(v.totpSecret) else { return }
        env.copySecret(cfg.code(), label: "One-time code")
    }

    /// Types the current 2FA code into the app you were using.
    func typeCode(_ v: VaultItem) {
        hide()
        guard let cfg = TOTPConfig.parse(v.totpSecret) else { return }
        env.vault.markUsed(v.id)
        let code = cfg.code()
        if env.paste.canPostEvents {
            DispatchQueue.main.asyncAfter(deadline: .now() + 0.05) { self.env.paste.insert(code) }
            Toast.shared.show("Code \(code) entered", icon: "ellipsis.rectangle")
        } else {
            env.copySecret(code, label: "One-time code")
        }
    }

    func vaultFill(_ v: VaultItem) {
        hide()
        env.vault.markUsed(v.id)
        env.paste.fillCredentials(username: v.username, password: v.password)
    }

    func unlockWithBiometrics() {
        suppressAutoHide = true
        Task {
            let ok = await env.vault.unlockWithBiometrics()
            suppressAutoHide = false
            if ok { panel?.makeKeyAndOrderFront(nil); model.focusToken &+= 1 }
        }
    }

    func unlockWithPassword() {
        let pw = model.unlockPassword
        guard !pw.isEmpty else { return }
        Task {
            do {
                try await env.vault.unlock(password: pw)
                model.unlockPassword = ""
                model.unlockError = nil
                model.focusToken &+= 1
            } catch {
                model.unlockError = error.localizedDescription
            }
        }
    }
}
