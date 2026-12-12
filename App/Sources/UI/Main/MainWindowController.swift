import AppKit
import SwiftUI

@MainActor
final class MainWindowController: NSObject, NSWindowDelegate {
    private unowned let env: AppEnvironment
    private var window: NSWindow?

    init(env: AppEnvironment) {
        self.env = env
        super.init()
    }

    var isVisible: Bool { window?.isVisible ?? false }

    func show() {
        let w = window ?? makeWindow()
        window = w
        w.appearance = env.theme.theme.nsAppearance
        NSApp.setActivationPolicy(.regular)
        NSApp.activate(ignoringOtherApps: true)
        w.makeKeyAndOrderFront(nil)
    }

    private func makeWindow() -> NSWindow {
        let w = NSWindow(contentRect: NSRect(x: 0, y: 0, width: 1080, height: 700),
                         styleMask: [.titled, .closable, .miniaturizable, .resizable, .fullSizeContentView],
                         backing: .buffered, defer: false)
        w.title = "Copia"
        w.titleVisibility = .hidden
        w.titlebarAppearsTransparent = true
        w.isReleasedWhenClosed = false
        w.minSize = NSSize(width: 940, height: 600)
        w.setFrameAutosaveName("CopiaMainWindow")
        if w.frame.origin == .zero { w.center() }
        w.delegate = self
        w.contentView = NSHostingView(rootView: MainRoot(env: env))
        return w
    }

    nonisolated func windowWillClose(_ notification: Notification) {
        MainActor.assumeIsolated {
            if !env.settings.value.showInDock {
                DispatchQueue.main.async { NSApp.setActivationPolicy(.accessory) }
            }
        }
    }

    func refreshAppearance() {
        window?.appearance = env.theme.theme.nsAppearance
    }
}

struct MainRoot: View {
    let env: AppEnvironment
    var body: some View {
        MainView(env: env)
            .themed(env.theme.theme)
            .onChange(of: env.theme.theme) { _, _ in env.mainWindow.refreshAppearance() }
    }
}

struct MainView: View {
    @Bindable var env: AppEnvironment
    @Environment(\.theme) private var theme

    var body: some View {
        HStack(spacing: 0) {
            Sidebar(env: env)
                .frame(width: 210)
            Rectangle().fill(theme.border).frame(width: 1)
            Group {
                switch env.section {
                case .clipboard: ClipboardScreen(env: env)
                case .snippets: SnippetsScreen(env: env)
                case .vault: VaultScreen(env: env)
                case .settings: SettingsScreen(env: env)
                }
            }
            .frame(maxWidth: .infinity, maxHeight: .infinity)
            .background(theme.glass ? theme.background.opacity(0.45) : .clear)
        }
        .frame(minWidth: 940, minHeight: 600)
        .background(ThemedBackdrop())
        .ignoresSafeArea()
        .sheet(isPresented: $env.showOnboarding) {
            OnboardingView(env: env).themed(theme)
        }
        .sheet(isPresented: $env.showVaultImport) {
            ImportSheet(env: env).themed(theme)
        }
        .sheet(isPresented: $env.showQRBackup) {
            QRBackupSheet(env: env).themed(theme)
        }
        .sheet(isPresented: $env.showQRRestore) {
            QRRestoreSheet(env: env).themed(theme)
        }
    }
}

private struct Sidebar: View {
    @Bindable var env: AppEnvironment
    @Environment(\.theme) private var theme

    var body: some View {
        VStack(alignment: .leading, spacing: 4) {
            HStack(spacing: 10) {
                AppLogo(size: 30)
                VStack(alignment: .leading, spacing: 0) {
                    Text("Copia").font(theme.display(17, .bold)).foregroundStyle(theme.text)
                        .textCase(theme.displayUppercase ? .uppercase : nil)
                    Text("Private & local").font(theme.font(size: 9.5)).foregroundStyle(theme.textTertiary)
                }
            }
            .padding(.horizontal, 14).padding(.top, 42).padding(.bottom, 18)

            ForEach(MainSection.allCases) { s in
                SidebarItem(section: s, selected: env.section == s, badge: badge(for: s)) { env.section = s }
            }
            Spacer()
            statusCard
        }
        .padding(.horizontal, 10)
        .padding(.bottom, 12)
        .frame(maxHeight: .infinity)
        .background {
            if theme.glass { ZStack { Rectangle().fill(.ultraThinMaterial); theme.sidebar } } else { theme.sidebar }
        }
    }

    private func badge(for s: MainSection) -> String? {
        switch s {
        case .clipboard: return "\(env.clipboard.items.count)"
        case .snippets: return "\(env.snippets.snippets.count)"
        case .vault:
            switch env.vault.state {
            case .unlocked: return "\(env.vault.items.count)"
            case .locked: return nil
            case .missing: return "new"
            }
        case .settings: return env.permissions.accessibilityGranted ? nil : "!"
        }
    }

    @ViewBuilder private var statusCard: some View {
        VStack(alignment: .leading, spacing: 8) {
            if !env.permissions.accessibilityGranted {
                VStack(alignment: .leading, spacing: 6) {
                    Label("Accessibility needed", systemImage: "exclamationmark.triangle.fill")
                        .font(theme.font(size: 11.5, weight: .semibold)).foregroundStyle(theme.warning)
                    Text("Required to paste for you and to expand snippets.")
                        .font(theme.font(size: 10.5)).foregroundStyle(theme.textSecondary)
                    Button("Grant access") { env.permissions.request() }
                        .buttonStyle(PrimaryButtonStyle())
                }
                .padding(10)
                .background(RoundedRectangle(cornerRadius: 10).fill(theme.warning.opacity(0.12)))
            }
            HStack(spacing: 6) {
                Circle().fill(env.monitor.isPaused ? theme.warning : theme.success).frame(width: 7, height: 7)
                Text(env.monitor.isPaused ? "Capture paused" : "Capturing clipboard")
                    .font(theme.font(size: 11)).foregroundStyle(theme.textSecondary)
                Spacer()
                Button(env.monitor.isPaused ? "Resume" : "Pause") {
                    env.monitor.isPaused ? env.monitor.resume() : env.monitor.pause(for: nil)
                    env.statusBar?.refresh()
                }
                .buttonStyle(.plain).font(theme.font(size: 11, weight: .semibold)).foregroundStyle(theme.accent)
            }
            HStack(spacing: 6) {
                Image(systemName: env.vault.isUnlocked ? "lock.open.fill" : "lock.fill")
                    .font(theme.font(size: 10)).foregroundStyle(env.vault.isUnlocked ? theme.success : theme.textTertiary)
                Text(env.vault.isUnlocked ? "Vault unlocked" : "Vault locked").font(theme.font(size: 11)).foregroundStyle(theme.textSecondary)
                Spacer()
                if env.vault.isUnlocked {
                    Button("Lock") { env.vault.lock() }.buttonStyle(.plain)
                        .font(theme.font(size: 11, weight: .semibold)).foregroundStyle(theme.accent)
                }
            }
        }
        .padding(.horizontal, 4)
    }
}

private struct SidebarItem: View {
    let section: MainSection
    let selected: Bool
    let badge: String?
    let action: () -> Void
    @Environment(\.theme) private var theme
    @State private var hover = false

    var body: some View {
        Button(action: action) {
            HStack(spacing: 10) {
                IconTile(symbol: section.symbol, size: 24, tint: selected ? nil : theme.textSecondary,
                         fillOverride: theme.id == .riso ? (selected ? Color(hex: 0x2B45FF) : .white) : nil)
                Text(section.label).font(theme.font(size: 13, weight: selected ? .semibold : .medium))
                    .foregroundStyle(selected ? theme.text : theme.textSecondary)
                Spacer()
                if let badge {
                    Text(badge).font(theme.font(size: 10.5, weight: .semibold, design: .rounded))
                        .foregroundStyle(badge == "!" ? theme.warning : theme.textTertiary)
                }
            }
            .padding(.horizontal, 8).padding(.vertical, 6)
            .background(RoundedRectangle(cornerRadius: theme.rowRadius, style: .continuous)
                .fill(selected ? (theme.id == .riso ? Color.white : theme.selection) : (hover ? theme.surfaceHover.opacity(0.6) : .clear))
                .shadow(color: selected && theme.selectionGlow ? theme.accent.opacity(0.4) : .clear, radius: 10))
            .overlay(selected && theme.id == .riso ? Rectangle().stroke(theme.border, lineWidth: 2) : nil)
            .overlay(alignment: .leading) { if selected && theme.id == .phosphor { Rectangle().fill(theme.accent).frame(width: 2) } }
            .contentShape(Rectangle())
        }
        .buttonStyle(.plain)
        .onHover { hover = $0 }
    }
}

struct AppLogo: View {
    var size: CGFloat = 30
    var body: some View {
        if let img = NSApp.applicationIconImage {
            Image(nsImage: img).resizable().frame(width: size, height: size)
        }
    }
}

/// Header bar shared by the main screens.
struct ScreenHeader<Trailing: View>: View {
    let title: String
    var subtitle: String = ""
    @ViewBuilder let trailing: Trailing
    @Environment(\.theme) private var theme

    var body: some View {
        HStack(alignment: .center, spacing: 12) {
            VStack(alignment: .leading, spacing: 2) {
                Text(title).font(theme.display(theme.id == .riso ? 26 : 21, .bold)).foregroundStyle(theme.text)
                    .textCase(theme.displayUppercase ? .uppercase : nil)
                if !subtitle.isEmpty { Text(subtitle).font(theme.font(size: 12)).foregroundStyle(theme.textSecondary) }
            }
            Spacer()
            trailing
        }
        .padding(.horizontal, 22).padding(.top, 34).padding(.bottom, 14)
    }
}
