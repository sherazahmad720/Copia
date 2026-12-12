import AppKit
import SwiftUI

/// Floating, non-activating list of snippet suggestions shown at the caret while typing.
@MainActor
final class SuggestionPanelController {
    private unowned let engine: SnippetEngine
    private var panel: NSPanel?
    var themeProvider: () -> Theme = { .folio }

    init(engine: SnippetEngine) { self.engine = engine }

    func show(near caret: NSRect?) {
        let panel = self.panel ?? makePanel()
        self.panel = panel
        let root = SuggestionListView(engine: engine).themed(themeProvider())
        let host = NSHostingView(rootView: root)
        panel.contentView = host
        panel.appearance = themeProvider().nsAppearance
        let size = NSSize(width: 380, height: 300)
        panel.setContentSize(size)
        panel.setFrameOrigin(origin(for: caret, size: size))
        panel.orderFrontRegardless()
    }

    func hide() { panel?.orderOut(nil) }

    private func origin(for caret: NSRect?, size: NSSize) -> NSPoint {
        let anchor = caret ?? NSRect(origin: NSEvent.mouseLocation, size: NSSize(width: 1, height: 18))
        let screen = NSScreen.screens.first { NSMouseInRect(anchor.origin, $0.frame, false) } ?? NSScreen.main
        let vf = screen?.visibleFrame ?? .zero
        var x = anchor.minX - 12
        var y = anchor.minY - size.height - 6           // below the caret
        if y < vf.minY { y = anchor.maxY + 6 }             // flip above when no room
        x = min(max(x, vf.minX + 8), vf.maxX - size.width - 8)
        y = min(max(y, vf.minY + 8), vf.maxY - size.height - 8)
        return NSPoint(x: x, y: y)
    }

    private func makePanel() -> NSPanel {
        let p = NSPanel(contentRect: .zero, styleMask: [.borderless, .nonactivatingPanel], backing: .buffered, defer: true)
        p.isOpaque = false
        p.backgroundColor = .clear
        p.hasShadow = false
        p.level = .popUpMenu
        p.collectionBehavior = [.canJoinAllSpaces, .fullScreenAuxiliary, .transient, .ignoresCycle]
        p.becomesKeyOnlyIfNeeded = true
        return p
    }
}

private struct SuggestionListView: View {
    let engine: SnippetEngine
    @Environment(\.theme) private var theme

    var body: some View {
        VStack(alignment: .leading, spacing: 0) {
            HStack(spacing: 6) {
                Image(systemName: "text.badge.plus").foregroundStyle(theme.accent)
                Text(engine.trigger + engine.query)
                    .font(theme.font(size: 12, weight: .semibold, design: .monospaced))
                    .foregroundStyle(theme.text)
                Spacer()
                Text("Snippets").font(theme.font(size: 11)).foregroundStyle(theme.textTertiary)
            }
            .padding(.horizontal, 12).padding(.vertical, 9)

            Divider().overlay(theme.border)

            if engine.matches.isEmpty {
                VStack(spacing: 6) {
                    Image(systemName: "magnifyingglass").font(theme.font(size: 18)).foregroundStyle(theme.textTertiary)
                    Text("No snippet matches “\(engine.query)”").font(theme.font(size: 12)).foregroundStyle(theme.textSecondary)
                }
                .frame(maxWidth: .infinity).padding(.vertical, 22)
            } else {
                VStack(spacing: 2) {
                    ForEach(Array(engine.matches.enumerated()), id: \.element.id) { idx, s in
                        row(s, selected: idx == engine.selected)
                            .contentShape(Rectangle())
                            .onTapGesture { engine.accept(s) }
                    }
                }
                .padding(5)
            }

            Divider().overlay(theme.border)
            HStack(spacing: 12) {
                hint("⇥", "insert"); hint("↑↓", "choose"); hint("esc", "dismiss")
                Spacer()
            }
            .padding(.horizontal, 12).padding(.vertical, 7)
        }
        .themedSurface(elevated: true)
        .padding(10)
        .frame(width: 380, alignment: .top)
        .frame(maxHeight: .infinity, alignment: .top)
    }

    private func row(_ s: Snippet, selected: Bool) -> some View {
        HStack(spacing: 10) {
            Text(s.keyword)
                .font(theme.font(size: 11, weight: .semibold, design: .monospaced))
                .foregroundStyle(selected ? theme.accentText : theme.accent)
                .padding(.horizontal, 6).padding(.vertical, 2)
                .background(RoundedRectangle(cornerRadius: 5).fill(selected ? theme.accent : theme.accentSoft))
            VStack(alignment: .leading, spacing: 1) {
                Text(s.displayTitle).font(theme.font(size: 12.5, weight: .medium)).foregroundStyle(theme.text).lineLimit(1)
                Text(s.preview).font(theme.font(size: 11)).foregroundStyle(theme.textSecondary).lineLimit(1)
            }
            Spacer(minLength: 0)
            if s.vaultLink != nil { Image(systemName: "link").font(theme.font(size: 10)).foregroundStyle(theme.accent) }
            else if s.isProtected { Image(systemName: "lock.fill").font(theme.font(size: 10)).foregroundStyle(theme.warning) }
        }
        .rowChrome(selected: selected)
    }

    private func hint(_ key: String, _ label: String) -> some View {
        HStack(spacing: 4) {
            Text(key).font(theme.font(size: 10, weight: .semibold)).foregroundStyle(theme.textSecondary)
                .padding(.horizontal, 4).padding(.vertical, 1)
                .background(RoundedRectangle(cornerRadius: 4).stroke(theme.border))
            Text(label).font(theme.font(size: 10.5)).foregroundStyle(theme.textTertiary)
        }
    }
}
