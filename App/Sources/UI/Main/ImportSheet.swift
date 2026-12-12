import SwiftUI
import AppKit
import UniformTypeIdentifiers

/// One place to bring data in: passwords exported from Google / Chrome / Apple / Firefox / Edge / other
/// managers, and 2FA codes from Google Authenticator (QR) or otpauth links.
struct ImportSheet: View {
    @Bindable var env: AppEnvironment
    @Environment(\.theme) private var theme
    @Environment(\.dismiss) private var dismiss

    var body: some View {
        VStack(spacing: 0) {
            HStack {
                Text("Import into Copia").font(theme.display(20)).foregroundStyle(theme.text)
                    .textCase(theme.displayUppercase ? .uppercase : nil)
                Spacer()
                Picker("", selection: $env.vaultImportTab) {
                    Text("Passwords").tag(0)
                    Text("2FA codes").tag(1)
                }
                .pickerStyle(.segmented).labelsHidden().frame(width: 220)
            }
            .padding(20)
            Rectangle().fill(theme.border).frame(height: 1)
            Group {
                if !env.vault.isUnlocked {
                    EmptyState(symbol: "lock.fill", title: env.vault.state == .missing ? "Create your vault first" : "Unlock your vault first",
                               message: "Imported items are encrypted into your vault.")
                } else if env.vaultImportTab == 0 {
                    PasswordImportPane(env: env)
                } else {
                    AuthenticatorImportPane(env: env)
                }
            }
            .frame(maxWidth: .infinity, maxHeight: .infinity)
            Rectangle().fill(theme.border).frame(height: 1)
            HStack {
                Label("Everything stays on this Mac.", systemImage: "lock.shield").font(theme.font(size: 11.5)).foregroundStyle(theme.textTertiary)
                Spacer()
                Button("Done") { dismiss() }.buttonStyle(PrimaryButtonStyle()).keyboardShortcut(.defaultAction)
            }
            .padding(16)
        }
        .frame(width: 720, height: 600)
        .background(ThemedBackdrop())
    }
}

// MARK: - Passwords

private struct Source: Identifiable {
    let id: String
    let name: String
    let symbol: String
    let steps: String
    let open: (() -> Void)?
    let openLabel: String
}

private struct PasswordImportPane: View {
    let env: AppEnvironment
    @Environment(\.theme) private var theme
    @State private var selected = "google"
    @State private var found: [VaultItem] = []
    @State private var file: URL?
    @State private var result: String?
    @State private var dropTargeted = false

    private var sources: [Source] {
        [
            Source(id: "google", name: "Google Password Manager", symbol: "g.circle",
                   steps: "1. Click “Open Google Passwords” (sign in if asked).\n2. Click Export passwords → Export, and confirm with your Google password.\n3. A file “Google Passwords.csv” is downloaded — drop it below.",
                   open: { openInChrome("https://passwords.google.com/options") }, openLabel: "Open Google Passwords"),
            Source(id: "chrome", name: "Chrome", symbol: "globe",
                   steps: "1. Click “Open Chrome password settings”.\n2. Under Export passwords, click Download file and confirm with your Mac password.\n3. Drop the downloaded .csv below.",
                   open: { openInChrome("chrome://password-manager/settings") }, openLabel: "Open Chrome password settings"),
            Source(id: "apple", name: "Apple Passwords / Safari", symbol: "apple.logo",
                   steps: "1. Open the Passwords app (or Safari → Settings → Passwords).\n2. Choose File → Export All Passwords to File…\n3. Drop the .csv below.",
                   open: { openApp("com.apple.Passwords") }, openLabel: "Open Passwords app"),
            Source(id: "firefox", name: "Firefox", symbol: "flame",
                   steps: "1. Open about:logins in Firefox.\n2. Click ⋯ → Export Passwords…\n3. Drop the .csv below.", open: nil, openLabel: ""),
            Source(id: "edge", name: "Microsoft Edge", symbol: "e.circle",
                   steps: "1. Open edge://wallet/passwords in Edge.\n2. Click ⋯ → Export passwords.\n3. Drop the .csv below.", open: nil, openLabel: ""),
            Source(id: "other", name: "Bitwarden · 1Password · LastPass", symbol: "key.horizontal",
                   steps: "Export your vault as CSV from the app's settings (Bitwarden: Tools → Export vault → .csv · 1Password: File → Export → CSV · LastPass: Advanced → Export), then drop it below.",
                   open: nil, openLabel: "")
        ]
    }

    var body: some View {
        HStack(alignment: .top, spacing: 0) {
            VStack(alignment: .leading, spacing: 2) {
                ForEach(sources) { s in
                    HStack(spacing: 8) {
                        Image(systemName: s.symbol).frame(width: 18).foregroundStyle(selected == s.id ? theme.accent : theme.textSecondary)
                        Text(s.name).font(theme.font(size: 12.5, weight: selected == s.id ? .semibold : .regular)).foregroundStyle(theme.text)
                        Spacer()
                    }
                    .rowChrome(selected: selected == s.id)
                    .onTapGesture { selected = s.id }
                }
                Spacer()
            }
            .padding(10)
            .frame(width: 230)
            Rectangle().fill(theme.border).frame(width: 1)
            VStack(alignment: .leading, spacing: 14) {
                if let s = sources.first(where: { $0.id == selected }) {
                    Text(s.name).font(theme.display(16, .semibold)).foregroundStyle(theme.text)
                    Text(s.steps).font(theme.font(size: 12.5)).foregroundStyle(theme.textSecondary).lineSpacing(4)
                        .fixedSize(horizontal: false, vertical: true)
                    if let open = s.open {
                        Button { open() } label: { Label(s.openLabel, systemImage: "arrow.up.right.square") }
                            .buttonStyle(SecondaryButtonStyle())
                    }
                }
                dropZone
                if !found.isEmpty {
                    HStack {
                        Text("Found \(found.count) logins\(file.map { " in \($0.lastPathComponent)" } ?? "")")
                            .font(theme.font(size: 12.5, weight: .semibold)).foregroundStyle(theme.text)
                        Spacer()
                        Button("Import \(found.count)") { importFound() }.buttonStyle(PrimaryButtonStyle())
                    }
                }
                if let result {
                    Text(result).font(theme.font(size: 12)).foregroundStyle(theme.textSecondary).fixedSize(horizontal: false, vertical: true)
                    if let file, FileManager.default.fileExists(atPath: file.path) {
                        Button { trash(file) } label: { Label("Move the exported file to Trash", systemImage: "trash") }
                            .buttonStyle(SecondaryButtonStyle())
                    }
                }
                Spacer()
            }
            .padding(18)
        }
    }

    private var dropZone: some View {
        VStack(spacing: 8) {
            Image(systemName: "doc.badge.arrow.up").font(theme.font(size: 26)).foregroundStyle(theme.accent)
            Text("Drop the exported .csv here").font(theme.font(size: 13, weight: .medium)).foregroundStyle(theme.text)
            Button("Choose file…") { choose() }.buttonStyle(SecondaryButtonStyle())
        }
        .frame(maxWidth: .infinity).padding(.vertical, 22)
        .background(RoundedRectangle(cornerRadius: theme.cardRadius)
            .strokeBorder(dropTargeted ? theme.accent : theme.border, style: StrokeStyle(lineWidth: 1.5, dash: [6, 4])))
        .onDrop(of: [.fileURL], isTargeted: $dropTargeted) { providers in
            guard let p = providers.first else { return false }
            _ = p.loadObject(ofClass: URL.self) { url, _ in
                if let url { DispatchQueue.main.async { load(url) } }
            }
            return true
        }
    }

    private func choose() {
        let panel = NSOpenPanel()
        panel.allowedContentTypes = [.commaSeparatedText, .plainText, .json]
        panel.directoryURL = FileManager.default.urls(for: .downloadsDirectory, in: .userDomainMask).first
        if panel.runModal() == .OK, let url = panel.url { load(url) }
    }

    private func load(_ url: URL) {
        file = url
        result = nil
        found = (try? env.backup.importPlainVault(url)) ?? []
        if found.isEmpty { result = "No logins found in \(url.lastPathComponent). Make sure it's the exported .csv file." }
    }

    private func importFound() {
        let n = env.vault.importItems(found, replace: false)
        result = "Imported \(n) new item\(n == 1 ? "" : "s") (duplicates skipped). The exported file isn't encrypted — delete it now."
        found = []
    }

    private func trash(_ url: URL) {
        NSWorkspace.shared.recycle([url]) { _, _ in }
        result = "Moved \(url.lastPathComponent) to the Trash."
        file = nil
    }

    private func openInChrome(_ url: String) {
        let p = Process()
        p.executableURL = URL(fileURLWithPath: "/usr/bin/open")
        p.arguments = ["-a", "Google Chrome", url]
        if (try? p.run()) == nil, let u = URL(string: url) { NSWorkspace.shared.open(u) }
    }

    private func openApp(_ bundleID: String) {
        if let url = NSWorkspace.shared.urlForApplication(withBundleIdentifier: bundleID) {
            NSWorkspace.shared.openApplication(at: url, configuration: .init())
        }
    }
}

// MARK: - Google Authenticator / 2FA

private struct AuthenticatorImportPane: View {
    let env: AppEnvironment
    @Environment(\.theme) private var theme
    @State private var accounts: [OTPAccount] = []
    @State private var picked: Set<UUID> = []
    @State private var scanning = false
    @State private var message: String?
    @State private var pasteText = ""

    var body: some View {
        HStack(alignment: .top, spacing: 0) {
            VStack(alignment: .leading, spacing: 12) {
                Text("From Google Authenticator").font(theme.display(16, .semibold)).foregroundStyle(theme.text)
                Text("""
                1. On your phone open Google Authenticator.
                2. Tap ☰ (Android) or ⋯ (iPhone) → Transfer accounts → Export accounts.
                3. Select the accounts → Next. A QR code appears (several if you have many).
                4. Scan it with your Mac's camera below — or photograph it with another device and choose the photo.
                """).font(theme.font(size: 12)).foregroundStyle(theme.textSecondary).lineSpacing(3)
                    .fixedSize(horizontal: false, vertical: true)

                if scanning {
                    CameraScannerView(onPayload: add, onError: { message = $0; scanning = false })
                        .frame(height: 200)
                        .clipShape(RoundedRectangle(cornerRadius: theme.cardRadius))
                        .overlay(RoundedRectangle(cornerRadius: theme.cardRadius).stroke(theme.accent, lineWidth: 2))
                    Button("Stop camera") { scanning = false }.buttonStyle(SecondaryButtonStyle())
                } else {
                    HStack {
                        Button { scanning = true } label: { Label("Scan with camera", systemImage: "camera.viewfinder") }
                            .buttonStyle(PrimaryButtonStyle())
                        Button { chooseImages() } label: { Label("Choose image…", systemImage: "photo") }
                            .buttonStyle(SecondaryButtonStyle())
                        Button { pasteClipboard() } label: { Label("Paste", systemImage: "doc.on.clipboard") }
                            .buttonStyle(SecondaryButtonStyle())
                    }
                }
                Text("Other apps (2FAS, Aegis, Authy-exported links, websites): paste otpauth:// links here").font(theme.font(size: 11)).foregroundStyle(theme.textTertiary)
                HStack {
                    TextField("otpauth://… or otpauth-migration://…", text: $pasteText)
                        .textFieldStyle(.roundedBorder).font(theme.font(size: 11.5, design: .monospaced))
                        .onSubmit { addText(pasteText); pasteText = "" }
                    Button("Add") { addText(pasteText); pasteText = "" }.buttonStyle(SecondaryButtonStyle())
                }
                if let message { Text(message).font(theme.font(size: 11.5)).foregroundStyle(theme.warning).fixedSize(horizontal: false, vertical: true) }
                Spacer()
            }
            .padding(18)
            .frame(width: 380)
            Rectangle().fill(theme.border).frame(width: 1)
            VStack(alignment: .leading, spacing: 8) {
                HStack {
                    Text(accounts.isEmpty ? "Accounts" : "\(accounts.count) accounts found").font(theme.font(size: 12.5, weight: .semibold)).foregroundStyle(theme.text)
                    Spacer()
                    if !accounts.isEmpty {
                        Button("Import \(picked.count)") { importPicked() }.buttonStyle(PrimaryButtonStyle()).disabled(picked.isEmpty)
                    }
                }
                if accounts.isEmpty {
                    EmptyState(symbol: "qrcode.viewfinder", title: "Scan an export QR", message: "Accounts appear here before anything is saved.")
                } else {
                    ScrollView {
                        VStack(spacing: 2) {
                            ForEach(accounts) { a in
                                HStack(spacing: 8) {
                                    Image(systemName: picked.contains(a.id) ? "checkmark.square.fill" : "square")
                                        .foregroundStyle(picked.contains(a.id) ? theme.accent : theme.textTertiary)
                                    VStack(alignment: .leading, spacing: 1) {
                                        Text(a.issuer.isEmpty ? a.name : a.issuer).font(theme.font(size: 12.5, weight: .medium)).foregroundStyle(theme.text)
                                        Text(a.isHOTP ? "\(a.name) · counter-based (HOTP) — not supported" : a.name)
                                            .font(theme.font(size: 10.5)).foregroundStyle(a.isHOTP ? theme.warning : theme.textTertiary)
                                    }
                                    Spacer()
                                }
                                .rowChrome(selected: false)
                                .onTapGesture {
                                    guard !a.isHOTP else { return }
                                    if picked.contains(a.id) { picked.remove(a.id) } else { picked.insert(a.id) }
                                }
                            }
                        }
                    }
                }
            }
            .padding(18)
        }
    }

    private func add(_ payload: String) { addText(payload) }

    private func addText(_ text: String) {
        let parsed = OTPMigration.parse(text)
        guard !parsed.isEmpty else {
            if !text.trimmingCharacters(in: .whitespaces).isEmpty { message = "That QR / link isn't a 2FA export." }
            return
        }
        var added = 0
        for a in parsed where !accounts.contains(a) {
            accounts.append(a)
            if !a.isHOTP { picked.insert(a.id) }
            added += 1
        }
        message = added > 0 ? "Added \(added) account\(added == 1 ? "" : "s"). Scan the next QR if Authenticator shows more." : "Already added."
    }

    private func chooseImages() {
        let panel = NSOpenPanel()
        panel.allowedContentTypes = [.image]
        panel.allowsMultipleSelection = true
        guard panel.runModal() == .OK else { return }
        Task {
            for url in panel.urls {
                if let img = NSImage(contentsOf: url) { for p in await QRReader.payloads(in: img) { addText(p) } }
            }
            if accounts.isEmpty { message = "No 2FA QR code found in those images." }
        }
    }

    private func pasteClipboard() {
        let pb = NSPasteboard.general
        if let s = pb.string(forType: .string), s.contains("otpauth") { addText(s); return }
        if let data = pb.data(forType: .png) ?? pb.data(forType: .tiff), let img = NSImage(data: data) {
            Task { for p in await QRReader.payloads(in: img) { addText(p) } }
            return
        }
        message = "Copy a QR image or an otpauth:// link first."
    }

    private func importPicked() {
        let chosen = accounts.filter { picked.contains($0.id) }
        let n = env.vault.importOTP(chosen)
        message = "Imported \(n) code\(n == 1 ? "" : "s") into Vault → Authenticator. Press \(env.settings.value.hotkeyCodes.display) anywhere to type one."
        accounts.removeAll { picked.contains($0.id) }
        picked.removeAll()
    }
}
