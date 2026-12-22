import SwiftUI

struct SnippetsScreen: View {
    @Bindable var env: AppEnvironment
    @Environment(\.theme) private var theme
    @State private var query = ""
    @State private var folder: String? = nil
    @FocusState private var searchFocused: Bool
    @FocusState private var listFocused: Bool

    private var list: [Snippet] {
        let base = query.isEmpty ? env.snippets.snippets.sorted { $0.updatedAt > $1.updatedAt } : env.snippets.search(query, limit: 500)
        guard let folder else { return base }
        return base.filter { $0.folder == folder }
    }

    var body: some View {
        VStack(spacing: 0) {
            ScreenHeader(title: "Snippets", subtitle: "Type \(env.settings.value.snippetTrigger) anywhere, then a keyword — ⇥ inserts the suggestion.") {
                Button { env.openSettings(.snippets) } label: { Label("Trigger: \(env.settings.value.snippetTrigger)", systemImage: "keyboard") }
                    .buttonStyle(SecondaryButtonStyle())
                Button { newSnippet() } label: { Label("New snippet", systemImage: "plus") }
                    .buttonStyle(PrimaryButtonStyle())
            }
            if !env.permissions.accessibilityGranted || !env.settings.value.snippetsEnabled {
                banner
            }
            HStack(spacing: 10) {
                SearchField(text: $query, placeholder: "Search snippets", focus: $searchFocused, onDown: { move(1); listFocused = true }).frame(width: 300)
                ScrollView(.horizontal, showsIndicators: false) {
                    HStack(spacing: 6) {
                        Pill(title: "All", selected: folder == nil) { folder = nil }
                        ForEach(env.snippets.folders, id: \.self) { f in Pill(title: f, symbol: "folder", selected: folder == f) { folder = f } }
                    }
                }
            }
            .padding(.horizontal, 22).padding(.bottom, 12)

            HStack(spacing: 0) {
                listView.frame(width: 340)
                Rectangle().fill(theme.border).frame(width: 1)
                editor.frame(minWidth: 0, maxWidth: .infinity)
            }
            .onChange(of: env.searchToken) { _, _ in searchFocused = true }
            .overlay(Rectangle().fill(theme.border).frame(height: 1), alignment: .top)
        }
        .onAppear {
            if env.snippetDraft == nil, env.selectedSnippetID == nil { env.selectedSnippetID = list.first?.id }
        }
    }

    private var banner: some View {
        HStack(spacing: 10) {
            Image(systemName: "exclamationmark.triangle.fill").foregroundStyle(theme.warning)
            Text(env.settings.value.snippetsEnabled
                 ? "Snippet expansion needs Accessibility permission to see what you type."
                 : "Snippet expansion is turned off.")
                .font(theme.font(size: 12)).foregroundStyle(theme.text)
            Spacer()
            if env.settings.value.snippetsEnabled {
                Button("Grant access") { env.permissions.request() }.buttonStyle(PrimaryButtonStyle())
            } else {
                Button("Turn on") { env.settings.value.snippetsEnabled = true }.buttonStyle(PrimaryButtonStyle())
            }
        }
        .padding(10)
        .background(RoundedRectangle(cornerRadius: theme.buttonRadius).fill(theme.warning.opacity(0.12)))
        .padding(.horizontal, 22).padding(.bottom, 12)
    }

    private func move(_ delta: Int) {
        guard let id = KeyboardStep.next(from: env.selectedSnippetID, by: delta, in: list.map(\.id)) else { return }
        env.snippetDraft = nil
        env.selectedSnippetID = id
    }

    private func newSnippet() {
        env.selectedSnippetID = nil
        env.snippetDraft = Snippet(keyword: "", title: "", content: "", folder: folder ?? "")
    }

    private var listView: some View {
        let items = list
        return Group {
            if items.isEmpty {
                EmptyState(pose: query.isEmpty ? .carry : .search, title: query.isEmpty ? "No snippets yet" : "No matches",
                           message: !query.isEmpty ? "" : "Save text you type often — bank details, addresses, replies — and insert it with \(env.settings.value.snippetTrigger)keyword.")
            } else {
                KeyboardList(selection: env.selectedSnippetID, focus: $listFocused, move: move) {
                    LazyVStack(spacing: theme.rowSpacing) {
                        ForEach(items) { s in
                            SnippetRow(snippet: s, index: 0, selected: env.selectedSnippetID == s.id && env.snippetDraft == nil)
                                .id(s.id)
                                .onTapGesture { env.snippetDraft = nil; env.selectedSnippetID = s.id; listFocused = true }
                        }
                    }
                    .padding(8)
                }
                .environment(\.searchText, query)
            }
        }
    }

    @ViewBuilder private var editor: some View {
        if let draft = env.snippetDraft {
            SnippetEditor(env: env, original: draft, isNew: true).id("new-\(draft.id)")
        } else if let id = env.selectedSnippetID, let s = env.snippets.snippets.first(where: { $0.id == id }) {
            SnippetEditor(env: env, original: s, isNew: false).id(s.id)
        } else {
            EmptyState(pose: .carry, title: "Select or create a snippet")
        }
    }
}

private struct SnippetEditor: View {
    let env: AppEnvironment
    let original: Snippet
    let isNew: Bool
    @Environment(\.theme) private var theme
    @State private var draft: Snippet
    @State private var content = ""
    @State private var lockedContent = false
    @State private var confirmDelete = false

    init(env: AppEnvironment, original: Snippet, isNew: Bool) {
        self.env = env
        self.original = original
        self.isNew = isNew
        _draft = State(initialValue: original)
        _content = State(initialValue: original.content)
    }

    private var keywordError: String? {
        let k = draft.keyword.trimmingCharacters(in: .whitespaces)
        if k.isEmpty { return "Add a keyword" }
        if k.contains(where: \.isWhitespace) { return "No spaces — use - or _" }
        if env.snippets.isKeywordTaken(k, except: draft.id) { return "Already used by another snippet" }
        return nil
    }

    var body: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 16) {
                HStack(alignment: .top, spacing: 12) {
                    VStack(alignment: .leading, spacing: 4) {
                        ThemedField(label: "Keyword", text: $draft.keyword, placeholder: "e.g. mb", monospaced: true)
                        if let e = keywordError {
                            Text(e).font(theme.font(size: 10.5)).foregroundStyle(theme.danger)
                        } else {
                            Text("Type \(env.settings.value.snippetTrigger)\(draft.keyword)").font(theme.font(size: 10.5, design: .monospaced))
                                .foregroundStyle(theme.accent)
                        }
                    }
                    .frame(width: 170)
                    ThemedField(label: "Title", text: $draft.title, placeholder: "e.g. Bank account")
                    VStack(alignment: .leading, spacing: 5) {
                        ThemedField(label: "Folder", text: $draft.folder, placeholder: "Optional")
                    }
                    .frame(width: 150)
                }

                if let link = draft.vaultLink {
                    linkCard(link)
                } else if lockedContent {
                    Card {
                        HStack(spacing: 12) {
                            Image(systemName: "lock.fill").font(theme.font(size: 20)).foregroundStyle(theme.warning)
                            VStack(alignment: .leading, spacing: 3) {
                                Text("Protected snippet").font(theme.font(size: 13, weight: .semibold)).foregroundStyle(theme.text)
                                Text("Unlock the vault to view or edit its content.").font(theme.font(size: 12)).foregroundStyle(theme.textSecondary)
                            }
                            Spacer()
                            Button("Unlock vault") { env.section = .vault }.buttonStyle(PrimaryButtonStyle())
                        }
                    }
                } else {
                    ThemedTextEditor(label: "Content", text: $content, minHeight: 200)
                    VStack(alignment: .leading, spacing: 6) {
                        Text("Insert placeholder").font(theme.font(size: 11, weight: .semibold)).foregroundStyle(theme.textSecondary)
                        FlowLayout(spacing: 6) {
                            ForEach(Placeholders.help, id: \.0) { token, help in
                                Button { content += token } label: {
                                    Text(token).font(theme.font(size: 11, design: .monospaced)).foregroundStyle(theme.accent)
                                        .padding(.horizontal, 7).padding(.vertical, 3)
                                        .background(RoundedRectangle(cornerRadius: theme.chipRadius).fill(theme.accentSoft))
                                }
                                .buttonStyle(.plain).help(help)
                            }
                        }
                    }
                }

                if draft.vaultLink == nil {
                Card {
                    SettingRow(title: "Protect with vault",
                               subtitle: "Content is encrypted with your vault key; expanding it needs the vault unlocked (Touch ID works).") {
                        Toggle("", isOn: Binding(get: { draft.isProtected }, set: { setProtected($0) }))
                            .toggleStyle(.switch).labelsHidden()
                            .disabled(env.vault.state == .missing)
                    }
                    if env.vault.state == .missing {
                        Text("Create a vault first to protect snippets.").font(theme.font(size: 11)).foregroundStyle(theme.textTertiary)
                    }
                }
                }

                HStack {
                    if !isNew {
                        Button("Delete", role: .destructive) { confirmDelete = true }.buttonStyle(SecondaryButtonStyle())
                        Text((original.useCount > 0 ? "Used \(original.useCount)× · " : "") + "Updated \(original.updatedAt.formatted(.relative(presentation: .named)))")
                            .font(theme.font(size: 11)).foregroundStyle(theme.textTertiary)
                    }
                    Spacer()
                    if isNew {
                        Button("Cancel") { env.snippetDraft = nil }.buttonStyle(SecondaryButtonStyle())
                    }
                    Button(isNew ? "Create snippet" : "Save") { save() }
                        .buttonStyle(PrimaryButtonStyle())
                        .disabled(keywordError != nil || (draft.isProtected && !env.vault.isUnlocked))
                        .keyboardShortcut("s", modifiers: .command)
                }
            }
            .padding(22)
        }
        .onAppear(perform: loadProtected)
        .onChange(of: env.vault.isUnlocked) { _, _ in loadProtected() }
        .confirmationDialog("Delete “\(original.displayTitle)”?", isPresented: $confirmDelete) {
            Button("Delete", role: .destructive) {
                env.snippets.delete(original.id)
                env.selectedSnippetID = env.snippets.snippets.first?.id
            }
        }
    }

    /// A linked snippet has no content of its own — it types the vault field's current value.
    private func linkCard(_ link: VaultLink) -> some View {
        let item = env.vault.items.first { $0.id == link.itemID }
        let value = item?.value(forField: link.field) ?? ""
        return Card {
            HStack(alignment: .top, spacing: 12) {
                Image(systemName: "link").font(theme.font(size: 18, weight: .semibold)).foregroundStyle(theme.accent)
                VStack(alignment: .leading, spacing: 4) {
                    Text(env.linkDescription(link).map { "Linked to \($0)" } ?? "Linked to a vault item")
                        .font(theme.font(size: 13, weight: .semibold)).foregroundStyle(theme.text)
                    Text(env.vault.isUnlocked && item == nil
                         ? "That vault item was deleted. Delete this snippet or link it again from the vault."
                         : "Always types the current value — change it in the vault and this snippet follows. Nothing is copied into snippets.")
                        .font(theme.font(size: 12)).foregroundStyle(theme.textSecondary).fixedSize(horizontal: false, vertical: true)
                    HStack(spacing: 8) {
                        if item != nil {
                            Button("Open in vault") { env.selectedVaultID = link.itemID; env.section = .vault }
                                .buttonStyle(SecondaryButtonStyle())
                            Button("Use a copy instead") {
                                guard let item else { return }
                                content = value
                                draft.isProtected = item.isSecret(field: link.field)
                                draft.vaultLink = nil
                            }
                            .buttonStyle(SecondaryButtonStyle()).disabled(value.isEmpty)
                            .help("Stop following the vault and keep the value as this snippet's own content")
                        } else if !env.vault.isUnlocked {
                            Button("Unlock vault") { env.section = .vault }.buttonStyle(PrimaryButtonStyle())
                        }
                    }
                    .padding(.top, 4)
                }
                Spacer(minLength: 0)
            }
        }
    }

    private func loadProtected() {
        guard draft.isProtected, let sealed = draft.sealedContent else { lockedContent = false; return }
        if let plain = env.vault.openString(sealed) {
            content = plain
            lockedContent = false
        } else {
            lockedContent = true
        }
    }

    private func setProtected(_ on: Bool) {
        if on && !env.vault.isUnlocked {
            Toast.shared.show("Unlock your vault to protect snippets", icon: "lock.fill")
            return
        }
        draft.isProtected = on
    }

    private func save() {
        var s = draft
        s.keyword = s.keyword.trimmingCharacters(in: .whitespaces)
        if s.vaultLink != nil {
            s.content = ""
            s.sealedContent = nil
            s.isProtected = false
        } else if s.isProtected {
            guard let sealed = env.vault.sealString(content) else { return }
            s.sealedContent = sealed
            s.content = ""
        } else {
            s.content = content
            s.sealedContent = nil
        }
        env.snippets.upsert(s)
        env.snippetDraft = nil
        env.selectedSnippetID = s.id
        Toast.shared.show(isNew ? "Snippet created" : "Snippet saved")
    }
}
