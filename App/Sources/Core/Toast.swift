import AppKit
import SwiftUI

/// Small, non-activating HUD at the bottom of the active screen ("Copied", "Locked", …).
@MainActor
final class Toast {
    static let shared = Toast()
    private var panel: NSPanel?
    private var hideWork: DispatchWorkItem?
    var themeProvider: () -> Theme = { .day }

    func show(_ message: String, icon: String = "checkmark.circle.fill", duration: TimeInterval = 1.6) {
        let theme = themeProvider()
        let view = ToastView(message: message, icon: icon, theme: theme)
        let host = NSHostingView(rootView: view)
        host.frame.size = host.fittingSize

        let panel = self.panel ?? makePanel()
        panel.contentView = host
        panel.setContentSize(host.fittingSize)
        if let screen = NSScreen.withMouse {
            let f = screen.visibleFrame
            panel.setFrameOrigin(NSPoint(x: f.midX - host.fittingSize.width / 2, y: f.minY + 80))
        }
        panel.alphaValue = 0
        panel.orderFrontRegardless()
        NSAnimationContext.runAnimationGroup { ctx in
            ctx.duration = 0.15
            panel.animator().alphaValue = 1
        }
        self.panel = panel

        hideWork?.cancel()
        let work = DispatchWorkItem { [weak self] in
            guard let panel = self?.panel else { return }
            NSAnimationContext.runAnimationGroup({ ctx in
                ctx.duration = 0.25
                panel.animator().alphaValue = 0
            }, completionHandler: { panel.orderOut(nil) })
        }
        hideWork = work
        DispatchQueue.main.asyncAfter(deadline: .now() + duration, execute: work)
    }

    private func makePanel() -> NSPanel {
        let p = NSPanel(contentRect: .zero, styleMask: [.borderless, .nonactivatingPanel], backing: .buffered, defer: true)
        p.isOpaque = false
        p.backgroundColor = .clear
        p.hasShadow = true
        p.level = .statusBar
        p.ignoresMouseEvents = true
        p.collectionBehavior = [.canJoinAllSpaces, .fullScreenAuxiliary, .transient]
        return p
    }
}

private struct ToastView: View {
    let message: String
    let icon: String
    let theme: Theme
    @Environment(\.accessibilityReduceMotion) private var reduceMotion
    @State private var landed = false

    private var problem: Bool { icon.hasPrefix("exclamationmark") || icon.hasPrefix("xmark") }

    /// The magpie brings good news. Problems keep a plain warning sign.
    private var pose: Magpie.Pose? {
        switch icon {
        case "checkmark.circle.fill", "doc.on.doc.fill", "text.viewfinder", "wand.and.stars", "person.fill": return .fly
        case "key.fill", "lock.open.fill", "touchid", "ellipsis.rectangle", "checkmark.shield.fill": return .key
        case "lock.fill": return .sleep
        default: return nil
        }
    }

    var body: some View {
        HStack(spacing: 10) {
            if let pose {
                Magpie(pose: pose, height: 40)
                    .offset(x: landed ? 0 : -16, y: landed ? 0 : 7)
                    .padding(.vertical, -9).padding(.leading, -8).padding(.trailing, pose == .fly ? -4 : -12)
            } else {
                Image(systemName: icon)
                    .font(theme.font(size: 15, weight: .semibold))
                    .foregroundStyle(problem ? theme.warning : theme.accent)
            }
            Text(message)
                .font(theme.font(size: 13, weight: .medium))
                .foregroundStyle(theme.text)
                .lineLimit(2)
        }
        .padding(.horizontal, 16)
        .padding(.vertical, 11)
        .themedSurface(elevated: true)
        .environment(\.theme, theme)
        .padding(8)
        .fixedSize()
        .onAppear { withAnimation(reduceMotion ? nil : .spring(duration: 0.42, bounce: 0.3)) { landed = true } }
    }
}
