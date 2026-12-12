import AppKit
import Carbon.HIToolbox

/// A global keyboard shortcut stored in Carbon terms (what RegisterEventHotKey wants).
struct KeyCombo: Codable, Hashable {
    var keyCode: UInt32
    var modifiers: UInt32   // Carbon modifier mask (cmdKey, shiftKey, optionKey, controlKey)

    init(keyCode: UInt32, modifiers: UInt32) {
        self.keyCode = keyCode
        self.modifiers = modifiers
    }

    init?(event: NSEvent) {
        let flags = event.modifierFlags.intersection(.deviceIndependentFlagsMask)
        var m: UInt32 = 0
        if flags.contains(.command) { m |= UInt32(cmdKey) }
        if flags.contains(.shift) { m |= UInt32(shiftKey) }
        if flags.contains(.option) { m |= UInt32(optionKey) }
        if flags.contains(.control) { m |= UInt32(controlKey) }
        // Require at least one of ⌘ ⌥ ⌃ so plain typing never becomes a global hotkey.
        let strong = UInt32(cmdKey) | UInt32(optionKey) | UInt32(controlKey)
        let isFunctionKey = KeyCombo.functionKeyCodes.contains(Int(event.keyCode))
        guard m & strong != 0 || isFunctionKey else { return nil }
        self.keyCode = UInt32(event.keyCode)
        self.modifiers = m
    }

    static let functionKeyCodes: Set<Int> = [kVK_F1, kVK_F2, kVK_F3, kVK_F4, kVK_F5, kVK_F6, kVK_F7, kVK_F8,
                                              kVK_F9, kVK_F10, kVK_F11, kVK_F12, kVK_F13, kVK_F14, kVK_F15,
                                              kVK_F16, kVK_F17, kVK_F18, kVK_F19, kVK_F20]

    /// Sentinel for "no shortcut" that survives JSON round-trips.
    static let disabled = KeyCombo(keyCode: UInt32.max, modifiers: 0)
    var isDisabled: Bool { keyCode == UInt32.max }
    var active: KeyCombo? { isDisabled ? nil : self }

    var display: String {
        if isDisabled { return "Not set" }
        var s = ""
        if modifiers & UInt32(controlKey) != 0 { s += "⌃" }
        if modifiers & UInt32(optionKey) != 0 { s += "⌥" }
        if modifiers & UInt32(shiftKey) != 0 { s += "⇧" }
        if modifiers & UInt32(cmdKey) != 0 { s += "⌘" }
        return s + KeyboardLayout.name(for: Int(keyCode))
    }

    static let defaultClipboard = KeyCombo(keyCode: UInt32(kVK_ANSI_V), modifiers: UInt32(cmdKey | shiftKey))
    static let defaultVault = KeyCombo(keyCode: UInt32(kVK_ANSI_P), modifiers: UInt32(controlKey | optionKey))
    static let defaultSnippets = KeyCombo(keyCode: UInt32(kVK_ANSI_S), modifiers: UInt32(controlKey | optionKey))
    static let defaultCodes = KeyCombo(keyCode: UInt32(kVK_ANSI_O), modifiers: UInt32(controlKey | optionKey))
}

/// Layout-aware helpers so shortcuts and synthetic ⌘V work on QWERTY, AZERTY, Dvorak, …
enum KeyboardLayout {
    private static let special: [Int: String] = [
        kVK_Return: "↩", kVK_Tab: "⇥", kVK_Space: "Space", kVK_Delete: "⌫", kVK_ForwardDelete: "⌦",
        kVK_Escape: "⎋", kVK_LeftArrow: "←", kVK_RightArrow: "→", kVK_UpArrow: "↑", kVK_DownArrow: "↓",
        kVK_Home: "↖", kVK_End: "↘", kVK_PageUp: "⇞", kVK_PageDown: "⇟",
        kVK_F1: "F1", kVK_F2: "F2", kVK_F3: "F3", kVK_F4: "F4", kVK_F5: "F5", kVK_F6: "F6",
        kVK_F7: "F7", kVK_F8: "F8", kVK_F9: "F9", kVK_F10: "F10", kVK_F11: "F11", kVK_F12: "F12",
        kVK_F13: "F13", kVK_F14: "F14", kVK_F15: "F15", kVK_F16: "F16", kVK_F17: "F17", kVK_F18: "F18",
        kVK_F19: "F19", kVK_F20: "F20"
    ]

    static func name(for keyCode: Int) -> String {
        if let s = special[keyCode] { return s }
        if let c = character(for: keyCode), !c.isEmpty { return c.uppercased() }
        return "Key\(keyCode)"
    }

    /// Character produced by a key code on the current keyboard layout (no modifiers).
    static func character(for keyCode: Int) -> String? {
        guard let source = TISCopyCurrentKeyboardLayoutInputSource()?.takeRetainedValue(),
              let ptr = TISGetInputSourceProperty(source, kTISPropertyUnicodeKeyLayoutData) else {
            return nil
        }
        let data = Unmanaged<CFData>.fromOpaque(ptr).takeUnretainedValue() as Data
        return data.withUnsafeBytes { raw -> String? in
            guard let layout = raw.bindMemory(to: UCKeyboardLayout.self).baseAddress else { return nil }
            var deadKeys: UInt32 = 0
            var length = 0
            var chars = [UniChar](repeating: 0, count: 4)
            let status = UCKeyTranslate(layout, UInt16(keyCode), UInt16(kUCKeyActionDisplay), 0,
                                        UInt32(LMGetKbdType()), OptionBits(kUCKeyTranslateNoDeadKeysBit),
                                        &deadKeys, chars.count, &length, &chars)
            guard status == noErr, length > 0 else { return nil }
            return String(utf16CodeUnits: chars, count: length)
        }
    }

    private static var cache: [Character: CGKeyCode] = [:]

    /// Key code that types `char` on the current layout. Falls back to the ANSI position.
    static func keyCode(for char: Character, fallback: CGKeyCode) -> CGKeyCode {
        if let c = cache[char] { return c }
        for code in 0..<128 {
            if let s = character(for: code), s.lowercased() == String(char).lowercased() {
                cache[char] = CGKeyCode(code)
                return CGKeyCode(code)
            }
        }
        return fallback
    }

    static func resetCache() { cache.removeAll() }
}
