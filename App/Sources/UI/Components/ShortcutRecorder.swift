import SwiftUI
import AppKit
import Carbon.HIToolbox

/// Click, press a key combination, done. ⌫ clears, ⎋ cancels.
struct ShortcutRecorder: View {
    let combo: KeyCombo
    let onChange: (KeyCombo) -> Void
    @Environment(\.theme) private var theme
    @State private var recording = false
    @State private var monitor: Any?

    var body: some View {
        HStack(spacing: 6) {
            Button(action: toggle) {
                Text(recording ? "Press shortcut…" : combo.display)
                    .font(recording ? theme.font(size: 12, weight: .semibold) : theme.keyFont(12.5))
                    .foregroundStyle(recording ? theme.accent : (combo.isDisabled ? theme.textTertiary : theme.text))
                    .frame(minWidth: 110)
                    .padding(.horizontal, 10).padding(.vertical, 6)
                    .background(RoundedRectangle(cornerRadius: theme.buttonRadius).fill(recording ? theme.accentSoft : theme.elevated))
                    .overlay(RoundedRectangle(cornerRadius: theme.buttonRadius).stroke(recording ? theme.accent : theme.border, lineWidth: 1))
            }
            .buttonStyle(.plain)
            if !combo.isDisabled && !recording {
                IconButton(symbol: "xmark.circle.fill", help: "Clear shortcut", size: 12) { onChange(.disabled) }
            }
        }
        .onDisappear(perform: stop)
    }

    private func toggle() { recording ? stop() : start() }

    private func start() {
        recording = true
        HotkeyCenter.shared.suspended = true
        monitor = NSEvent.addLocalMonitorForEvents(matching: .keyDown) { event in
            switch Int(event.keyCode) {
            case kVK_Escape:
                stop()
            case kVK_Delete, kVK_ForwardDelete:
                onChange(.disabled); stop()
            default:
                if let c = KeyCombo(event: event) { onChange(c); stop() } else { NSSound.beep() }
            }
            return nil
        }
    }

    private func stop() {
        recording = false
        HotkeyCenter.shared.suspended = false
        if let monitor { NSEvent.removeMonitor(monitor) }
        monitor = nil
    }
}
