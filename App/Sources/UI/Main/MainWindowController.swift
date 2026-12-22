import AppKit
import SwiftUI

@MainActor
final class MainWindowController: NSObject, NSWindowDelegate {
    private unowned let env: AppEnvironment
    private var window: NSWindow?
    let undoManager = UndoManager()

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
        w.minSize = NSSize(width: 980, height: 600)
        w.setFrameAutosaveName("CopiaMainWindow")
        if w.frame.origin == .zero { w.center() }
        w.delegate = self
        w.contentView = NSHostingView(rootView: MainRoot(env: env))
        return w
    }

    nonisolated func windowWillReturnUndoManager(_ window: NSWindow) -> UndoManager? {
        MainActor.assumeIsolated { undoManager }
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
                .layoutPriority(1)
            Rectangle().fill(theme.border).frame(width: 1)
            Group {
                switch env.section {
                case .clipboard: ClipboardScreen(env: env)
                case .snippets: SnippetsScreen(env: env)
                case .vault: VaultScreen(env: env)
                case .settings: SettingsScreen(env: env)
                }
            }
            // minWidth 0: a screen that wants more room is clipped on its right, never over the sidebar.
            .frame(minWidth: 0, maxWidth: .infinity, maxHeight: .infinity, alignment: .topLeading)
            .clipped()
        }
        .frame(minWidth: 980, minHeight: 600)
        .background(theme.background)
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
    @State private var justCaught = false

    var body: some View {
        VStack(alignment: .leading, spacing: 3) {
            HStack(spacing: 10) {
                AppLogo(size: 30)
                VStack(alignment: .leading, spacing: 0) {
                    Text("Copia").font(theme.display(18, .bold)).foregroundStyle(theme.text)
                    Text("Private & local").font(theme.font(size: 10.5)).foregroundStyle(theme.textTertiary)
                }
            }
            .padding(.horizontal, 10).padding(.top, 42).padding(.bottom, 16)

            ForEach(MainSection.allCases) { s in
                SidebarItem(section: s, selected: env.section == s, badge: badge(for: s)) { env.section = s }
            }
            if !env.permissions.accessibilityGranted { accessibilityCard.padding(.top, 10) }
            Spacer()
        }
        .padding(.horizontal, 10)
        .frame(maxWidth: .infinity, maxHeight: .infinity)
        .background(alignment: .bottom) { nest }
        .background(theme.sidebar)
        .overlay(alignment: .bottom) { statusRows }
        .clipped()
        .task(id: env.clipboard.lastCaught) {
            // The paper stays in its beak just long enough to notice.
            guard let t = env.clipboard.lastCaught, Date().timeIntervalSince(t) < 2 else { return }
            justCaught = true
            try? await Task.sleep(for: .seconds(2.6))
            if !Task.isCancelled { justCaught = false }
        }
    }

    /// The magpie on its hill. It catches what you copy, holds the key while the vault is open, and naps when it has nothing to do.
    private var nest: some View {
        let width: CGFloat = 256
        return Hills().frame(width: width, height: width / Hills.ratio)
            .overlay(alignment: .bottomLeading) {
                Magpie(pose: pose, height: 88).padding(.leading, 44).padding(.bottom, 50)
            }
    }

    private var pose: Magpie.Pose {
        if env.monitor.isPaused { return .sleep }
        if justCaught { return .carry }
        if env.section == .vault && env.vault.state != .missing { return env.vault.isUnlocked ? .key : .sleep }
        return .alert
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

    private var accessibilityCard: some View {
        VStack(alignment: .leading, spacing: 6) {
            Label("Accessibility needed", systemImage: "exclamationmark.triangle.fill")
                .font(theme.font(size: 11.5, weight: .semibold)).foregroundStyle(theme.warning)
            Text("Required to paste for you and to expand snippets.")
                .font(theme.font(size: 11)).foregroundStyle(theme.textSecondary).fixedSize(horizontal: false, vertical: true)
            Button("Grant access") { env.permissions.request() }.buttonStyle(PrimaryButtonStyle())
        }
        .padding(10)
        .frame(maxWidth: .infinity, alignment: .leading)
        .background(RoundedRectangle(cornerRadius: theme.rowRadius).fill(theme.elevated))
    }

    /// Written on the hill itself, so always light on dark.
    private var statusRows: some View {
        VStack(spacing: 5) {
            status(env.monitor.isPaused ? "pause.fill" : "circle.fill", env.monitor.isPaused ? "Capture paused" : "Capturing",
                   action: env.monitor.isPaused ? "Resume" : "Pause") {
                env.monitor.isPaused ? env.monitor.resume() : env.monitor.pause(for: nil)
                env.statusBar?.refresh()
            }
            status(env.vault.isUnlocked ? "lock.open.fill" : "lock.fill", env.vault.isUnlocked ? "Vault unlocked" : "Vault locked",
                   action: env.vault.isUnlocked ? "Lock" : nil) { env.vault.lock() }
        }
        .padding(.leading, 16).padding(.trailing, 10).padding(.bottom, 10)
    }

    private func status(_ symbol: String, _ text: String, action: String?, run: @escaping () -> Void) -> some View {
        HStack(spacing: 6) {
            Image(systemName: symbol).font(.system(size: symbol == "circle.fill" ? 6 : 9, weight: .bold)).frame(width: 11)
            Text(text).font(theme.font(size: 11, weight: .medium)).lineLimit(1)
            Spacer()
            if let action {
                Button(action: run) {
                    Text(action).font(theme.font(size: 10.5, weight: .semibold)).padding(.horizontal, 7).padding(.vertical, 2)
                        .background(Capsule().fill(.black.opacity(0.24))).contentShape(Capsule())
                }.buttonStyle(.plain)
            }
        }
        .foregroundStyle(.white)
        .frame(height: 18)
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
                Image(systemName: section.symbol).font(theme.font(size: 13, weight: .semibold)).frame(width: 20)
                    .foregroundStyle(selected ? theme.accent : theme.textSecondary)
                Text(section.label).font(theme.font(size: 13, weight: selected ? .semibold : .medium))
                    .foregroundStyle(selected ? theme.text : theme.textSecondary)
                Spacer()
                if let badge {
                    Text(badge).font(theme.font(size: 10.5, weight: .semibold, design: .rounded))
                        .foregroundStyle(badge == "!" ? theme.warning : theme.textTertiary)
                }
            }
            .padding(.horizontal, 10).padding(.vertical, 8)
            .background(RoundedRectangle(cornerRadius: theme.rowRadius, style: .continuous)
                .fill(selected ? (theme.isDark ? theme.selection : theme.surface) : (hover ? theme.surface.opacity(0.5) : .clear)))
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
                Text(title).font(theme.display(23, .bold)).foregroundStyle(theme.text).accessibilityAddTraits(.isHeader)
                if !subtitle.isEmpty { Text(subtitle).font(theme.font(size: 12)).foregroundStyle(theme.textSecondary) }
            }
            Spacer()
            trailing
        }
        .padding(.horizontal, 22).padding(.top, 34).padding(.bottom, 14)
    }
}
