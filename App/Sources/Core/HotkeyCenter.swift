import AppKit
import Carbon.HIToolbox

/// System-wide hotkeys via Carbon. Needs no Accessibility permission.
@MainActor
final class HotkeyCenter {
    static let shared = HotkeyCenter()

    enum Action: UInt32 { case clipboard = 1, vault = 2, snippets = 3, codes = 4 }

    private var refs: [Action: EventHotKeyRef] = [:]
    private var handlers: [Action: () -> Void] = [:]
    private var installed = false
    /// Paused while the shortcut recorder is capturing so the old combo can be re-recorded.
    var suspended = false

    private init() {}

    private func installHandlerIfNeeded() {
        guard !installed else { return }
        installed = true
        var spec = EventTypeSpec(eventClass: OSType(kEventClassKeyboard), eventKind: UInt32(kEventHotKeyPressed))
        InstallEventHandler(GetApplicationEventTarget(), { _, event, _ -> OSStatus in
            var hotKeyID = EventHotKeyID()
            let status = GetEventParameter(event, EventParamName(kEventParamDirectObject), EventParamType(typeEventHotKeyID),
                                           nil, MemoryLayout<EventHotKeyID>.size, nil, &hotKeyID)
            guard status == noErr, let action = HotkeyCenter.Action(rawValue: hotKeyID.id) else { return status }
            DispatchQueue.main.async { HotkeyCenter.shared.fire(action) }
            return noErr
        }, 1, &spec, nil, nil)
    }

    private func fire(_ action: Action) {
        guard !suspended else { return }
        handlers[action]?()
    }

    /// Returns false when the combo is already taken by another app.
    @discardableResult
    func register(_ action: Action, combo: KeyCombo?, handler: @escaping () -> Void) -> Bool {
        installHandlerIfNeeded()
        unregister(action)
        handlers[action] = handler
        guard let combo else { return true }
        var ref: EventHotKeyRef?
        let id = EventHotKeyID(signature: OSType(0x43504941), id: action.rawValue) // 'CPIA'
        let status = RegisterEventHotKey(combo.keyCode, combo.modifiers, id, GetApplicationEventTarget(), 0, &ref)
        if status == noErr, let ref {
            refs[action] = ref
            return true
        }
        return false
    }

    func unregister(_ action: Action) {
        if let ref = refs.removeValue(forKey: action) {
            UnregisterEventHotKey(ref)
        }
    }
}
