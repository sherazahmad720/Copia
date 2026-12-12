import AppKit
import Carbon.HIToolbox

/// Everything that writes to the pasteboard or types into other apps goes through here.
@MainActor
final class PasteService {
    /// Synthetic events carry this value so Copia's own keyboard tap ignores them.
    static let syntheticEventTag: Int64 = 0x0C0B1A

    var onInternalWrite: (() -> Void)?
    private var clearWork: DispatchWorkItem?

    // MARK: Pasteboard writes

    func write(_ item: ClipItem, plainText: Bool = false) {
        let pb = NSPasteboard.general
        pb.clearContents()
        switch item.kind {
        case .image:
            if let name = item.imageFile, let data = ImageStore.data(name) {
                pb.setData(data, forType: .png)
                if let img = NSImage(data: data), let tiff = img.tiffRepresentation { pb.setData(tiff, forType: .tiff) }
            }
        case .file:
            pb.writeObjects(item.fileURLs as [NSURL])
            pb.setString(item.text ?? "", forType: .string)
        default:
            let text = item.text ?? ""
            pb.setString(text, forType: .string)
            if !plainText {
                if let rtf = item.rtf { pb.setData(rtf, forType: .rtf) }
                if let html = item.html { pb.setString(html, forType: .html) }
            }
        }
        pb.setString("1", forType: .copiaInternal)
        onInternalWrite?()
    }

    func writeText(_ text: String) {
        let pb = NSPasteboard.general
        pb.clearContents()
        pb.setString(text, forType: .string)
        pb.setString("1", forType: .copiaInternal)
        onInternalWrite?()
    }

    /// Copies a secret: hidden from clipboard managers and wiped after `clearAfter` seconds.
    func copySecret(_ text: String, clearAfter seconds: Int) {
        let pb = NSPasteboard.general
        pb.clearContents()
        pb.setString(text, forType: .string)
        pb.setString("1", forType: .concealed)
        pb.setString("1", forType: .copiaInternal)
        onInternalWrite?()
        let count = pb.changeCount
        clearWork?.cancel()
        guard seconds > 0 else { return }
        let work = DispatchWorkItem { [weak self] in
            if NSPasteboard.general.changeCount == count {
                NSPasteboard.general.clearContents()
                self?.onInternalWrite?()
            }
        }
        clearWork = work
        DispatchQueue.main.asyncAfter(deadline: .now() + .seconds(seconds), execute: work)
    }

    // MARK: Typing into the frontmost app

    var canPostEvents: Bool { AXIsProcessTrusted() }

    /// Sends ⌘V to the frontmost app.
    func postPaste() {
        let v = KeyboardLayout.keyCode(for: "v", fallback: CGKeyCode(kVK_ANSI_V))
        postKey(v, flags: .maskCommand)
    }

    func postKey(_ code: CGKeyCode, flags: CGEventFlags = [], count: Int = 1) {
        let src = CGEventSource(stateID: .combinedSessionState)
        src?.setLocalEventsFilterDuringSuppressionState([.permitLocalMouseEvents, .permitSystemDefinedEvents],
                                                         state: .eventSuppressionStateSuppressionInterval)
        for _ in 0..<max(0, count) {
            let down = CGEvent(keyboardEventSource: src, virtualKey: code, keyDown: true)
            let up = CGEvent(keyboardEventSource: src, virtualKey: code, keyDown: false)
            down?.flags = flags
            up?.flags = flags
            down?.setIntegerValueField(.eventSourceUserData, value: Self.syntheticEventTag)
            up?.setIntegerValueField(.eventSourceUserData, value: Self.syntheticEventTag)
            down?.post(tap: .cghidEventTap)
            up?.post(tap: .cghidEventTap)
        }
    }

    /// Pastes an item into the app that was frontmost before the panel opened.
    func paste(_ item: ClipItem, plainText: Bool, direct: Bool) -> Bool {
        write(item, plainText: plainText)
        guard direct, canPostEvents else { return false }
        DispatchQueue.main.asyncAfter(deadline: .now() + 0.08) { self.postPaste() }
        return true
    }

    /// Inserts text at the caret, then restores whatever was on the clipboard before.
    /// `deleteBefore` backspaces are sent first (used to erase snippet triggers).
    func insert(_ text: String, deleteBefore: Int = 0, cursorOffsetFromEnd: Int = 0) {
        guard canPostEvents else {
            writeText(text)
            Toast.shared.show("Copied — grant Accessibility to paste automatically", icon: "exclamationmark.triangle.fill")
            return
        }
        let saved = snapshotPasteboard()
        if deleteBefore > 0 { postKey(CGKeyCode(kVK_Delete), count: deleteBefore) }
        DispatchQueue.main.asyncAfter(deadline: .now() + 0.03) {
            self.writeText(text)
            let ours = NSPasteboard.general.changeCount
            self.postPaste()
            if cursorOffsetFromEnd > 0 {
                DispatchQueue.main.asyncAfter(deadline: .now() + 0.08) {
                    self.postKey(CGKeyCode(kVK_LeftArrow), count: cursorOffsetFromEnd)
                }
            }
            DispatchQueue.main.asyncAfter(deadline: .now() + 0.45) {
                guard NSPasteboard.general.changeCount == ours else { return }
                self.restorePasteboard(saved)
            }
        }
    }

    /// Types username ⇥ password into native apps / forms (vault "fill").
    func fillCredentials(username: String, password: String) {
        guard canPostEvents else {
            Toast.shared.show("Grant Accessibility in Settings to fill logins", icon: "exclamationmark.triangle.fill")
            return
        }
        let saved = snapshotPasteboard()
        let step: TimeInterval = 0.12
        var delay: TimeInterval = 0.05
        if !username.isEmpty {
            DispatchQueue.main.asyncAfter(deadline: .now() + delay) { self.writeConcealed(username); self.postPaste() }
            delay += step
            DispatchQueue.main.asyncAfter(deadline: .now() + delay) { self.postKey(CGKeyCode(kVK_Tab)) }
            delay += step
        }
        DispatchQueue.main.asyncAfter(deadline: .now() + delay) { self.writeConcealed(password); self.postPaste() }
        delay += 0.4
        DispatchQueue.main.asyncAfter(deadline: .now() + delay) { self.restorePasteboard(saved) }
    }

    private func writeConcealed(_ text: String) {
        let pb = NSPasteboard.general
        pb.clearContents()
        pb.setString(text, forType: .string)
        pb.setString("1", forType: .concealed)
        pb.setString("1", forType: .copiaInternal)
        onInternalWrite?()
    }

    // MARK: Snapshot / restore

    typealias Snapshot = [[NSPasteboard.PasteboardType: Data]]

    private func snapshotPasteboard() -> Snapshot {
        (NSPasteboard.general.pasteboardItems ?? []).map { item in
            var dict: [NSPasteboard.PasteboardType: Data] = [:]
            for type in item.types {
                if let data = item.data(forType: type) { dict[type] = data }
            }
            return dict
        }
    }

    private func restorePasteboard(_ snapshot: Snapshot) {
        let pb = NSPasteboard.general
        pb.clearContents()
        guard !snapshot.isEmpty else { onInternalWrite?(); return }
        let items: [NSPasteboardItem] = snapshot.map { dict in
            let item = NSPasteboardItem()
            for (type, data) in dict { item.setData(data, forType: type) }
            item.setData(Data("1".utf8), forType: .copiaInternal)
            return item
        }
        pb.writeObjects(items)
        onInternalWrite?()
    }
}
