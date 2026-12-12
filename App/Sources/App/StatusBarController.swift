import AppKit
import SwiftUI

/// Menu-bar icon: the always-available entry point.
@MainActor
final class StatusBarController: NSObject, NSMenuDelegate {
    private let item: NSStatusItem
    private unowned let env: AppEnvironment

    init(env: AppEnvironment) {
        self.env = env
        item = NSStatusBar.system.statusItem(withLength: NSStatusItem.squareLength)
        super.init()
        let menu = NSMenu()
        menu.delegate = self
        item.menu = menu
        refresh()
    }

    func refresh() {
        let symbol = env.monitor.isPaused ? "pause.circle" : "doc.on.clipboard"
        let img = NSImage(systemSymbolName: symbol, accessibilityDescription: "Copia")
        img?.isTemplate = true
        item.button?.image = img
        item.button?.toolTip = "Copia"
    }

    nonisolated func menuNeedsUpdate(_ menu: NSMenu) {
        MainActor.assumeIsolated { rebuild(menu) }
    }

    private func rebuild(_ menu: NSMenu) {
        menu.removeAllItems()
        let s = env.settings.value
        let all = env.clipboard.ordered
        let shown = Array(all.prefix(max(5, s.menuItemCount)))

        // 1. Copied items first — like Maccy. Click pastes, ⌥-click pastes plain text, ⌘1…9 while open.
        if shown.isEmpty {
            let empty = NSMenuItem(title: env.monitor.isPaused ? "Capturing is paused" : "Nothing copied yet", action: nil, keyEquivalent: "")
            empty.isEnabled = false
            menu.addItem(empty)
        } else {
            var lastWasPinned = shown.first?.isPinned ?? false
            for (i, clip) in shown.enumerated() {
                if lastWasPinned && !clip.isPinned { menu.addItem(.separator()) }
                lastWasPinned = clip.isPinned
                let key = i < 9 ? "\(i + 1)" : ""
                let main = ClosureMenuItem(title: menuTitle(clip), keyEquivalent: key) { [weak self] in
                    self?.pick(clip, plain: false)
                }
                main.keyEquivalentModifierMask = .command
                main.image = menuImage(clip)
                main.toolTip = tooltip(clip)
                if clip.isPinned { main.state = .on; main.onStateImage = NSImage(systemSymbolName: "pin.fill", accessibilityDescription: "Pinned") }
                menu.addItem(main)
                if clip.kind == .text || clip.kind == .link {
                    let alt = ClosureMenuItem(title: "Paste as plain text: " + menuTitle(clip), keyEquivalent: key) { [weak self] in
                        self?.pick(clip, plain: true)
                    }
                    alt.keyEquivalentModifierMask = [.command, .option]
                    alt.isAlternate = true
                    alt.image = main.image
                    menu.addItem(alt)
                }
            }
            if all.count > shown.count {
                let more = NSMenuItem(title: "\(all.count - shown.count) more in history…", action: nil, keyEquivalent: "")
                more.isEnabled = false
                menu.addItem(more)
            }
        }

        // 2. Everything else: one compact row of icons, so the history gets the space.
        menu.addItem(.separator())
        if !env.permissions.accessibilityGranted {
            add(menu, "Grant Accessibility (needed to paste)…", symbol: "exclamationmark.triangle") { [weak self] in self?.env.permissions.request() }
        }
        let bar = NSMenuItem()
        bar.view = MenuIconBar(menu: menu, buttons: [
            .init(symbol: "magnifyingglass", tip: "Search history (\(s.hotkeyClipboard.display))") { [weak self] in self?.env.quickPanel.show(mode: .clipboard) },
            .init(symbol: "text.badge.plus", tip: "Snippets (\(s.hotkeySnippets.display))") { [weak self] in self?.env.quickPanel.show(mode: .snippets) },
            .init(symbol: "clock.badge.checkmark", tip: "2FA codes (\(s.hotkeyCodes.display))") { [weak self] in self?.env.quickPanel.show(mode: .codes) },
            .init(symbol: env.vault.isUnlocked ? "lock.open" : "lock", tip: "Vault (\(s.hotkeyVault.display))") { [weak self] in self?.env.quickPanel.show(mode: .vault) },
            .init(symbol: env.monitor.isPaused ? "play.circle" : "pause.circle", tip: env.monitor.isPaused ? "Resume capturing" : "Pause capturing") { [weak self] in
                guard let self else { return }
                self.env.monitor.isPaused ? self.env.monitor.resume() : self.env.monitor.pause(for: nil)
                self.refresh()
            },
            .init(symbol: "trash", tip: "Clear history…") { [weak self] in self?.confirmClear() },
            .init(symbol: "macwindow", tip: "Open Copia") { [weak self] in self?.env.openMain() },
            .init(symbol: "gearshape", tip: "Settings") { [weak self] in self?.env.openSettings() },
            .init(symbol: "power", tip: "Quit Copia") { NSApp.terminate(nil) }
        ])
        menu.addItem(bar)
        // Keyboard access to the same actions (hidden behind the icon row visually)
        let quit = ClosureMenuItem(title: "Quit Copia", keyEquivalent: "q") { NSApp.terminate(nil) }
        quit.isHidden = true; quit.allowsKeyEquivalentWhenHidden = true
        menu.addItem(quit)
        let settingsItem = ClosureMenuItem(title: "Settings", keyEquivalent: ",") { [weak self] in self?.env.openSettings() }
        settingsItem.isHidden = true; settingsItem.allowsKeyEquivalentWhenHidden = true
        menu.addItem(settingsItem)
        let find = ClosureMenuItem(title: "Search", keyEquivalent: "f") { [weak self] in self?.env.quickPanel.show(mode: .clipboard) }
        find.isHidden = true; find.allowsKeyEquivalentWhenHidden = true
        menu.addItem(find)
    }

    private func pick(_ clip: ClipItem, plain: Bool) {
        // The menu closes first; the app you were in is still frontmost, so the paste lands there.
        DispatchQueue.main.asyncAfter(deadline: .now() + 0.05) { [weak self] in
            self?.env.pasteFromPanel(clip, plain: plain)
        }
    }

    private func menuTitle(_ clip: ClipItem) -> String {
        let t = clip.displayTitle
        return t.count > 60 ? String(t.prefix(57)) + "…" : t
    }

    private func tooltip(_ clip: ClipItem) -> String {
        var parts: [String] = []
        if let text = clip.text, clip.kind != .image { parts.append(String(text.prefix(600))) }
        var meta: [String] = []
        if let app = clip.sourceAppName { meta.append(app) }
        meta.append(clip.copiedAt.formatted(date: .abbreviated, time: .shortened))
        parts.append(meta.joined(separator: " · "))
        return parts.joined(separator: "\n\n")
    }

    private func menuImage(_ clip: ClipItem) -> NSImage? {
        switch clip.kind {
        case .image:
            guard let name = clip.imageFile, let thumb = ImageStore.thumbnail(name) else { return nil }
            let maxH: CGFloat = 36, maxW: CGFloat = 72
            let ratio = thumb.size.width / max(thumb.size.height, 1)
            var size = NSSize(width: maxH * ratio, height: maxH)
            if size.width > maxW { size = NSSize(width: maxW, height: maxW / ratio) }
            let img = NSImage(size: size, flipped: false) { rect in
                NSBezierPath(roundedRect: rect, xRadius: 4, yRadius: 4).addClip()
                thumb.draw(in: rect)
                return true
            }
            return img
        case .color:
            let hex = (clip.text ?? "").trimmingCharacters(in: .whitespacesAndNewlines)
            let color = NSColor(Color(hexString: hex) ?? .gray)
            return NSImage(size: NSSize(width: 16, height: 16), flipped: false) { rect in
                color.setFill()
                NSBezierPath(roundedRect: rect.insetBy(dx: 1, dy: 1), xRadius: 4, yRadius: 4).fill()
                return true
            }
        case .file:
            guard let url = clip.fileURLs.first else { return nil }
            let icon = NSWorkspace.shared.icon(forFile: url.path)
            icon.size = NSSize(width: 16, height: 16)
            return icon
        default:
            if let icon = AppIconCache.icon(for: clip.sourceBundleID)?.copy() as? NSImage {
                icon.size = NSSize(width: 16, height: 16)
                return icon
            }
            return NSImage(systemSymbolName: clip.kind.symbol, accessibilityDescription: nil)
        }
    }

    private func confirmClear() {
        NSApp.activate(ignoringOtherApps: true)
        let alert = NSAlert()
        alert.messageText = "Clear clipboard history?"
        alert.informativeText = "Pinned items are kept. This can't be undone."
        alert.addButton(withTitle: "Clear")
        alert.addButton(withTitle: "Cancel")
        if alert.runModal() == .alertFirstButtonReturn { env.clipboard.clear(keepPinned: true) }
    }

    @discardableResult
    private func add(_ menu: NSMenu, _ title: String, key: KeyCombo? = nil, symbol: String?, keyEquivalent: String = "",
                     action: @escaping () -> Void) -> NSMenuItem {
        let mi = ClosureMenuItem(title: title, keyEquivalent: keyEquivalent, handler: action)
        if let symbol { mi.image = NSImage(systemSymbolName: symbol, accessibilityDescription: nil) }
        if let key, !key.isDisabled {
            mi.toolTip = key.display
            // Show the global shortcut as a right-aligned hint
            mi.attributedTitle = NSAttributedString(string: title)
            let font = NSFont.menuFont(ofSize: 0)
            let combined = NSMutableAttributedString(string: title + "\t", attributes: [.font: font])
            combined.append(NSAttributedString(string: key.display, attributes: [.font: font, .foregroundColor: NSColor.secondaryLabelColor]))
            let para = NSMutableParagraphStyle()
            para.tabStops = [NSTextTab(textAlignment: .right, location: 220)]
            combined.addAttribute(.paragraphStyle, value: para, range: NSRange(location: 0, length: combined.length))
            mi.attributedTitle = combined
        }
        menu.addItem(mi)
        return mi
    }
}

final class ClosureMenuItem: NSMenuItem {
    private let handler: () -> Void

    init(title: String, keyEquivalent: String, handler: @escaping () -> Void) {
        self.handler = handler
        super.init(title: title, action: #selector(fire), keyEquivalent: keyEquivalent)
        target = self
    }

    required init(coder: NSCoder) { fatalError("init(coder:) has not been implemented") }

    @objc private func fire() { handler() }
}


/// A single row of icon buttons inside the status menu.
final class MenuIconBar: NSView {
    struct Button {
        let symbol: String
        let tip: String
        let action: () -> Void
    }

    private weak var ownerMenu: NSMenu?
    private let actions: [() -> Void]

    init(menu: NSMenu, buttons: [Button]) {
        self.ownerMenu = menu
        self.actions = buttons.map(\.action)
        super.init(frame: NSRect(x: 0, y: 0, width: 300, height: 34))
        let stack = NSStackView()
        stack.orientation = .horizontal
        stack.distribution = .equalSpacing
        stack.spacing = 2
        stack.edgeInsets = NSEdgeInsets(top: 3, left: 12, bottom: 5, right: 12)
        for (i, b) in buttons.enumerated() {
            let button = NSButton(image: NSImage(systemSymbolName: b.symbol, accessibilityDescription: b.tip) ?? NSImage(), target: self, action: #selector(tapped(_:)))
            button.tag = i
            button.bezelStyle = .regularSquare
            button.isBordered = false
            button.toolTip = b.tip
            button.contentTintColor = .secondaryLabelColor
            button.symbolConfiguration = NSImage.SymbolConfiguration(pointSize: 13, weight: .regular)
            button.setAccessibilityLabel(b.tip)
            button.widthAnchor.constraint(equalToConstant: 26).isActive = true
            button.heightAnchor.constraint(equalToConstant: 24).isActive = true
            stack.addArrangedSubview(button)
        }
        stack.translatesAutoresizingMaskIntoConstraints = false
        addSubview(stack)
        NSLayoutConstraint.activate([
            stack.leadingAnchor.constraint(equalTo: leadingAnchor),
            stack.trailingAnchor.constraint(equalTo: trailingAnchor),
            stack.topAnchor.constraint(equalTo: topAnchor),
            stack.bottomAnchor.constraint(equalTo: bottomAnchor)
        ])
    }

    required init?(coder: NSCoder) { fatalError() }

    @objc private func tapped(_ sender: NSButton) {
        let action = actions[sender.tag]
        ownerMenu?.cancelTracking()
        DispatchQueue.main.async { action() }
    }
}
