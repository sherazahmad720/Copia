import SwiftUI
import AppKit
import UniformTypeIdentifiers

enum SettingsTab: String, CaseIterable, Identifiable {
    case general, clipboard, snippets, vault, browser, backup, about
    var id: String { rawValue }
    var label: String { rawValue.capitalized }
    var symbol: String {
        switch self {
        case .general: return "gearshape"
        case .clipboard: return "clipboard"
        case .snippets: return "character.cursor.ibeam"
        case .vault: return "lock.shield"
        case .browser: return "globe"
        case .backup: return "externaldrive"
        case .about: return "info.circle"
        }
    }
}

struct SettingsScreen: View {
    @Bindable var env: AppEnvironment
    @Environment(\.theme) private var theme

    var body: some View {
        VStack(spacing: 0) {
            ScreenHeader(title: "Settings") { EmptyView() }
            HStack(spacing: 6) {
                ForEach(SettingsTab.allCases) { t in
                    Pill(title: t.label, symbol: t.symbol, selected: env.settingsTab == t) { env.settingsTab = t }
                }
                Spacer()
            }
            .padding(.horizontal, 22).padding(.bottom, 12)
            Rectangle().fill(theme.border).frame(height: 1)
            ScrollView {
                VStack(alignment: .leading, spacing: 16) {
                    switch env.settingsTab {
                    case .general: GeneralSettings(env: env)
                    case .clipboard: ClipboardSettings(env: env)
                    case .snippets: SnippetSettings(env: env)
                    case .vault: VaultSettings(env: env)
                    case .browser: BrowserSettings(env: env)
                    case .backup: BackupSettings(env: env)
                    case .about: AboutSettings(env: env)
                    }
                }
                .padding(.horizontal, 22).padding(.top, 8).padding(.bottom, 22)
                .frame(maxWidth: 760, alignment: .leading)
                .frame(maxWidth: .infinity, alignment: .leading)
            }
        }
    }
}

// MARK: - General

private struct GeneralSettings: View {
    @Bindable var env: AppEnvironment
    @Environment(\.theme) private var theme
    @State private var loginItem = LoginItem.isEnabled

    var body: some View {
        SectionTitle(title: "Appearance", symbol: "paintpalette")
        ThemePicker(env: env)

        SectionTitle(title: "Shortcuts", symbol: "command")
        Card {
            VStack(spacing: 4) {
                SettingRow(title: "Clipboard history", subtitle: "Open the quick panel anywhere") {
                    ShortcutRecorder(combo: env.settings.value.hotkeyClipboard) { env.settings.value.hotkeyClipboard = $0 }
                }
                Divider().overlay(theme.border)
                SettingRow(title: "Snippets", subtitle: "Search and insert snippets") {
                    ShortcutRecorder(combo: env.settings.value.hotkeySnippets) { env.settings.value.hotkeySnippets = $0 }
                }
                Divider().overlay(theme.border)
                SettingRow(title: "Vault", subtitle: "Find a password, copy a 2FA code, fill a login") {
                    ShortcutRecorder(combo: env.settings.value.hotkeyVault) { env.settings.value.hotkeyVault = $0 }
                }
                Divider().overlay(theme.border)
                SettingRow(title: "2FA codes (Authenticator)", subtitle: "Type a one-time code into the app you're using") {
                    ShortcutRecorder(combo: env.settings.value.hotkeyCodes) { env.settings.value.hotkeyCodes = $0 }
                }
            }
        }

        SectionTitle(title: "Behaviour", symbol: "slider.horizontal.3")
        Card {
            VStack(spacing: 4) {
                SettingRow(title: "Open at login") {
                    Toggle("", isOn: Binding(get: { loginItem }, set: { on in
                        if LoginItem.set(on) { loginItem = on } else {
                            Toast.shared.show("macOS refused — move Copia to /Applications first", icon: "exclamationmark.triangle.fill", duration: 3)
                        }
                    })).toggleStyle(.switch).labelsHidden()
                }
                Divider().overlay(theme.border)
                SettingRow(title: "Show icon in Dock", subtitle: "Copia always lives in the menu bar") {
                    Toggle("", isOn: Bindable(env.settings).value.showInDock).toggleStyle(.switch).labelsHidden()
                }
                Divider().overlay(theme.border)
                SettingRow(title: "Quick panel position") {
                    Picker("", selection: Bindable(env.settings).value.panelPosition) {
                        ForEach(PanelPosition.allCases) { Text($0.label).tag($0) }
                    }.labelsHidden().frame(width: 200)
                }
            }
        }

        SectionTitle(title: "Permissions", symbol: "hand.raised")
        Card {
            SettingRow(title: "Accessibility",
                       subtitle: "Lets Copia paste into the app you're using and expand snippets as you type. Nothing you type is stored or sent anywhere.") {
                if env.permissions.accessibilityGranted {
                    Label("Granted", systemImage: "checkmark.circle.fill").foregroundStyle(theme.success).font(theme.font(size: 12, weight: .semibold))
                } else {
                    Button("Grant…") { env.permissions.request() }.buttonStyle(PrimaryButtonStyle())
                }
            }
        }
    }
}

/// Automatic, day or night, each a small real rendering.
struct ThemePicker: View {
    let env: AppEnvironment
    var body: some View {
        HStack(alignment: .top, spacing: 14) {
            ForEach(ThemeID.allCases) { id in
                ThemeCard(id: id, selected: env.settings.value.theme == id) { env.settings.value.theme = id }
                    .frame(maxWidth: .infinity)
            }
        }
    }
}

private struct ThemeCard: View {
    let id: ThemeID
    let selected: Bool
    let action: () -> Void
    @Environment(\.theme) private var theme

    var body: some View {
        let shape = RoundedRectangle(cornerRadius: theme.cardRadius, style: .continuous)
        Button(action: action) {
            VStack(alignment: .leading, spacing: 8) {
                ZStack {
                    ThemePreview().themed(id == .night ? .night : .day)
                    // Automatic: the same window, night on one side of the diagonal.
                    if id == .system { ThemePreview().themed(.night).clipShape(NightHalf()) }
                }
                .frame(minWidth: 0, maxWidth: .infinity).frame(height: 122)
                .clipShape(shape)
                .overlay(shape.strokeBorder(selected ? theme.accent : theme.border, lineWidth: selected ? 2.5 : 1))
                VStack(alignment: .leading, spacing: 1) {
                    HStack(spacing: 4) {
                        Text(id.label).font(theme.display(13, .semibold)).foregroundStyle(theme.text)
                        if selected { Image(systemName: "checkmark.circle.fill").font(theme.font(size: 11)).foregroundStyle(theme.accent) }
                    }
                    Text(id.blurb).font(theme.font(size: 11)).foregroundStyle(theme.textSecondary)
                }
            }
        }
        .buttonStyle(.plain)
        .accessibilityAddTraits(selected ? .isSelected : [])
    }
}

private struct NightHalf: Shape {
    func path(in r: CGRect) -> Path {
        Path { p in
            p.move(to: CGPoint(x: r.midX + r.height * 0.22, y: r.minY)); p.addLine(to: CGPoint(x: r.maxX, y: r.minY))
            p.addLine(to: CGPoint(x: r.maxX, y: r.maxY)); p.addLine(to: CGPoint(x: r.midX - r.height * 0.22, y: r.maxY)); p.closeSubpath()
        }
    }
}

/// A tiny Copia window in one look.
private struct ThemePreview: View {
    @Environment(\.theme) private var t

    var body: some View {
        HStack(spacing: 0) {
            t.sidebar
                .overlay(alignment: .bottom) { Hills().frame(width: 76, height: 76 / Hills.ratio) }
                .frame(width: 58).clipped()
            VStack(alignment: .leading, spacing: 5) {
                Text("Clipboard").font(t.display(12)).foregroundStyle(t.text).lineLimit(1)
                row("Bank details", kind: .text, selected: true)
                row("example.com", kind: .link, selected: false)
                row("Holiday.png", kind: .image, selected: false)
            }
            .padding(9)
            .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .topLeading)
            .background(t.background)
        }
    }

    private func row(_ s: String, kind: ClipKind, selected: Bool) -> some View {
        HStack(spacing: 5) {
            RoundedRectangle(cornerRadius: 3).fill(t.tint(kind)).frame(width: 9, height: 9)
            Text(s).font(t.font(size: 9, weight: .medium)).foregroundStyle(t.text).lineLimit(1)
        }
        .frame(maxWidth: .infinity, alignment: .leading)
        .padding(.horizontal, 5).padding(.vertical, 4.5)
        .background(RoundedRectangle(cornerRadius: 5).fill(selected ? t.selection : .clear))
    }
}

// MARK: - Clipboard

private struct ClipboardSettings: View {
    @Bindable var env: AppEnvironment
    @Environment(\.theme) private var theme
    @State private var confirmClear = false

    var body: some View {
        SectionTitle(title: "History", symbol: "clock.arrow.circlepath")
        Card {
            VStack(spacing: 4) {
                SettingRow(title: "Items to keep", subtitle: "Pinned items don't count and are never removed.") {
                    HStack(spacing: 8) {
                        Picker("", selection: Bindable(env.settings).value.historyLimit) {
                            ForEach(Array(Set(AppSettings.historyPresets + [env.settings.value.historyLimit])).sorted(), id: \.self) { Text("\($0)").tag($0) }
                        }.labelsHidden().frame(width: 90)
                        Stepper("", value: Bindable(env.settings).value.historyLimit, in: 10...5000, step: 10).labelsHidden()
                    }
                }
                Divider().overlay(theme.border)
                SettingRow(title: "Items shown in the menu bar", subtitle: "Click the menu-bar icon to see them; ⌘1–9 pastes, ⌥ pastes plain text.") {
                    Picker("", selection: Bindable(env.settings).value.menuItemCount) {
                        ForEach([10, 15, 20, 30, 40, 50], id: \.self) { Text("\($0)").tag($0) }
                    }.labelsHidden().frame(width: 90)
                }
                Divider().overlay(theme.border)
                SettingRow(title: "Keep pinned items on top") {
                    Toggle("", isOn: Bindable(env.settings).value.pinnedOnTop).toggleStyle(.switch).labelsHidden()
                }
                Divider().overlay(theme.border)
                SettingRow(title: "Paste directly into the active app", subtitle: "Otherwise items are only copied and you press ⌘V.") {
                    Toggle("", isOn: Bindable(env.settings).value.pasteDirectly).toggleStyle(.switch).labelsHidden()
                }
                Divider().overlay(theme.border)
                SettingRow(title: "Clear unpinned history when quitting") {
                    Toggle("", isOn: Bindable(env.settings).value.clearUnpinnedOnQuit).toggleStyle(.switch).labelsHidden()
                }
            }
        }

        SectionTitle(title: "What to capture", symbol: "tray.and.arrow.down")
        Card {
            VStack(spacing: 4) {
                SettingRow(title: "Images", subtitle: "Screenshots and copied pictures") {
                    Toggle("", isOn: Bindable(env.settings).value.captureImages).toggleStyle(.switch).labelsHidden()
                }
                if env.settings.value.captureImages {
                    Divider().overlay(theme.border)
                    SettingRow(title: "Skip images larger than", subtitle: "Images currently use \(env.clipboard.imageBytes.byteString).") {
                        Picker("", selection: Bindable(env.settings).value.maxImageMB) {
                            ForEach([2, 5, 10, 25, 50], id: \.self) { Text("\($0) MB").tag($0) }
                        }.labelsHidden().frame(width: 90)
                    }
                }
                Divider().overlay(theme.border)
                SettingRow(title: "Files from Finder") {
                    Toggle("", isOn: Bindable(env.settings).value.captureFiles).toggleStyle(.switch).labelsHidden()
                }
                Divider().overlay(theme.border)
                SettingRow(title: "Keep formatting (rich text)", subtitle: "⇧↩ always pastes plain text.") {
                    Toggle("", isOn: Bindable(env.settings).value.captureRichText).toggleStyle(.switch).labelsHidden()
                }
            }
        }

        SectionTitle(title: "Privacy", symbol: "eye.slash")
        Card {
            VStack(alignment: .leading, spacing: 8) {
                SettingRow(title: "Sensitive data", subtitle: "Card numbers, API keys, tokens and private keys are detected automatically. Passwords copied from password managers are never saved.") {
                    Picker("", selection: Bindable(env.settings).value.sensitiveHandling) {
                        ForEach(SensitiveHandling.allCases) { Text($0.label).tag($0) }
                    }.labelsHidden().frame(width: 210)
                }
                if env.settings.value.sensitiveHandling == .expire {
                    SettingRow(title: "Delete sensitive items after") {
                        Picker("", selection: Bindable(env.settings).value.sensitiveExpirySeconds) {
                            ForEach([30, 60, 120, 300, 900, 3600], id: \.self) { s in Text(s < 60 ? "\(s) sec" : "\(s / 60) min").tag(s) }
                        }.labelsHidden().frame(width: 100)
                    }
                }
                Divider().overlay(theme.border)
                Text("Never capture from these apps").font(theme.font(size: 13, weight: .medium)).foregroundStyle(theme.text)
                AppListEditor(apps: env.settings.value.ignoredApps) { env.settings.value.ignoredApps = $0 }
            }
        }

        HStack {
            Button("Clear history…", role: .destructive) { confirmClear = true }.buttonStyle(SecondaryButtonStyle())
            Spacer()
        }
        .confirmationDialog("Clear all unpinned clipboard items?", isPresented: $confirmClear) {
            Button("Clear", role: .destructive) { env.clipboard.clear(keepPinned: true) }
        }
    }
}

// MARK: - Snippets

private struct SnippetSettings: View {
    @Bindable var env: AppEnvironment
    @Environment(\.theme) private var theme
    @State private var trigger = ""

    var body: some View {
        SectionTitle(title: "Expansion", symbol: "keyboard")
        Card {
            VStack(spacing: 4) {
                SettingRow(title: "Expand snippets while typing", subtitle: "Works in every app. Disabled automatically in password fields.") {
                    Toggle("", isOn: Bindable(env.settings).value.snippetsEnabled).toggleStyle(.switch).labelsHidden()
                }
                Divider().overlay(theme.border)
                SettingRow(title: "Trigger", subtitle: "Characters you type before a keyword. Pick something you never type by accident.") {
                    HStack(spacing: 6) {
                        TextField("///", text: $trigger)
                            .textFieldStyle(.roundedBorder).font(theme.font(size: 13, design: .monospaced)).frame(width: 70)
                            .onSubmit(applyTrigger)
                        Menu("Presets") {
                            ForEach(["///", "@@@", "--", ";;", ",,", "::", "\\\\"], id: \.self) { p in
                                Button(p) { trigger = p; applyTrigger() }
                            }
                        }.menuStyle(.borderlessButton).fixedSize()
                        Button("Apply") { applyTrigger() }.buttonStyle(SecondaryButtonStyle())
                            .disabled(trigger == env.settings.value.snippetTrigger || trigger.count < 2)
                    }
                }
                Divider().overlay(theme.border)
                SettingRow(title: "Accept suggestion with ⇥ Tab") {
                    Toggle("", isOn: Bindable(env.settings).value.acceptWithTab).toggleStyle(.switch).labelsHidden()
                }
                Divider().overlay(theme.border)
                SettingRow(title: "Accept suggestion with ↩ Return") {
                    Toggle("", isOn: Bindable(env.settings).value.acceptWithReturn).toggleStyle(.switch).labelsHidden()
                }
                Divider().overlay(theme.border)
                SettingRow(title: "Insert the snippet",
                           subtitle: "e.g. \(env.settings.value.snippetTrigger)addr — “Instantly” inserts the moment the keyword matches (when no longer keyword starts the same way).") {
                    Picker("", selection: Bindable(env.settings).value.snippetExpandMode) {
                        ForEach(SnippetExpandMode.allCases) { Text($0.label).tag($0) }
                    }.labelsHidden().frame(width: 260)
                }
            }
        }
        SectionTitle(title: "Disabled in apps", symbol: "nosign")
        Card {
            AppListEditor(apps: env.settings.value.snippetDisabledApps) { env.settings.value.snippetDisabledApps = $0 }
        }
        Card {
            VStack(alignment: .leading, spacing: 6) {
                Text("Status").font(theme.font(size: 13, weight: .medium)).foregroundStyle(theme.text)
                Label(env.engine.isRunning ? "Listening for \(env.settings.value.snippetTrigger)" : "Not running (needs Accessibility)",
                      systemImage: env.engine.isRunning ? "checkmark.circle.fill" : "xmark.circle")
                    .foregroundStyle(env.engine.isRunning ? theme.success : theme.warning).font(theme.font(size: 12))
                if !env.engine.isRunning && env.permissions.accessibilityGranted {
                    Button("Restart listener") { env.engine.restart() }.buttonStyle(SecondaryButtonStyle())
                }
            }
        }
        .onAppear { trigger = env.settings.value.snippetTrigger }
    }

    private func applyTrigger() {
        let t = trigger.trimmingCharacters(in: .whitespaces)
        guard t.count >= 2, t.count <= 6 else {
            Toast.shared.show("Trigger must be 2–6 characters", icon: "exclamationmark.triangle.fill")
            return
        }
        env.settings.value.snippetTrigger = t
        Toast.shared.show("Trigger set to \(t)")
    }
}

// MARK: - Vault

private struct VaultSettings: View {
    @Bindable var env: AppEnvironment
    @Environment(\.theme) private var theme
    @State private var current = ""
    @State private var new = ""
    @State private var confirm = ""
    @State private var message: String?
    @State private var showImport = false

    var body: some View {
        SectionTitle(title: "Unlocking", symbol: "lock")
        Card {
            VStack(spacing: 4) {
                SettingRow(title: "Quick Unlock",
                           subtitle: "Like a passkey: open the vault with \(BiometricKeyStore.hasBiometrics ? "Touch ID, " : "")your Apple Watch or your Mac login password instead of the master password.") {
                    Toggle("", isOn: Binding(get: { env.settings.value.touchIDEnabled }, set: setTouchID))
                        .toggleStyle(.switch).labelsHidden().disabled(!BiometricKeyStore.isAvailable)
                }
                if env.settings.value.touchIDEnabled {
                    Divider().overlay(theme.border)
                    SettingRow(title: "Ask for the master password once after each restart", subtitle: "Extra safety; Quick Unlock works after that.") {
                        Toggle("", isOn: Bindable(env.settings).value.requirePasswordOnLaunch).toggleStyle(.switch).labelsHidden()
                    }
                }
                Divider().overlay(theme.border)
                SettingRow(title: "Keep vault unlocked",
                           subtitle: "Never lock while you're logged in to this Mac. Convenient, but anyone using your Mac account can open your passwords.") {
                    Toggle("", isOn: Binding(get: { env.settings.value.keepVaultUnlocked }, set: setKeepUnlocked))
                        .toggleStyle(.switch).labelsHidden()
                }
                if !env.settings.value.keepVaultUnlocked {
                    Divider().overlay(theme.border)
                    SettingRow(title: "Auto-lock after inactivity") {
                        Picker("", selection: Bindable(env.settings).value.autoLockMinutes) {
                            ForEach([1, 5, 15, 30, 60, 240, 0], id: \.self) { m in Text(m == 0 ? "Never" : (m < 60 ? "\(m) min" : "\(m / 60) h")).tag(m) }
                        }.labelsHidden().frame(width: 110)
                    }
                    Divider().overlay(theme.border)
                    SettingRow(title: "Lock when Mac sleeps or screen locks") {
                        Toggle("", isOn: Bindable(env.settings).value.lockOnSleep).toggleStyle(.switch).labelsHidden()
                    }
                }
                Divider().overlay(theme.border)
                SettingRow(title: "Clear copied passwords after") {
                    Picker("", selection: Bindable(env.settings).value.clipboardClearSeconds) {
                        ForEach([10, 20, 30, 60, 90, 0], id: \.self) { s in Text(s == 0 ? "Never" : "\(s) sec").tag(s) }
                    }.labelsHidden().frame(width: 100)
                }
            }
        }

        if env.vault.isUnlocked {
            SectionTitle(title: "Change master password", symbol: "key")
            Card {
                VStack(alignment: .leading, spacing: 10) {
                    ThemedField(label: "Current", text: $current, secure: true)
                    ThemedField(label: "New", text: $new, secure: true)
                    StrengthMeter(password: new)
                    ThemedField(label: "Confirm new", text: $confirm, secure: true)
                    HStack {
                        if let message { Text(message).font(theme.font(size: 11.5)).foregroundStyle(theme.textSecondary) }
                        Spacer()
                        Button("Change password") { change() }.buttonStyle(PrimaryButtonStyle())
                            .disabled(current.isEmpty || new.count < 10 || new != confirm || env.vault.isWorking)
                    }
                }
            }

            SectionTitle(title: "Import & export", symbol: "arrow.up.arrow.down")
            Card {
                VStack(alignment: .leading, spacing: 10) {
                    Text("Import passwords exported as CSV from Chrome, Safari/Passwords, Firefox, Edge, Bitwarden, 1Password or LastPass.")
                        .font(theme.font(size: 12)).foregroundStyle(theme.textSecondary)
                    HStack {
                        Button { env.vaultImportTab = 0; env.showVaultImport = true } label: { Label("Import passwords…", systemImage: "square.and.arrow.down") }
                            .buttonStyle(SecondaryButtonStyle())
                        Button { env.vaultImportTab = 1; env.showVaultImport = true } label: { Label("Import 2FA codes…", systemImage: "qrcode.viewfinder") }
                            .buttonStyle(SecondaryButtonStyle())
                        Button { env.showQRBackup = true } label: { Label("2FA backup as QR…", systemImage: "qrcode") }
                            .buttonStyle(SecondaryButtonStyle())
                        Button { exportPlain() } label: { Label("Export unencrypted JSON…", systemImage: "exclamationmark.triangle") }
                            .buttonStyle(SecondaryButtonStyle())
                    }
                    Text("Tip: the encrypted vault is already included in every backup — see the Backup tab.")
                        .font(theme.font(size: 11)).foregroundStyle(theme.textTertiary)
                }
            }
        } else {
            Card {
                Text(env.vault.state == .missing ? "Create a vault on the Vault screen to unlock more options." : "Unlock the vault to change your master password or import passwords.")
                    .font(theme.font(size: 12)).foregroundStyle(theme.textSecondary)
            }
        }
    }

    private func setTouchID(_ on: Bool) {
        if on {
            guard env.vault.isUnlocked else {
                Toast.shared.show("Unlock the vault first", icon: "lock.fill"); return
            }
            if env.vault.storeKeyForQuickAccess() { env.settings.value.touchIDEnabled = true }
            else { Toast.shared.show("Couldn't store the key in the keychain", icon: "exclamationmark.triangle.fill") }
        } else {
            env.settings.value.touchIDEnabled = false
        }
    }

    private func setKeepUnlocked(_ on: Bool) {
        if on {
            guard env.vault.isUnlocked else {
                Toast.shared.show("Unlock the vault first", icon: "lock.fill"); return
            }
            if env.vault.storeKeyForQuickAccess() { env.settings.value.keepVaultUnlocked = true }
        } else {
            env.settings.value.keepVaultUnlocked = false
        }
    }

    private func change() {
        Task {
            do {
                try await env.vault.changePassword(current: current, new: new)
                if env.settings.value.touchIDEnabled { _ = env.vault.setTouchID(true) }
                current = ""; new = ""; confirm = ""
                message = "Master password changed."
            } catch { message = error.localizedDescription }
        }
    }

    private func importCSV() {
        let panel = NSOpenPanel()
        panel.allowedContentTypes = [.commaSeparatedText, .json, .plainText]
        guard panel.runModal() == .OK, let url = panel.url else { return }
        do {
            let items = try env.backup.importPlainVault(url)
            guard !items.isEmpty else { Toast.shared.show("No logins found in that file", icon: "exclamationmark.triangle.fill"); return }
            let n = env.vault.importItems(items, replace: false)
            Toast.shared.show("Imported \(n) items — delete the CSV now, it isn't encrypted", icon: "checkmark.circle.fill", duration: 4)
        } catch {
            Toast.shared.show(error.localizedDescription, icon: "exclamationmark.triangle.fill")
        }
    }

    private func exportPlain() {
        let alert = NSAlert()
        alert.messageText = "Export an unencrypted copy?"
        alert.informativeText = "Anyone who opens the file can read every password. Enter your master password to continue."
        let field = NSSecureTextField(frame: NSRect(x: 0, y: 0, width: 240, height: 24))
        alert.accessoryView = field
        alert.addButton(withTitle: "Export")
        alert.addButton(withTitle: "Cancel")
        alert.alertStyle = .critical
        guard alert.runModal() == .alertFirstButtonReturn else { return }
        let pw = field.stringValue
        Task {
            guard await env.vault.verify(password: pw) else {
                Toast.shared.show("Wrong master password", icon: "xmark.octagon.fill"); return
            }
            let save = NSSavePanel()
            save.nameFieldStringValue = "copia-vault-UNENCRYPTED.json"
            guard save.runModal() == .OK, let url = save.url else { return }
            do { try env.backup.exportPlainVault(to: url); Toast.shared.show("Exported — keep it safe and delete it after use", duration: 3) }
            catch { Toast.shared.show(error.localizedDescription, icon: "exclamationmark.triangle.fill") }
        }
    }
}

// MARK: - Browser

private struct BrowserSettings: View {
    @Bindable var env: AppEnvironment
    @Environment(\.theme) private var theme
    @State private var tick = 0

    var body: some View {
        SectionTitle(title: "Browser extension", symbol: "puzzlepiece.extension")
        Card {
            VStack(alignment: .leading, spacing: 12) {
                SettingRow(title: "Allow the browser extension to use the vault",
                           subtitle: "The extension talks only to this app through a local, private channel. Nothing goes to the internet.") {
                    Toggle("", isOn: Bindable(env.settings).value.browserIntegrationEnabled).toggleStyle(.switch).labelsHidden()
                }
                Divider().overlay(theme.border)
                Text("Install in Chrome (one time)").font(theme.font(size: 13, weight: .semibold)).foregroundStyle(theme.text)
                VStack(alignment: .leading, spacing: 6) {
                    step(1, "Click “Prepare extension” — the folder opens in Finder.")
                    step(2, "In Chrome, open chrome://extensions and turn on Developer mode (top right).")
                    step(3, "Click “Load unpacked” and choose the ChromeExtension folder.")
                    step(4, "Pin Copia in the toolbar. Press ⌘⇧L on a login page to fill.")
                }
                HStack {
                    Button { prepare() } label: { Label("Prepare extension", systemImage: "folder") }.buttonStyle(PrimaryButtonStyle())
                    Button { openChromeExtensions() } label: { Label("Open chrome://extensions", systemImage: "arrow.up.right.square") }
                        .buttonStyle(SecondaryButtonStyle())
                }
            }
        }
        SectionTitle(title: "Connected browsers", symbol: "link")
        Card {
            VStack(alignment: .leading, spacing: 8) {
                ForEach(NativeHostInstaller.browsers.filter(\.isInstalled)) { b in
                    HStack {
                        Text(b.name).font(theme.font(size: 12.5)).foregroundStyle(theme.text)
                        Spacer()
                        Label(b.isConnected ? "Ready" : "Not set up", systemImage: b.isConnected ? "checkmark.circle.fill" : "circle")
                            .font(theme.font(size: 11.5)).foregroundStyle(b.isConnected ? theme.success : theme.textTertiary)
                    }
                }
                if NativeHostInstaller.browsers.allSatisfy({ !$0.isInstalled }) {
                    Text("No Chromium browser found.").font(theme.font(size: 12)).foregroundStyle(theme.textSecondary)
                }
                Button("Repair connection") {
                    let done = NativeHostInstaller.installAll()
                    tick += 1
                    Toast.shared.show(done.isEmpty ? "No browsers found" : "Connected: \(done.joined(separator: ", "))")
                }.buttonStyle(SecondaryButtonStyle())
            }
            .id(tick)
        }
    }

    private func step(_ n: Int, _ text: String) -> some View {
        HStack(alignment: .top, spacing: 8) {
            Text("\(n)").font(theme.font(size: 11, weight: .bold)).foregroundStyle(theme.accentText)
                .frame(width: 18, height: 18).background(Circle().fill(theme.accent))
            Text(text).font(theme.font(size: 12)).foregroundStyle(theme.textSecondary)
        }
    }

    private func prepare() {
        NativeHostInstaller.installAll()
        if let url = NativeHostInstaller.exportExtension() {
            NSWorkspace.shared.activateFileViewerSelecting([url])
        } else {
            Toast.shared.show("Extension files are missing from the app bundle", icon: "exclamationmark.triangle.fill")
        }
    }

    private func openChromeExtensions() {
        let p = Process()
        p.executableURL = URL(fileURLWithPath: "/usr/bin/open")
        p.arguments = ["-a", "Google Chrome", "chrome://extensions"]
        try? p.run()
    }
}

// MARK: - Backup

private struct BackupSettings: View {
    @Bindable var env: AppEnvironment
    @Environment(\.theme) private var theme
    @State private var options = BackupService.RestoreOptions()
    @State private var result: String?

    var body: some View {
        SectionTitle(title: "Automatic backups", symbol: "clock.arrow.2.circlepath")
        Card {
            VStack(spacing: 4) {
                SettingRow(title: "Back up automatically", subtitle: lastBackup) {
                    Toggle("", isOn: Bindable(env.settings).value.autoBackupEnabled).toggleStyle(.switch).labelsHidden()
                }
                Divider().overlay(theme.border)
                SettingRow(title: "How often") {
                    Picker("", selection: Bindable(env.settings).value.backupFrequency) {
                        ForEach(BackupFrequency.allCases) { Text($0.label).tag($0) }
                    }.labelsHidden().frame(width: 110)
                }
                Divider().overlay(theme.border)
                SettingRow(title: "Format", subtitle: "Plain JSON files you can read, version and move.") {
                    Picker("", selection: Bindable(env.settings).value.backupMode) {
                        ForEach(BackupMode.allCases) { Text($0.label).tag($0) }
                    }.labelsHidden().frame(width: 210)
                }
                Divider().overlay(theme.border)
                SettingRow(title: "Keep the last") {
                    Picker("", selection: Bindable(env.settings).value.backupKeepCount) {
                        ForEach([3, 5, 10, 30, 90], id: \.self) { Text("\($0) backups").tag($0) }
                    }.labelsHidden().frame(width: 120)
                }
                Divider().overlay(theme.border)
                SettingRow(title: "Also save a QR backup (PDF)",
                           subtitle: "Numbered QR codes next to each JSON file — print it or keep it as photos. Holds snippets, settings, pinned clips and the vault (still encrypted).") {
                    Toggle("", isOn: Bindable(env.settings).value.qrBackupEnabled).toggleStyle(.switch).labelsHidden()
                }
                Divider().overlay(theme.border)
                SettingRow(title: "Include clipboard images", subtitle: "Makes backups much larger.") {
                    Toggle("", isOn: Bindable(env.settings).value.includeImagesInBackup).toggleStyle(.switch).labelsHidden()
                }
                Divider().overlay(theme.border)
                SettingRow(title: "Folder", subtitle: env.settings.value.backupFolder.path) {
                    HStack {
                        Button("Change…") { chooseFolder() }.buttonStyle(SecondaryButtonStyle())
                        Button("Show") {
                            AppPaths.ensureDirectory(env.settings.value.backupFolder)
                            NSWorkspace.shared.open(env.settings.value.backupFolder)
                        }.buttonStyle(SecondaryButtonStyle())
                    }
                }
            }
        }
        Text("Your vault is stored encrypted inside backups. Sensitive clipboard items are never backed up.")
            .font(theme.font(size: 11.5)).foregroundStyle(theme.textTertiary)

        SectionTitle(title: "Manual", symbol: "hand.tap")
        Card {
            HStack {
                Button { backupNow() } label: { Label("Back up now", systemImage: "externaldrive.badge.plus") }.buttonStyle(PrimaryButtonStyle())
                Button { exportTo() } label: { Label("Export to…", systemImage: "square.and.arrow.up") }.buttonStyle(SecondaryButtonStyle())
                Button { pickRestore() } label: { Label("Restore from file…", systemImage: "arrow.counterclockwise") }.buttonStyle(SecondaryButtonStyle())
                Button { env.showQRRestore = true } label: { Label("Restore from QR backup…", systemImage: "qrcode.viewfinder") }.buttonStyle(SecondaryButtonStyle())
                Spacer()
            }
        }
        if let result { Text(result).font(theme.font(size: 12)).foregroundStyle(theme.textSecondary) }

        if let b = env.pendingRestore {
            SectionTitle(title: "Restore", symbol: "arrow.counterclockwise")
            Card {
                VStack(alignment: .leading, spacing: 10) {
                    Text("Backup from \(b.createdAt.formatted(date: .abbreviated, time: .shortened)) contains: \(b.sections.joined(separator: ", "))")
                        .font(theme.font(size: 12)).foregroundStyle(theme.text)
                    HStack(spacing: 14) {
                        if b.clipboard != nil { Toggle("Clipboard", isOn: $options.clipboard) }
                        if b.snippets != nil { Toggle("Snippets", isOn: $options.snippets) }
                        if b.vault != nil { Toggle("Vault", isOn: $options.vault) }
                        if b.settings != nil { Toggle("Settings", isOn: $options.settings) }
                    }.toggleStyle(.checkbox)
                    Picker("", selection: $options.replace) {
                        Text("Merge with what I have").tag(false)
                        Text("Replace what I have").tag(true)
                    }.pickerStyle(.radioGroup).labelsHidden()
                    if b.vault != nil && options.vault && !options.replace && env.vault.state != .missing {
                        ThemedField(label: "Master password of the backed-up vault", text: $options.vaultPassword, secure: true)
                        if !env.vault.isUnlocked {
                            Text("Unlock your current vault first to merge.").font(theme.font(size: 11)).foregroundStyle(theme.warning)
                        }
                    }
                    HStack {
                        Spacer()
                        Button("Cancel") { env.pendingRestore = nil }.buttonStyle(SecondaryButtonStyle())
                        Button("Restore") { restore(b) }.buttonStyle(PrimaryButtonStyle())
                    }
                }
            }
        }
    }

    private var lastBackup: String {
        if let d = env.settings.value.lastBackupAt { return "Last backup \(d.formatted(.relative(presentation: .named)))" }
        return "No backup yet"
    }

    private func chooseFolder() {
        let p = NSOpenPanel()
        p.canChooseDirectories = true; p.canChooseFiles = false; p.canCreateDirectories = true
        if p.runModal() == .OK, let url = p.url { env.settings.value.backupFolderPath = url.path }
    }

    private func backupNow() {
        do {
            let url = try env.backup.runBackup()
            result = "Saved \(url.lastPathComponent)"
            NSWorkspace.shared.activateFileViewerSelecting([url])
        } catch { result = "Backup failed: \(error.localizedDescription)" }
    }

    private func exportTo() {
        let p = NSOpenPanel()
        p.canChooseDirectories = true; p.canChooseFiles = false; p.canCreateDirectories = true
        p.prompt = "Export Here"
        guard p.runModal() == .OK, let folder = p.url else { return }
        do {
            let url = try env.backup.runBackup(to: folder)
            result = "Exported \(url.lastPathComponent)"
            NSWorkspace.shared.activateFileViewerSelecting([url])
        } catch { result = "Export failed: \(error.localizedDescription)" }
    }

    private func pickRestore() {
        let p = NSOpenPanel()
        p.allowedContentTypes = [.json]
        p.directoryURL = env.settings.value.backupFolder
        guard p.runModal() == .OK, let url = p.url else { return }
        do {
            env.pendingRestore = try env.backup.read(url)
            options = BackupService.RestoreOptions()
            result = nil
        } catch { result = "That doesn't look like a Copia backup." }
    }

    private func restore(_ b: CopiaBackup) {
        Task {
            do {
                result = try await env.backup.restore(b, options: options)
                env.pendingRestore = nil
            } catch { result = error.localizedDescription }
        }
    }
}

// MARK: - About

private struct AboutSettings: View {
    let env: AppEnvironment
    @Environment(\.theme) private var theme

    var body: some View {
        HStack(spacing: 16) {
            AppLogo(size: 72)
            VStack(alignment: .leading, spacing: 4) {
                Text("Copia").font(theme.font(size: 24, weight: .bold, design: .rounded)).foregroundStyle(theme.text)
                Text("Version \(Bundle.main.object(forInfoDictionaryKey: "CFBundleShortVersionString") as? String ?? "1.0")")
                    .font(theme.font(size: 12)).foregroundStyle(theme.textSecondary)
                Text("Clipboard history, snippets and a password vault — 100% local.").font(theme.font(size: 12)).foregroundStyle(theme.textSecondary)
            }
        }
        Card {
            VStack(alignment: .leading, spacing: 8) {
                Text("Your data").font(theme.font(size: 13, weight: .semibold)).foregroundStyle(theme.text)
                Text(AppPaths.root.path).font(theme.font(size: 11.5, design: .monospaced)).foregroundStyle(theme.textSecondary).textSelection(.enabled)
                Text("Storage used: \(AppPaths.directorySize(AppPaths.root).byteString)").font(theme.font(size: 11.5)).foregroundStyle(theme.textTertiary)
                Button("Show in Finder") { NSWorkspace.shared.open(AppPaths.root) }.buttonStyle(SecondaryButtonStyle())
            }
        }
        Card {
            VStack(alignment: .leading, spacing: 6) {
                Text("Keyboard cheatsheet").font(theme.font(size: 13, weight: .semibold)).foregroundStyle(theme.text)
                ForEach(cheats, id: \.0) { k, v in
                    HStack { Text(k).font(theme.font(size: 12, design: .monospaced)).foregroundStyle(theme.accent).frame(width: 110, alignment: .leading)
                        Text(v).font(theme.font(size: 12)).foregroundStyle(theme.textSecondary) }
                }
            }
        }
        Button("Show welcome tour again") { env.showOnboarding = true }.buttonStyle(SecondaryButtonStyle())
    }

    private var cheats: [(String, String)] {
        let s = env.settings.value
        return [
            (s.hotkeyClipboard.display, "Clipboard history"),
            (s.hotkeySnippets.display, "Snippets"),
            (s.hotkeyVault.display, "Vault"),
            ("↩ / ⇧↩", "Paste / paste plain text"),
            ("⌘1 … ⌘9", "Paste item 1–9"),
            ("⌘P · ⌘⌫", "Pin · delete"),
            ("⌘K", "All actions (transforms, OCR, …)"),
            ("⇥", "Switch Clipboard / Snippets / Vault"),
            ("\(s.snippetTrigger)keyword ⇥", "Expand a snippet anywhere")
        ]
    }
}
