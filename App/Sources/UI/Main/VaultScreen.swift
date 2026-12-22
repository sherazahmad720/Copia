import SwiftUI
import AppKit
import UniformTypeIdentifiers

enum VaultCategory: Hashable, Identifiable {
    case all, favorites, codes, kind(VaultItemKind), security, tag(String)
    var id: String {
        switch self {
        case .tag(let t): return "tag-" + t
        case .codes: return "codes"
        case .all: return "all"
        case .favorites: return "fav"
        case .kind(let k): return k.rawValue
        case .security: return "security"
        }
    }
    var label: String {
        switch self {
        case .tag(let t): return t
        case .codes: return "Authenticator"
        case .all: return "All items"
        case .favorites: return "Favorites"
        case .kind(let k): return k.plural
        case .security: return "Password health"
        }
    }
    var symbol: String {
        switch self {
        case .tag: return "number"
        case .codes: return "ellipsis.rectangle"
        case .all: return "tray.full"
        case .favorites: return "star"
        case .kind(let k): return k.symbol
        case .security: return "checkmark.shield"
        }
    }
}

struct VaultScreen: View {
    @Bindable var env: AppEnvironment

    var body: some View {
        switch env.vault.state {
        case .missing: VaultSetupView(env: env)
        case .locked: VaultLockView(env: env)
        case .unlocked: VaultUnlockedView(env: env)
        }
    }
}

// MARK: - Setup

private struct VaultSetupView: View {
    let env: AppEnvironment
    @Environment(\.theme) private var theme
    @State private var password = ""
    @State private var confirm = ""
    @State private var acknowledged = false
    @State private var error: String?

    private var valid: Bool {
        password.count >= 10 && password == confirm && acknowledged && PasswordStrength.evaluate(password).score >= 2
    }

    var body: some View {
        ScrollView {
            VStack(spacing: 22) {
                Magpie(pose: .key, height: 120).padding(.top, 40)
                VStack(spacing: 6) {
                    Text("Create your vault").font(theme.font(size: 24, weight: .bold, design: .rounded)).foregroundStyle(theme.text)
                    Text("Passwords, one-time codes, cards and secure notes — encrypted with AES-256 and stored only on this Mac.")
                        .font(theme.font(size: 13)).foregroundStyle(theme.textSecondary).multilineTextAlignment(.center)
                        .frame(maxWidth: 440)
                }
                Card(padding: 20) {
                    VStack(alignment: .leading, spacing: 14) {
                        ThemedField(label: "Master password", text: $password, placeholder: "At least 10 characters", secure: true)
                        StrengthMeter(password: password)
                        ThemedField(label: "Confirm", text: $confirm, placeholder: "Type it again", secure: true)
                        if !confirm.isEmpty && confirm != password {
                            Text("Passwords don't match").font(theme.font(size: 11)).foregroundStyle(theme.danger)
                        }
                        Toggle(isOn: $acknowledged) {
                            Text("I understand Copia cannot recover this password. If I forget it, the vault is lost.")
                                .font(theme.font(size: 12)).foregroundStyle(theme.textSecondary)
                        }
                        .toggleStyle(.checkbox)
                        HStack {
                            Button("Suggest a passphrase") {
                                var o = GeneratorOptions(); o.mode = .passphrase; o.words = 5
                                let p = PasswordGenerator.generate(o)
                                password = p; confirm = ""
                                Toast.shared.show("Click the eye to see it, write it down, then type it in Confirm", icon: "pencil", duration: 3.5)
                            }
                            .buttonStyle(SecondaryButtonStyle())
                            Spacer()
                            if env.vault.isWorking { ProgressView().controlSize(.small) }
                            Button("Create vault") { create() }.buttonStyle(PrimaryButtonStyle()).disabled(!valid || env.vault.isWorking)
                        }
                        if let error { Text(error).font(theme.font(size: 11.5)).foregroundStyle(theme.danger) }
                    }
                }
                .frame(width: 460)
                Text("Tip: a passphrase of 5 random words is both strong and easy to remember.")
                    .font(theme.font(size: 11.5)).foregroundStyle(theme.textTertiary)
            }
            .frame(maxWidth: .infinity)
        }
    }

    private func create() {
        Task {
            do { try await env.vault.create(password: password); password = ""; confirm = "" }
            catch { self.error = error.localizedDescription }
        }
    }
}

// MARK: - Lock

private struct VaultLockView: View {
    let env: AppEnvironment
    @Environment(\.theme) private var theme
    @State private var password = ""
    @State private var error: String?
    @State private var shake = false
    @FocusState private var focused: Bool

    var body: some View {
        VStack(spacing: 18) {
            Spacer()
            Magpie(pose: env.vault.isWorking ? .alert : .sleep, height: 130)
            Text("Vault locked").font(theme.font(size: 22, weight: .bold, design: .rounded)).foregroundStyle(theme.text)
            HStack(spacing: 8) {
                SecureField("Master password", text: $password)
                    .textFieldStyle(.plain).font(theme.font(size: 14))
                    .padding(.horizontal, 12).padding(.vertical, 9)
                    .background(RoundedRectangle(cornerRadius: theme.buttonRadius).fill(theme.elevated))
                    .overlay(RoundedRectangle(cornerRadius: theme.buttonRadius).stroke(error == nil ? theme.border : theme.danger))
                    .focused($focused)
                    .onSubmit(unlock)
                    .frame(width: 280)
                    .offset(x: shake ? 8 : 0)
                Button(action: unlock) { Image(systemName: "arrow.right") }
                    .buttonStyle(PrimaryButtonStyle()).disabled(password.isEmpty || env.vault.isWorking)
            }
            if env.vault.isWorking { ProgressView().controlSize(.small) }
            if let error { Text(error).font(theme.font(size: 12)).foregroundStyle(theme.danger) }
            quickUnlockOptions
            Button("Don't want to unlock every time? Keep the vault unlocked…") { env.openSettings(.vault) }
                .buttonStyle(.plain).font(theme.font(size: 11.5, weight: .medium)).foregroundStyle(theme.accent)
            Spacer()
            Text("Locks automatically after \(env.settings.value.autoLockMinutes) min of inactivity and when your Mac sleeps.")
                .font(theme.font(size: 11, weight: .medium)).foregroundStyle(.white).padding(.bottom, 16)
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity)
        .background(alignment: .bottom) { Landscape(faded: true).frame(height: 150) }
        .onAppear {
            focused = true
            if env.vault.canUseBiometrics { Task { _ = await env.vault.unlockWithBiometrics() } }
        }
    }

    /// Always offers a biometric way in (Touch ID / Apple Watch / Mac password — passkey-style), or one click to set it up.
    @ViewBuilder private var quickUnlockOptions: some View {
        let s = env.settings.value
        let name = BiometricKeyStore.biometryName
        if env.vault.canUseBiometrics {
            Button { Task { _ = await env.vault.unlockWithBiometrics() } } label: { Label("Unlock with \(name)", systemImage: "touchid") }
                .buttonStyle(PrimaryButtonStyle())
        } else if BiometricKeyStore.isAvailable {
            if s.touchIDEnabled && BiometricKeyStore.hasStoredKey && s.requirePasswordOnLaunch {
                // Blocked only by "Require master password after restart".
                Button {
                    env.settings.value.requirePasswordOnLaunch = false
                    Task { _ = await env.vault.unlockWithBiometrics() }
                } label: { Label("Unlock with \(name)", systemImage: "touchid") }
                .buttonStyle(PrimaryButtonStyle())
                Text("Copia restarted, and your settings ask for the master password once after a restart. Unlocking with \(name) turns that off.")
                    .font(theme.font(size: 11)).foregroundStyle(theme.textTertiary).multilineTextAlignment(.center).frame(maxWidth: 380)
            } else if s.touchIDEnabled {
                Text("Enter your master password once more to set up \(name) again.")
                    .font(theme.font(size: 11)).foregroundStyle(theme.textTertiary)
            } else {
                Button { env.settings.value.touchIDEnabled = true; focused = true } label: {
                    Label("Turn on \(name) unlock", systemImage: "touchid")
                }
                .buttonStyle(SecondaryButtonStyle())
                .help("Enter your master password once — after that, \(name) unlocks the vault")
            }
        }
    }

    private func unlock() {
        guard !password.isEmpty else { return }
        Task {
            do {
                try await env.vault.unlock(password: password)
                password = ""; error = nil
            } catch {
                self.error = error.localizedDescription
                withAnimation(.default.repeatCount(3, autoreverses: true).speed(4)) { shake.toggle() }
                shake = false
            }
        }
    }
}

// MARK: - Unlocked

private struct VaultUnlockedView: View {
    @Bindable var env: AppEnvironment
    @Environment(\.theme) private var theme
    @State private var category: VaultCategory = .all
    @State private var query = ""
    @State private var showGenerator = false
    @FocusState private var searchFocused: Bool
    @FocusState private var listFocused: Bool

    private var items: [VaultItem] {
        _ = env.vault.revision
        let base: [VaultItem]
        switch category {
        case .all: base = env.vault.items
        case .favorites: base = env.vault.items.filter(\.favorite)
        case .codes: base = env.vault.items.filter(\.hasTOTP)
        case .tag(let t): base = env.vault.items.filter { $0.tags.contains(t) }
        case .kind(let k): base = env.vault.items.filter { $0.kind == k }
        case .security:
            let h = env.vault.health
            let ids = Set((h.weak + h.reused + h.old).map(\.id))
            base = env.vault.items.filter { ids.contains($0.id) }
        }
        return base.filter { $0.matches(query) }
            .sorted { $0.title.localizedCaseInsensitiveCompare($1.title) == .orderedAscending }
    }

    var body: some View {
        VStack(spacing: 0) {
            ScreenHeader(title: "Vault", subtitle: "\(env.vault.items.count) items · encrypted on this Mac") {
                Button { showGenerator = true } label: { Label("Generator", systemImage: "die.face.5") }
                    .buttonStyle(SecondaryButtonStyle())
                    .popover(isPresented: $showGenerator) {
                        GeneratorView(env: env, onUse: nil).frame(width: 380).padding(16)
                            .environment(\.theme, theme)
                    }
                Button {
                    NativeMenu.show(VaultItemKind.allCases.map { k in
                        NativeMenu.Item(title: "New \(k.label)", symbol: k.symbol) { newItem(k) }
                    })
                } label: {
                    HStack(spacing: 6) {
                        Image(systemName: "plus")
                        Text("New item")
                        Image(systemName: "chevron.down").font(theme.font(size: 9, weight: .bold))
                    }
                }
                .buttonStyle(PrimaryButtonStyle())
                Button { env.showVaultImport = true } label: { Label("Import", systemImage: "square.and.arrow.down") }
                    .buttonStyle(SecondaryButtonStyle())
                    .help("Bring in passwords from Google, Chrome, Apple Passwords… or 2FA codes from Google Authenticator")
                if !env.settings.value.keepVaultUnlocked {
                    IconButton(symbol: "lock.fill", help: "Lock now") { env.vault.lock() }
                }
            }
            HStack(spacing: 0) {
                categories.frame(width: 178)
                Rectangle().fill(theme.border).frame(width: 1)
                if category == .codes {
                    AuthenticatorGrid(env: env, query: $query).frame(maxWidth: .infinity)
                } else {
                    listView.frame(width: 270)
                    Rectangle().fill(theme.border).frame(width: 1)
                    detail.frame(minWidth: 0, maxWidth: .infinity, maxHeight: .infinity)
                }
            }
            .overlay(Rectangle().fill(theme.border).frame(height: 1), alignment: .top)
        }
        .onChange(of: env.searchToken) { _, _ in searchFocused = true }
        .onChange(of: env.vaultTagFilter) { _, tag in
            if let tag { category = .tag(tag); env.vaultTagFilter = nil }
        }
        .onChange(of: env.vaultShowAllForDraft) { _, show in
            if show { category = .all; env.vaultShowAllForDraft = false }
        }
    }

    private func newItem(_ k: VaultItemKind) {
        env.selectedVaultID = nil
        var item = VaultItem(kind: k, title: "")
        if k == .login { item.password = PasswordGenerator.generate(env.settings.value.generator) }
        env.vaultDraft = item
    }

    private var categories: some View {
        let health = env.vault.health
        let tags = env.vault.tagCounts
        return ScrollView {
        VStack(alignment: .leading, spacing: 2) {
            ForEach([VaultCategory.all, .favorites, .codes, .kind(.login), .kind(.note), .kind(.card), .security]) { c in
                categoryButton(c, count: count(for: c, health: health))
            }
            HStack {
                SectionTitle(title: "Tags")
                Spacer()
                IconButton(symbol: "plus", help: "Tag the selected item", size: 11) { promptNewTag() }
            }
            .padding(.top, 14).padding(.horizontal, 6)
            if tags.isEmpty {
                Text("Add tags like work, bank or family to any item, then filter here.")
                    .font(theme.font(size: 11)).foregroundStyle(theme.textTertiary).padding(.horizontal, 10).padding(.top, 2)
            }
            ForEach(tags, id: \.tag) { entry in
                categoryButton(.tag(entry.tag), count: entry.count)
                    .contextMenu {
                        Button("Rename “\(entry.tag)”…") { renameTag(entry.tag) }
                        Button("Delete tag (items stay)", role: .destructive) {
                            if category == .tag(entry.tag) { category = .all }
                            env.vault.deleteTag(entry.tag)
                        }
                    }
            }
        }
        .padding(8)
        }
        .background(theme.sidebar.opacity(0.5))
    }

    private func categoryButton(_ c: VaultCategory, count: Int) -> some View {
                Button { category = c } label: {
                    HStack(spacing: 8) {
                        Image(systemName: c.symbol).frame(width: 16).foregroundStyle(category == c ? theme.accent : theme.textSecondary)
                        Text(c.label).font(theme.font(size: 12.5, weight: category == c ? .semibold : .regular)).foregroundStyle(theme.text)
                            .lineLimit(1).minimumScaleFactor(0.9)
                        Spacer(minLength: 2)
                        Text("\(count)").font(theme.font(size: 11, design: .rounded))
                            .foregroundStyle(c == .security && count > 0 ? theme.warning : theme.textTertiary)
                    }
                    .padding(.horizontal, 10).padding(.vertical, 7)
                    .background(RoundedRectangle(cornerRadius: theme.rowRadius).fill(category == c ? theme.selection : .clear))
                    .contentShape(Rectangle())
                }
                .buttonStyle(.plain)
    }

    private func promptNewTag() {
        guard let id = env.selectedVaultID else {
            Toast.shared.show("Select an item first, or add tags in the item editor", icon: "number"); return
        }
        if let t = askText(title: "Add a tag", message: "e.g. work, bank, family, social", value: "") { env.vault.addTag(t, to: [id]) }
    }

    private func renameTag(_ old: String) {
        guard let t = askText(title: "Rename tag", message: "Every item tagged “\(old)” is updated.", value: old) else { return }
        env.vault.renameTag(old, to: t)
        if category == .tag(old) { category = .tag(VaultStore.normalizeTag(t)) }
    }

    private func count(for c: VaultCategory, health: VaultStore.Health) -> Int {
        switch c {
        case .all: return env.vault.items.count
        case .favorites: return env.vault.items.filter(\.favorite).count
        case .codes: return env.vault.items.filter(\.hasTOTP).count
        case .tag(let t): return env.vault.items.filter { $0.tags.contains(t) }.count
        case .kind(let k): return env.vault.items.filter { $0.kind == k }.count
        case .security: return health.total
        }
    }

    private var listView: some View {
        let list = items
        return VStack(spacing: 0) {
            SearchField(text: $query, placeholder: "Search vault or #tag", focus: $searchFocused, onDown: { moveSelection(1, in: list); listFocused = true }).padding(10)
            if category == .security { healthSummary }
            if list.isEmpty {
                EmptyState(pose: query.isEmpty ? .key : .search,
                           title: category == .security ? "All passwords look healthy" : (query.isEmpty ? "Nothing here yet" : "No matches"),
                           message: category == .security || !query.isEmpty ? "" : "Add an item, import a CSV from Chrome or another manager, or save logins from the browser extension.")
            } else {
                KeyboardList(selection: env.selectedVaultID, focus: $listFocused, move: { moveSelection($0, in: list) }) {
                    LazyVStack(spacing: theme.rowSpacing) {
                        ForEach(list) { v in
                            VaultRow(item: v, selected: env.selectedVaultID == v.id && env.vaultDraft == nil)
                                .id(v.id)
                                .onTapGesture { select(v); listFocused = true }
                                .contextMenu { rowMenu(v) }
                        }
                    }
                    .padding(.horizontal, 8).padding(.bottom, 8)
                }
                .environment(\.searchText, query)
                .onKeyPress(.return) {
                    guard let v = list.first(where: { $0.id == env.selectedVaultID }), v.kind == .login else { return .ignored }
                    env.copySecret(v.password, label: "Password"); env.vault.markUsed(v.id)
                    return .handled
                }
            }
        }
    }

    private func select(_ v: VaultItem) {
        env.vaultDraft = nil
        env.selectedVaultID = v.id
        env.vault.touch()
    }

    private func moveSelection(_ delta: Int, in list: [VaultItem]) {
        if let id = KeyboardStep.next(from: env.selectedVaultID, by: delta, in: list.map(\.id)), let v = env.vault.item(id) { select(v) }
    }

    @ViewBuilder private func rowMenu(_ v: VaultItem) -> some View {
        let existing = env.vault.tagCounts.map(\.tag).filter { !v.tags.contains($0) }
        Menu("Add tag") {
            ForEach(existing, id: \.self) { t in Button(t) { env.vault.addTag(t, to: [v.id]) } }
            if !existing.isEmpty { Divider() }
            Button("New tag…") {
                if let t = askText(title: "Add a tag", message: "e.g. work, bank, family, social", value: "") { env.vault.addTag(t, to: [v.id]) }
            }
        }
        if !v.tags.isEmpty {
            Menu("Remove tag") {
                ForEach(v.tags, id: \.self) { t in Button(t) { env.vault.removeTag(t, from: [v.id]) } }
            }
        }
        Divider()
        Button(v.favorite ? "Remove from favorites" : "Add to favorites") { env.vault.toggleFavorite(v.id) }
    }

    private var healthSummary: some View {
        let h = env.vault.health
        return HStack(spacing: 8) {
            healthBadge("\(h.weak.count)", "weak", theme.danger)
            healthBadge("\(h.reused.count)", "reused", theme.warning)
            healthBadge("\(h.old.count)", "1y+ old", theme.textSecondary)
        }
        .padding(.horizontal, 10).padding(.bottom, 8)
    }

    private func healthBadge(_ n: String, _ label: String, _ color: Color) -> some View {
        VStack(spacing: 1) {
            Text(n).font(theme.font(size: 15, weight: .bold, design: .rounded)).foregroundStyle(color)
            Text(label).font(theme.font(size: 10)).foregroundStyle(theme.textTertiary)
        }
        .frame(maxWidth: .infinity).padding(.vertical, 6)
        .background(RoundedRectangle(cornerRadius: theme.buttonRadius).fill(theme.surface))
    }

    @ViewBuilder private var detail: some View {
        if let draft = env.vaultDraft {
            VaultItemEditor(env: env, original: draft, isNew: true).id("new-\(draft.id)")
        } else if let id = env.selectedVaultID, let item = env.vault.item(id) {
            VaultItemDetail(env: env, item: item).id(item.id)
        } else {
            EmptyState(pose: .key, title: "Select an item",
                       message: "Tip: press \(env.settings.value.hotkeyVault.display) anywhere to search the vault and copy a password.")
        }
    }
}

// MARK: - Detail

private struct VaultItemDetail: View {
    let env: AppEnvironment
    let item: VaultItem
    @Environment(\.theme) private var theme
    @State private var editing = false
    @State private var reveal = false
    @State private var confirmDelete = false

    var body: some View {
        if editing {
            VaultItemEditor(env: env, original: item, isNew: false, onDone: { editing = false })
        } else {
            ScrollView {
                VStack(alignment: .leading, spacing: 18) {
                    HStack(spacing: 14) {
                        VaultAvatar(item: item, size: 48)
                        VStack(alignment: .leading, spacing: 3) {
                            Text(item.title).font(theme.font(size: 20, weight: .bold, design: .rounded)).foregroundStyle(theme.text)
                            Text(item.kind.label).font(theme.font(size: 12)).foregroundStyle(theme.textTertiary)
                        }
                        Spacer()
                        IconButton(symbol: item.favorite ? "star.fill" : "star", help: "Favorite",
                                   tint: item.favorite ? theme.warning : nil) { env.vault.toggleFavorite(item.id) }
                        Button("Edit") { editing = true }.buttonStyle(SecondaryButtonStyle())
                    }

                    Card(padding: 0) {
                        VStack(spacing: 0) {
                            switch item.kind {
                            case .login: loginFields
                            case .otp: otpFields
                            case .card: cardFields
                            case .note: EmptyView()
                            }
                        }
                    }

                    if !item.notes.isEmpty {
                        VStack(alignment: .leading, spacing: 6) {
                            SectionTitle(title: item.kind == .note ? "Note" : "Notes")
                            Card {
                                Text(item.notes).font(theme.font(size: 13)).foregroundStyle(theme.text).textSelection(.enabled)
                                    .frame(maxWidth: .infinity, alignment: .leading)
                            }
                            HStack(spacing: 8) {
                                Button { env.copySecret(item.notes, label: "Note") } label: { Label("Copy note", systemImage: "doc.on.doc") }
                                    .buttonStyle(SecondaryButtonStyle())
                                Button { env.saveVaultFieldAsSnippet(item, field: "notes") } label: {
                                    Label("Save as snippet", systemImage: "character.cursor.ibeam")
                                }
                                .buttonStyle(SecondaryButtonStyle())
                                .help("Type it anywhere with \(env.settings.value.snippetTrigger)keyword — stays linked, so edits here show up there")
                            }
                        }
                    }

                    if !item.customFields.isEmpty {
                        SectionTitle(title: "Custom fields")
                        Card(padding: 0) {
                            VStack(spacing: 0) {
                                ForEach(item.customFields) { f in
                                    fieldRow(f.name, f.value, secret: f.hidden, key: VaultItem.customKey(f))
                                }
                            }
                        }
                    }

                    if !item.tags.isEmpty {
                        FlowLayout(spacing: 6) {
                            ForEach(item.tags, id: \.self) { t in
                                TagChip(tag: t).onTapGesture { env.vaultTagFilter = t }.help("Show all items tagged \(t)")
                            }
                        }
                    }

                    if !item.passwordHistory.isEmpty {
                        DisclosureGroup("Password history (\(item.passwordHistory.count))") {
                            ForEach(Array(item.passwordHistory.enumerated()), id: \.offset) { _, h in
                                HStack {
                                    Text(String(repeating: "•", count: 10)).font(theme.font(size: 12, design: .monospaced))
                                    Spacer()
                                    Text(h.changedAt.formatted(date: .abbreviated, time: .omitted)).font(theme.font(size: 11))
                                        .foregroundStyle(theme.textTertiary)
                                    IconButton(symbol: "doc.on.doc", help: "Copy old password", size: 11) {
                                        env.copySecret(h.password, label: "Old password")
                                    }
                                }
                            }
                        }
                        .font(theme.font(size: 12)).foregroundStyle(theme.textSecondary)
                    }

                    HStack {
                        Text("Created \(item.createdAt.formatted(date: .abbreviated, time: .omitted)) · updated \(item.updatedAt.formatted(.relative(presentation: .named)))")
                            .font(theme.font(size: 11)).foregroundStyle(theme.textTertiary)
                        Spacer()
                        Button("Delete", role: .destructive) { confirmDelete = true }.buttonStyle(SecondaryButtonStyle())
                    }
                }
                .padding(22)
            }
            .confirmationDialog("Delete “\(item.title)”?", isPresented: $confirmDelete) {
                Button("Delete permanently", role: .destructive) {
                    env.vault.delete(item.id); env.selectedVaultID = nil
                }
            } message: { Text("This can't be undone (unless you restore a backup).") }
        }
    }

    @ViewBuilder private var loginFields: some View {
        fieldRow("Username", item.username, secret: false, key: "username")
        fieldRow("Password", item.password, secret: true, key: "password", strength: true)
        if !item.hasTOTP {
            LinkOTPRow(env: env, login: item)
        }
        if item.hasTOTP, let cfg = TOTPConfig.parse(item.totpSecret) {
            HStack {
                FieldLabel("One-time code")
                TOTPView(config: cfg) { code in env.copySecret(code, label: "One-time code") }
                Spacer()
            }
            .padding(.horizontal, 14).padding(.vertical, 10)
            Divider().overlay(theme.border)
        }
        ForEach(Array(item.urls.enumerated()), id: \.offset) { i, u in
            HStack {
                FieldLabel("Website")
                Text(u).font(theme.font(size: 13)).foregroundStyle(theme.accent).lineLimit(1)
                Spacer()
                IconButton(symbol: "arrow.up.right.square", help: "Open") {
                    if let url = URL(string: u.contains("://") ? u : "https://" + u) { NSWorkspace.shared.open(url) }
                }
            }
            .padding(.horizontal, 14).padding(.vertical, 8)
            .contentShape(Rectangle())
            .contextMenu {
                Button("Copy Website") { env.paste.writeText(u); Toast.shared.show("Website copied") }
                Button("Save as Snippet…") { env.saveVaultFieldAsSnippet(item, field: "url:\(i)") }
            }
        }
    }

    @ViewBuilder private var otpFields: some View {
        fieldRow("Account", item.username, secret: false, key: "username")
        if let cfg = TOTPConfig.parse(item.totpSecret) {
            HStack {
                FieldLabel("Code")
                TOTPView(config: cfg) { code in env.copySecret(code, label: "One-time code") }
                Spacer()
            }
            .padding(.horizontal, 14).padding(.vertical, 10)
        }
        ForEach(Array(item.urls.enumerated()), id: \.offset) { i, u in fieldRow("Website", u, secret: false, key: "url:\(i)") }
    }

    @ViewBuilder private var cardFields: some View {
        fieldRow("Cardholder", item.cardholder, secret: false, key: "cardholder")
        fieldRow("Number", item.cardNumber, secret: true, key: "cardNumber")
        fieldRow("Expiry", item.cardExpiry, secret: false, key: "cardExpiry")
        fieldRow("Security code", item.cardCVV, secret: true, key: "cardCVV")
        if !item.cardPIN.isEmpty { fieldRow("PIN", item.cardPIN, secret: true, key: "cardPIN") }
    }

    private func fieldRow(_ label: String, _ value: String, secret: Bool, key: String, strength: Bool = false) -> some View {
        FieldRow(label: label, value: value, secret: secret, strength: strength, copy: {
            if secret { env.copySecret(value, label: label) } else { env.paste.writeText(value); Toast.shared.show("\(label) copied") }
            env.vault.markUsed(item.id)
        }, makeSnippet: { env.saveVaultFieldAsSnippet(item, field: key) })
    }
}

private struct FieldLabel: View {
    let text: String
    @Environment(\.theme) private var theme
    init(_ text: String) { self.text = text }
    var body: some View {
        Text(text).font(theme.font(size: 11.5, weight: .medium)).foregroundStyle(theme.textTertiary)
            .lineLimit(1).minimumScaleFactor(0.8).frame(width: 92, alignment: .leading)
    }
}

private struct FieldRow: View {
    let label: String
    let value: String
    let secret: Bool
    var strength = false
    let copy: () -> Void
    var makeSnippet: (() -> Void)?
    @Environment(\.theme) private var theme
    @State private var reveal = false
    @State private var hover = false

    var body: some View {
        VStack(spacing: 0) {
            HStack(alignment: .center) {
                FieldLabel(label)
                VStack(alignment: .leading, spacing: 4) {
                    Text(value.isEmpty ? "—" : (secret && !reveal ? String(repeating: "•", count: min(12, max(8, value.count))) : value))
                        .font(theme.font(size: 13.5, design: secret ? .monospaced : .default))
                        .foregroundStyle(theme.text).textSelection(.enabled).lineLimit(reveal ? nil : 1)
                    if strength && !value.isEmpty { StrengthMeter(password: value) }
                }
                Spacer()
                if !value.isEmpty {
                    // Shown on hover only, so the detail view stays clean.
                    if let makeSnippet, hover { IconButton(symbol: "character.cursor.ibeam", help: "Save as snippet", action: makeSnippet) }
                    if secret { IconButton(symbol: reveal ? "eye.slash" : "eye", help: reveal ? "Hide" : "Reveal") { reveal.toggle() } }
                    IconButton(symbol: "doc.on.doc", help: "Copy", action: copy)
                }
            }
            .padding(.horizontal, 14).padding(.vertical, 10)
            .background(hover ? theme.surfaceHover.opacity(0.5) : .clear)
            .contentShape(Rectangle())
            .onHover { hover = $0 }
            .contextMenu {
                if !value.isEmpty {
                    Button("Copy \(label)", action: copy)
                    if let makeSnippet { Button("Save as Snippet…", action: makeSnippet) }
                }
            }
            Divider().overlay(theme.border)
        }
    }
}

// MARK: - Editor

private struct VaultItemEditor: View {
    let env: AppEnvironment
    let original: VaultItem
    let isNew: Bool
    var onDone: (() -> Void)? = nil
    @Environment(\.theme) private var theme
    @State private var item: VaultItem
    @State private var urlsText: String
    @State private var showGenerator = false
    @State private var showLinkOTP = false
    @State private var removeLinkedID: UUID?

    init(env: AppEnvironment, original: VaultItem, isNew: Bool, onDone: (() -> Void)? = nil) {
        self.env = env
        self.original = original
        self.isNew = isNew
        self.onDone = onDone
        _item = State(initialValue: original)
        _urlsText = State(initialValue: original.urls.joined(separator: "\n"))
    }

    var body: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 14) {
                Text(isNew ? "New \(item.kind.label)" : "Edit \(item.kind.label)")
                    .font(theme.font(size: 18, weight: .bold, design: .rounded)).foregroundStyle(theme.text)
                ThemedField(label: "Title", text: $item.title, placeholder: item.kind == .login ? "e.g. My bank" : "Title")

                switch item.kind {
                case .login: loginForm
                case .otp: otpForm
                case .card: cardForm
                case .note: EmptyView()
                }

                ThemedTextEditor(label: item.kind == .note ? "NOTE" : "NOTES", text: $item.notes, minHeight: item.kind == .note ? 220 : 80)

                VStack(alignment: .leading, spacing: 6) {
                    Text("Custom fields").font(theme.font(size: 11, weight: .semibold)).foregroundStyle(theme.textSecondary)
                    ForEach($item.customFields) { $f in
                        HStack {
                            TextField("Name", text: $f.name).textFieldStyle(.roundedBorder).frame(width: 140)
                            if f.hidden { SecureField("Value", text: $f.value).textFieldStyle(.roundedBorder) }
                            else { TextField("Value", text: $f.value).textFieldStyle(.roundedBorder) }
                            Toggle("Hidden", isOn: $f.hidden).toggleStyle(.checkbox)
                            IconButton(symbol: "minus.circle", help: "Remove") { item.customFields.removeAll { $0.id == f.id } }
                        }
                    }
                    Button { item.customFields.append(CustomField(name: "", value: "", hidden: false)) } label: {
                        Label("Add field", systemImage: "plus")
                    }.buttonStyle(SecondaryButtonStyle())
                }

                VStack(alignment: .leading, spacing: 6) {
                    Text("Tags").font(theme.font(size: 11, weight: .semibold)).foregroundStyle(theme.textSecondary)
                    TagEditor(tags: item.tags, suggestions: Array(Set(env.vault.items.flatMap(\.tags))).sorted()) { item.tags = $0 }
                }

                HStack {
                    Spacer()
                    Button("Cancel") { cancel() }.buttonStyle(SecondaryButtonStyle())
                    Button(isNew ? "Add to vault" : "Save") { save() }
                        .buttonStyle(PrimaryButtonStyle())
                        .disabled(item.title.trimmingCharacters(in: .whitespaces).isEmpty)
                        .keyboardShortcut("s", modifiers: .command)
                }
            }
            .padding(22)
        }
    }

    @ViewBuilder private var loginForm: some View {
        ThemedField(label: "Username or email", text: $item.username, placeholder: "you@example.com")
        VStack(alignment: .leading, spacing: 6) {
            HStack(alignment: .bottom) {
                ThemedField(label: "Password", text: $item.password, monospaced: true, secure: true)
                Button { item.password = PasswordGenerator.generate(env.settings.value.generator) } label: {
                    Image(systemName: "arrow.triangle.2.circlepath")
                }
                .buttonStyle(SecondaryButtonStyle()).help("Generate new password")
                Button { showGenerator = true } label: { Image(systemName: "slider.horizontal.3") }
                    .buttonStyle(SecondaryButtonStyle()).help("Generator options")
                    .popover(isPresented: $showGenerator) {
                        GeneratorView(env: env) { item.password = $0; showGenerator = false }
                            .frame(width: 380).padding(16).environment(\.theme, theme)
                    }
            }
            StrengthMeter(password: item.password)
        }
        VStack(alignment: .leading, spacing: 4) {
            ThemedTextEditor(label: "Websites (one per line)", text: $urlsText, minHeight: 44)
        }
        VStack(alignment: .leading, spacing: 4) {
            HStack(alignment: .bottom) {
                ThemedField(label: "Two-factor secret (TOTP)", text: $item.totpSecret, placeholder: "Base32 secret or otpauth:// link", monospaced: true)
                Button { showLinkOTP = true } label: { Label("Link 2FA code…", systemImage: "link") }
                    .buttonStyle(SecondaryButtonStyle()).help("Use one of your Authenticator codes for this login")
                    .popover(isPresented: $showLinkOTP) {
                        LinkOTPPicker(env: env, login: currentLogin) { otp, remove in
                            item.totpSecret = otp.totpSecret
                            removeLinkedID = remove ? otp.id : nil
                            showLinkOTP = false
                        }
                        .environment(\.theme, theme)
                    }
                Button { scanQRFromClipboard() } label: { Image(systemName: "qrcode.viewfinder") }
                    .buttonStyle(SecondaryButtonStyle()).help("Read a 2FA QR code image from the clipboard")
            }
            if item.totpSecret.isEmpty, let best = env.vault.otpCandidates(for: currentLogin).first, best.suggested {
                Button {
                    item.totpSecret = best.item.totpSecret
                    removeLinkedID = best.item.id
                } label: {
                    Label("Suggested: link “\(best.item.title)”\(best.item.username.isEmpty ? "" : " · \(best.item.username)")", systemImage: "sparkles")
                        .font(theme.font(size: 11.5, weight: .medium))
                }
                .buttonStyle(.plain).foregroundStyle(theme.accent)
            }
            if removeLinkedID != nil {
                Text("The separate Authenticator entry will be merged into this login when you save.")
                    .font(theme.font(size: 10.5)).foregroundStyle(theme.textTertiary)
            }
            if !item.totpSecret.isEmpty {
                if let cfg = TOTPConfig.parse(item.totpSecret) { TOTPView(config: cfg) }
                else { Text("Not a valid secret").font(theme.font(size: 11)).foregroundStyle(theme.danger) }
            }
        }
    }

    @ViewBuilder private var otpForm: some View {
        ThemedField(label: "Account", text: $item.username, placeholder: "you@gmail.com")
        VStack(alignment: .leading, spacing: 4) {
            HStack(alignment: .bottom) {
                ThemedField(label: "Secret key or otpauth:// link", text: $item.totpSecret, placeholder: "JBSW Y3DP EHPK 3PXP", monospaced: true)
                Button { scanQRFromClipboard() } label: { Label("From QR", systemImage: "qrcode.viewfinder") }
                    .buttonStyle(SecondaryButtonStyle()).help("Copy a QR code image, then click to read it")
            }
            if !item.totpSecret.isEmpty {
                if let cfg = TOTPConfig.parse(item.totpSecret) { TOTPView(config: cfg) }
                else { Text("Not a valid secret").font(theme.font(size: 11)).foregroundStyle(theme.danger) }
            }
        }
        ThemedTextEditor(label: "Website (optional)", text: $urlsText, minHeight: 36)
    }

    @ViewBuilder private var cardForm: some View {
        ThemedField(label: "Cardholder", text: $item.cardholder)
        ThemedField(label: "Card number", text: $item.cardNumber, monospaced: true, secure: true)
        HStack {
            ThemedField(label: "Expiry (MM/YY)", text: $item.cardExpiry, placeholder: "08/29")
            ThemedField(label: "Security code", text: $item.cardCVV, monospaced: true, secure: true)
            ThemedField(label: "PIN", text: $item.cardPIN, monospaced: true, secure: true)
        }
    }

    /// The login as currently edited (websites from the text box), for 2FA suggestions.
    private var currentLogin: VaultItem {
        var v = item
        v.urls = urlsText.split(whereSeparator: \.isNewline).map { $0.trimmingCharacters(in: .whitespaces) }.filter { !$0.isEmpty }
        return v
    }

    private func scanQRFromClipboard() {
        let pb = NSPasteboard.general
        guard let data = pb.data(forType: .png) ?? pb.data(forType: .tiff), let img = NSImage(data: data) else {
            Toast.shared.show("Copy a QR code image first (e.g. ⌃⇧⌘4 screenshot)", icon: "qrcode", duration: 2.5)
            return
        }
        Task {
            if let payload = await VisionService.decodeQR(in: img), TOTPConfig.parse(payload) != nil {
                item.totpSecret = payload
                Toast.shared.show("Two-factor code added", icon: "checkmark.shield.fill")
            } else {
                Toast.shared.show("No 2FA QR code found", icon: "exclamationmark.triangle.fill")
            }
        }
    }

    private func cancel() {
        if isNew { env.vaultDraft = nil } else { onDone?() }
    }

    private func save() {
        var v = item
        v.title = v.title.trimmingCharacters(in: .whitespaces)
        v.urls = urlsText.split(whereSeparator: \.isNewline).map { $0.trimmingCharacters(in: .whitespaces) }.filter { !$0.isEmpty }
        v.customFields = v.customFields.filter { !$0.name.isEmpty || !$0.value.isEmpty }
        env.vault.upsert(v)
        if let rid = removeLinkedID, rid != v.id, !v.totpSecret.isEmpty { env.vault.delete(rid) }
        env.vaultDraft = nil
        env.selectedVaultID = v.id
        onDone?()
        Toast.shared.show(isNew ? "Added to vault" : "Saved", icon: "key.fill")
    }
}

// MARK: - Generator

struct GeneratorView: View {
    let env: AppEnvironment
    var onUse: ((String) -> Void)?
    @Environment(\.theme) private var theme
    @State private var result = ""

    private var options: Binding<GeneratorOptions> {
        Binding(get: { env.settings.value.generator }, set: { env.settings.value.generator = $0; regenerate($0) })
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 14) {
            Text("Password generator").font(theme.font(size: 14, weight: .semibold)).foregroundStyle(theme.text)
            Text(result).font(theme.font(size: 15, weight: .medium, design: .monospaced)).foregroundStyle(theme.text)
                .textSelection(.enabled).lineLimit(3).frame(maxWidth: .infinity, alignment: .leading)
                .padding(12).background(RoundedRectangle(cornerRadius: theme.buttonRadius).fill(theme.elevated))
                .overlay(RoundedRectangle(cornerRadius: theme.buttonRadius).stroke(theme.border))
            StrengthMeter(password: result)
            Picker("", selection: options.mode) {
                ForEach(GeneratorOptions.Mode.allCases) { Text($0.label).tag($0) }
            }.pickerStyle(.segmented).labelsHidden()

            switch options.wrappedValue.mode {
            case .random:
                HStack { Text("Length \(options.wrappedValue.length)").frame(width: 80, alignment: .leading)
                    Slider(value: Binding(get: { Double(options.wrappedValue.length) }, set: { options.wrappedValue.length = Int($0) }), in: 8...64, step: 1) }
                HStack {
                    Toggle("A–Z", isOn: options.uppercase); Toggle("a–z", isOn: options.lowercase)
                    Toggle("0–9", isOn: options.digits); Toggle("!@#", isOn: options.symbols)
                }.toggleStyle(.checkbox)
                Toggle("Avoid look-alike characters (l, 1, O, 0)", isOn: options.avoidAmbiguous).toggleStyle(.checkbox)
            case .passphrase:
                Stepper("Words: \(options.wrappedValue.words)", value: options.words, in: 3...10)
                HStack {
                    Text("Separator")
                    Picker("", selection: options.separator) {
                        ForEach(["-", ".", "_", " ", ","], id: \.self) { Text($0 == " " ? "space" : $0).tag($0) }
                    }.labelsHidden().frame(width: 90)
                }
                Toggle("Capitalize", isOn: options.capitalizeWords).toggleStyle(.checkbox)
                Toggle("Include a number", isOn: options.includeNumber).toggleStyle(.checkbox)
            case .pin:
                Stepper("Digits: \(options.wrappedValue.pinLength)", value: options.pinLength, in: 4...12)
            }

            HStack {
                Button { regenerate(options.wrappedValue) } label: { Label("Regenerate", systemImage: "arrow.triangle.2.circlepath") }
                    .buttonStyle(SecondaryButtonStyle())
                Spacer()
                Button("Copy") { env.copySecret(result, label: "Password") }.buttonStyle(SecondaryButtonStyle())
                if let onUse { Button("Use") { onUse(result) }.buttonStyle(PrimaryButtonStyle()) }
            }
        }
        .font(theme.font(size: 12.5))
        .foregroundStyle(theme.text)
        .onAppear { regenerate(env.settings.value.generator) }
    }

    private func regenerate(_ o: GeneratorOptions) { result = PasswordGenerator.generate(o) }
}


// MARK: - Authenticator

/// Google-Authenticator-style grid of live 2FA codes.
private struct AuthenticatorGrid: View {
    let env: AppEnvironment
    @Binding var query: String
    @Environment(\.theme) private var theme

    private var items: [VaultItem] {
        _ = env.vault.revision
        return env.vault.items.filter { $0.hasTOTP && $0.matches(query) }
            .sorted { $0.title.localizedCaseInsensitiveCompare($1.title) == .orderedAscending }
    }

    var body: some View {
        VStack(spacing: 0) {
            HStack(spacing: 10) {
                SearchField(text: $query, placeholder: "Search 2FA codes").frame(width: 280)
                Spacer()
                Button { env.showVaultImport = true; env.vaultImportTab = 1 } label: {
                    Label("Import from Google Authenticator", systemImage: "qrcode.viewfinder")
                }.buttonStyle(SecondaryButtonStyle())
                Button { env.showQRBackup = true } label: { Label("Back up as QR", systemImage: "qrcode") }
                    .buttonStyle(SecondaryButtonStyle())
                Button {
                    env.selectedVaultID = nil
                    env.vaultDraft = VaultItem(kind: .otp, title: "")
                    env.vaultShowAllForDraft = true
                } label: { Label("Add code", systemImage: "plus") }.buttonStyle(PrimaryButtonStyle())
            }
            .padding(14)
            let list = items
            if list.isEmpty {
                EmptyState(pose: query.isEmpty ? .key : .search, title: query.isEmpty ? "No 2FA codes yet" : "No matches",
                           message: "Import everything from Google Authenticator in one go, or add a secret key. Then press \(env.settings.value.hotkeyCodes.display) anywhere to type a code.")
            } else {
                ScrollView {
                    TimelineView(.periodic(from: .now, by: 1)) { ctx in
                        LazyVGrid(columns: [GridItem(.adaptive(minimum: 220), spacing: 12)], spacing: 12) {
                            ForEach(list) { v in CodeCard(env: env, item: v, date: ctx.date) }
                        }
                        .padding(14)
                    }
                }
            }
        }
    }
}

private struct CodeCard: View {
    let env: AppEnvironment
    let item: VaultItem
    let date: Date
    @Environment(\.theme) private var theme
    @State private var hover = false

    var body: some View {
        let cfg = TOTPConfig.parse(item.totpSecret)
        let code = cfg?.code(at: date) ?? "------"
        let remaining = cfg?.secondsRemaining(at: date) ?? 0
        let period = cfg?.period ?? 30
        VStack(alignment: .leading, spacing: 8) {
            HStack(spacing: 8) {
                VaultAvatar(item: item, size: 26)
                VStack(alignment: .leading, spacing: 0) {
                    Text(item.title).font(theme.font(size: 12.5, weight: .semibold)).foregroundStyle(theme.text).lineLimit(1)
                    Text(item.username).font(theme.font(size: 10.5)).foregroundStyle(theme.textTertiary).lineLimit(1)
                }
                Spacer()
                CountdownRing(remaining: remaining, period: period)
            }
            Text(TOTPConfig.grouped(code))
                .font(theme.font(size: 28, weight: .semibold, design: .monospaced))
                .foregroundStyle(remaining <= 5 ? theme.danger : theme.text)
                .contentTransition(.numericText())
            HStack {
                Text(hover ? "Click to copy" : " ").font(theme.font(size: 10.5)).foregroundStyle(theme.textTertiary)
                Spacer()
                IconButton(symbol: "square.and.pencil", help: "Edit", size: 11) {
                    env.selectedVaultID = item.id
                    env.vaultShowAllForDraft = true
                }
            }
        }
        .padding(14)
        .themedSurface()
        .contentShape(Rectangle())
        .onHover { hover = $0 }
        .onTapGesture { env.copySecret(code, label: "\(item.title) code"); env.vault.markUsed(item.id) }
    }
}


// MARK: - Link 2FA

/// "Two-factor: not linked · Link…" row on a login's detail page.
private struct LinkOTPRow: View {
    let env: AppEnvironment
    let login: VaultItem
    @Environment(\.theme) private var theme
    @State private var show = false

    var body: some View {
        let best = env.vault.otpCandidates(for: login).first(where: \.suggested)
        VStack(spacing: 0) {
            HStack {
                FieldLabel("Two-factor")
                if let best {
                    Button { env.vault.link(otp: best.item.id, to: login.id, removeSeparate: true); Toast.shared.show("2FA linked — Chrome will fill the code too", icon: "link") } label: {
                        Label("Link “\(best.item.title)”", systemImage: "sparkles").font(theme.font(size: 12.5, weight: .medium))
                    }.buttonStyle(.plain).foregroundStyle(theme.accent)
                } else {
                    Text("Not linked").font(theme.font(size: 13)).foregroundStyle(theme.textTertiary)
                }
                Spacer()
                Button("Link 2FA code…") { show = true }
                    .buttonStyle(SecondaryButtonStyle())
                    .popover(isPresented: $show) {
                        LinkOTPPicker(env: env, login: login) { otp, remove in
                            env.vault.link(otp: otp.id, to: login.id, removeSeparate: remove)
                            show = false
                            Toast.shared.show("2FA linked — Chrome will fill the code too", icon: "link")
                        }
                        .environment(\.theme, theme)
                    }
            }
            .padding(.horizontal, 14).padding(.vertical, 8)
            Divider().overlay(theme.border)
        }
    }
}

/// Searchable list of Authenticator entries, suggestions first, with live codes.
struct LinkOTPPicker: View {
    let env: AppEnvironment
    let login: VaultItem
    let onPick: (VaultItem, Bool) -> Void
    @Environment(\.theme) private var theme
    @State private var query = ""
    @State private var removeSeparate = true

    var body: some View {
        let all = env.vault.otpCandidates(for: login)
        let list = query.isEmpty ? all : all.filter { $0.item.matches(query) }
        VStack(alignment: .leading, spacing: 10) {
            Text("Link a 2FA code to “\(login.title.isEmpty ? "this login" : login.title)”")
                .font(theme.font(size: 13, weight: .semibold)).foregroundStyle(theme.text)
            SearchField(text: $query, placeholder: "Search your Authenticator codes")
            if list.isEmpty {
                Text(all.isEmpty ? "No separate 2FA codes yet — import them from Google Authenticator (Vault → Import)." : "No matches.")
                    .font(theme.font(size: 12)).foregroundStyle(theme.textSecondary).padding(.vertical, 12)
            } else {
                ScrollView {
                    TimelineView(.periodic(from: .now, by: 1)) { ctx in
                        VStack(spacing: theme.rowSpacing) {
                            ForEach(list, id: \.item.id) { entry in
                                HStack(spacing: 10) {
                                    VaultAvatar(item: entry.item, size: 26)
                                    VStack(alignment: .leading, spacing: 1) {
                                        HStack(spacing: 5) {
                                            Text(entry.item.title).font(theme.font(size: 12.5, weight: .medium)).foregroundStyle(theme.text)
                                            if entry.suggested {
                                                Text("Suggested").font(theme.font(size: 9.5, weight: .bold)).foregroundStyle(theme.accentText)
                                                    .padding(.horizontal, 5).padding(.vertical, 1)
                                                    .background(RoundedRectangle(cornerRadius: 4).fill(theme.accent))
                                            }
                                        }
                                        Text(entry.item.username).font(theme.font(size: 10.5)).foregroundStyle(theme.textTertiary).lineLimit(1)
                                    }
                                    Spacer()
                                    Text(TOTPConfig.parse(entry.item.totpSecret)?.code(at: ctx.date) ?? "")
                                        .font(theme.font(size: 13, weight: .semibold, design: .monospaced)).foregroundStyle(theme.textSecondary)
                                }
                                .rowChrome(selected: false)
                                .onTapGesture { onPick(entry.item, removeSeparate) }
                            }
                        }
                    }
                }
                .frame(maxHeight: 300)
            }
            Toggle("Merge: remove the separate Authenticator entry", isOn: $removeSeparate)
                .toggleStyle(.checkbox).font(theme.font(size: 11.5)).foregroundStyle(theme.textSecondary)
        }
        .padding(14)
        .frame(width: 400)
    }
}


/// Small modal text prompt (used for tag names).
@MainActor
func askText(title: String, message: String, value: String) -> String? {
    let alert = NSAlert()
    alert.messageText = title
    alert.informativeText = message
    let field = NSTextField(frame: NSRect(x: 0, y: 0, width: 240, height: 24))
    field.stringValue = value
    alert.accessoryView = field
    alert.addButton(withTitle: "OK")
    alert.addButton(withTitle: "Cancel")
    alert.window.initialFirstResponder = field
    guard alert.runModal() == .alertFirstButtonReturn else { return nil }
    let t = VaultStore.normalizeTag(field.stringValue)
    return t.isEmpty ? nil : t
}
