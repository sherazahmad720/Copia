import AppKit
import Carbon.HIToolbox
import Observation

/// Watches typing system-wide. When the trigger (e.g. `///`) is typed it shows live suggestions at the
/// caret; ⇥/↩ inserts the chosen snippet, erasing the trigger and query that were typed.
@MainActor
@Observable
final class SnippetEngine {
    // Observable state for the suggestion panel
    private(set) var query = ""
    private(set) var matches: [Snippet] = []
    var selected = 0
    private(set) var isCapturing = false
    private(set) var isRunning = false

    @ObservationIgnored private let store: SnippetStore
    @ObservationIgnored private let settings: SettingsStore
    @ObservationIgnored private let paste: PasteService
    /// Reads protected / vault-linked content (may unlock the vault); nil = can't (it shows why).
    @ObservationIgnored var resolveContent: ((Snippet, @escaping (String?) -> Void) -> Void)?
    @ObservationIgnored lazy var panel = SuggestionPanelController(engine: self)

    @ObservationIgnored private var tap: CFMachPort?
    @ObservationIgnored private var runLoopSource: CFRunLoopSource?
    @ObservationIgnored private var buffer = ""
    @ObservationIgnored private var userNavigated = false
    @ObservationIgnored private var frontBundleID: String?
    @ObservationIgnored private var observers: [NSObjectProtocol] = []

    init(store: SnippetStore, settings: SettingsStore, paste: PasteService) {
        self.store = store
        self.settings = settings
        self.paste = paste
        frontBundleID = NSWorkspace.shared.frontmostApplication?.bundleIdentifier
        let nc = NSWorkspace.shared.notificationCenter
        observers.append(nc.addObserver(forName: NSWorkspace.didActivateApplicationNotification, object: nil, queue: .main) { [weak self] note in
            let app = note.userInfo?[NSWorkspace.applicationUserInfoKey] as? NSRunningApplication
            MainActor.assumeIsolated {
                self?.frontBundleID = app?.bundleIdentifier
                self?.cancel(resetBuffer: true)
            }
        })
    }

    var trigger: String { settings.value.snippetTrigger }

    // MARK: Tap lifecycle

    func start() {
        guard tap == nil, settings.value.snippetsEnabled, AXIsProcessTrusted() else { return }
        let mask: CGEventMask = (1 << CGEventType.keyDown.rawValue)
            | (1 << CGEventType.leftMouseDown.rawValue)
            | (1 << CGEventType.rightMouseDown.rawValue)
        let callback: CGEventTapCallBack = { _, type, event, refcon in
            guard let refcon else { return Unmanaged.passUnretained(event) }
            let engine = Unmanaged<SnippetEngine>.fromOpaque(refcon).takeUnretainedValue()
            let keep = MainActor.assumeIsolated { engine.handle(type: type, event: event) }
            return keep ? Unmanaged.passUnretained(event) : nil
        }
        guard let tap = CGEvent.tapCreate(tap: .cgSessionEventTap, place: .headInsertEventTap, options: .defaultTap,
                                          eventsOfInterest: mask, callback: callback,
                                          userInfo: Unmanaged.passUnretained(self).toOpaque()) else {
            NSLog("Copia: could not create keyboard tap (Accessibility not granted?)")
            return
        }
        self.tap = tap
        runLoopSource = CFMachPortCreateRunLoopSource(kCFAllocatorDefault, tap, 0)
        CFRunLoopAddSource(CFRunLoopGetMain(), runLoopSource, .commonModes)
        CGEvent.tapEnable(tap: tap, enable: true)
        isRunning = true
    }

    func stop() {
        cancel(resetBuffer: true)
        if let tap { CGEvent.tapEnable(tap: tap, enable: false) }
        if let runLoopSource { CFRunLoopRemoveSource(CFRunLoopGetMain(), runLoopSource, .commonModes) }
        tap = nil
        runLoopSource = nil
        isRunning = false
    }

    func restart() {
        stop()
        start()
    }

    // MARK: Event handling (returns false to swallow the event)

    private func handle(type: CGEventType, event: CGEvent) -> Bool {
        if type == .tapDisabledByTimeout || type == .tapDisabledByUserInput {
            if let tap { CGEvent.tapEnable(tap: tap, enable: true) }
            return true
        }
        if event.getIntegerValueField(.eventSourceUserData) == PasteService.syntheticEventTag { return true }
        if type == .leftMouseDown || type == .rightMouseDown {
            cancel(resetBuffer: true)
            return true
        }
        guard type == .keyDown else { return true }
        if let id = frontBundleID {
            if id == AppPaths.bundleID || settings.value.snippetDisabledApps.contains(where: { $0.bundleID == id }) {
                return true
            }
        }

        let flags = event.flags
        let keyCode = Int(event.getIntegerValueField(.keyboardEventKeycode))
        if flags.contains(.maskCommand) || flags.contains(.maskControl) {
            cancel(resetBuffer: true)
            return true
        }

        return isCapturing ? handleCapturing(keyCode: keyCode, event: event) : handleIdle(keyCode: keyCode, event: event)
    }

    private func handleIdle(keyCode: Int, event: CGEvent) -> Bool {
        switch keyCode {
        case kVK_Delete:
            if !buffer.isEmpty { buffer.removeLast() }
            return true
        case kVK_Return, kVK_ANSI_KeypadEnter, kVK_Tab, kVK_Escape, kVK_LeftArrow, kVK_RightArrow, kVK_UpArrow,
             kVK_DownArrow, kVK_ForwardDelete, kVK_Home, kVK_End, kVK_PageUp, kVK_PageDown:
            buffer = ""
            return true
        default:
            break
        }
        guard let chars = characters(event), !chars.isEmpty else { return true }
        buffer.append(chars)
        if buffer.count > 64 { buffer = String(buffer.suffix(32)) }
        let trig = trigger
        if !trig.isEmpty, buffer.hasSuffix(trig) {
            beginCapture()
        }
        return true
    }

    private func handleCapturing(keyCode: Int, event: CGEvent) -> Bool {
        let s = settings.value
        switch keyCode {
        case kVK_Escape:
            cancel(resetBuffer: true)
            return false
        case kVK_UpArrow:
            guard !matches.isEmpty else { cancel(resetBuffer: true); return true }
            selected = (selected - 1 + matches.count) % matches.count
            userNavigated = true
            return false
        case kVK_DownArrow:
            guard !matches.isEmpty else { cancel(resetBuffer: true); return true }
            selected = (selected + 1) % matches.count
            userNavigated = true
            return false
        case kVK_Tab where s.acceptWithTab, kVK_Return where s.acceptWithReturn, kVK_ANSI_KeypadEnter where s.acceptWithReturn:
            if canAccept, matches.indices.contains(selected) {
                let snippet = matches[selected]
                let typed = trigger.count + query.count
                cancel(resetBuffer: true)
                DispatchQueue.main.async { self.expand(snippet, erase: typed, suffix: "") }
                return false
            }
            cancel(resetBuffer: true)
            return true
        case kVK_Delete:
            if query.isEmpty {
                cancel(resetBuffer: false)
                buffer = String(trigger.dropLast())
            } else {
                query.removeLast()
                refresh()
            }
            return true
        case kVK_LeftArrow, kVK_RightArrow, kVK_ForwardDelete, kVK_Home, kVK_End, kVK_PageUp, kVK_PageDown,
             kVK_Return, kVK_Tab, kVK_ANSI_KeypadEnter:
            cancel(resetBuffer: true)
            return true
        default:
            break
        }

        guard let chars = characters(event), !chars.isEmpty else { return true }

        // "///mb␣" expands immediately when "mb" is an exact keyword.
        if s.snippetExpandMode != .manual, chars.count == 1, let ch = chars.first, Self.delimiters.contains(ch),
           let exact = store.exact(query), !query.isEmpty {
            let typed = trigger.count + query.count
            cancel(resetBuffer: true)
            DispatchQueue.main.async { self.expand(exact, erase: typed, suffix: String(ch)) }
            return false
        }

        // "Instantly": ///addr inserts the moment it matches — unless a longer keyword (e.g. "address") could still follow.
        if s.snippetExpandMode == .instant {
            let candidate = query + chars
            if let exact = store.exact(candidate), !store.hasLongerKeyword(startingWith: candidate) {
                let typed = trigger.count + query.count
                cancel(resetBuffer: true)
                DispatchQueue.main.async { self.expand(exact, erase: typed, suffix: "") }
                return false   // swallow the last keystroke; it is part of the keyword
            }
        }

        query.append(chars)
        refresh()
        if query.count > 48 || (matches.isEmpty && chars.hasSuffix(" ")) {
            cancel(resetBuffer: true)
        }
        return true
    }

    private static let delimiters: Set<Character> = [" ", ".", ",", ";", ":", "!", "?", ")"]

    private var canAccept: Bool { !query.isEmpty || userNavigated }

    private func characters(_ event: CGEvent) -> String? {
        var length = 0
        var chars = [UniChar](repeating: 0, count: 8)
        event.keyboardGetUnicodeString(maxStringLength: 8, actualStringLength: &length, unicodeString: &chars)
        guard length > 0 else { return nil }
        let s = String(utf16CodeUnits: chars, count: length)
        // ignore control characters
        if s.unicodeScalars.contains(where: { CharacterSet.controlCharacters.contains($0) }) { return nil }
        return s
    }

    // MARK: Capture state

    private func beginCapture() {
        isCapturing = true
        query = ""
        selected = 0
        userNavigated = false
        refresh()
        // Locate the caret after this keystroke has been delivered.
        DispatchQueue.main.asyncAfter(deadline: .now() + 0.03) { [weak self] in
            guard let self, self.isCapturing else { return }
            self.panel.show(near: CaretLocator.caretRect())
        }
    }

    private func refresh() {
        matches = store.search(query, limit: 7)
        if selected >= matches.count { selected = 0 }
        if !query.isEmpty, !userNavigated { selected = 0 }
    }

    func cancel(resetBuffer: Bool) {
        if isCapturing {
            isCapturing = false
            panel.hide()
        }
        query = ""
        matches = []
        userNavigated = false
        if resetBuffer { buffer = "" }
    }

    /// Clicking a suggestion row.
    func accept(_ snippet: Snippet) {
        let typed = trigger.count + query.count
        cancel(resetBuffer: true)
        DispatchQueue.main.async { self.expand(snippet, erase: typed, suffix: "") }
    }

    // MARK: Expansion

    private func expand(_ snippet: Snippet, erase: Int, suffix: String) {
        if snippet.needsVault {
            guard let resolveContent else { return }
            resolveContent(snippet) { [weak self] content in
                guard let self, let content else { return }
                self.insert(content: content, snippet: snippet, erase: erase, suffix: suffix)
            }
        } else {
            insert(content: snippet.content, snippet: snippet, erase: erase, suffix: suffix)
        }
    }

    private func insert(content: String, snippet: Snippet, erase: Int, suffix: String) {
        let clip = NSPasteboard.general.string(forType: .string)
        let (text, offset) = snippet.expand(content, clipboard: clip)
        paste.insert(text + suffix, deleteBefore: erase, cursorOffsetFromEnd: offset > 0 ? offset + suffix.count : 0)
        store.markUsed(snippet.id)
    }
}
