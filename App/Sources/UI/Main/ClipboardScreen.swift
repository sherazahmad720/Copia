import SwiftUI
import AppKit

struct ClipboardScreen: View {
    @Bindable var env: AppEnvironment
    @Environment(\.theme) private var theme
    @State private var query = ""
    @State private var filter: ClipFilter = .all
    @State private var confirmClear = false
    @FocusState private var searchFocused: Bool
    @FocusState private var listFocused: Bool

    private var items: [ClipItem] {
        _ = env.clipboard.revision
        return env.clipboard.filtered(query: query, filter: filter)
    }

    var body: some View {
        VStack(spacing: 0) {
            ScreenHeader(title: "Clipboard", subtitle: subtitle) {
                Button { env.quickPanel.show(mode: .clipboard) } label: {
                    Label("Quick panel  \(env.settings.value.hotkeyClipboard.display)", systemImage: "rectangle.and.text.magnifyingglass")
                }.buttonStyle(SecondaryButtonStyle())
                Menu {
                    Button("Clear unpinned items") { confirmClear = true }
                    Button("Open clipboard settings") { env.openSettings(.clipboard) }
                } label: { Image(systemName: "ellipsis.circle") }
                    .menuStyle(.borderlessButton).frame(width: 30)
            }
            toolbar
            HStack(spacing: 0) {
                list.frame(width: 380)
                Rectangle().fill(theme.border).frame(width: 1)
                detail.frame(maxWidth: .infinity)
            }
            .overlay(Rectangle().fill(theme.border).frame(height: 1), alignment: .top)
        }
        .confirmationDialog("Clear clipboard history?", isPresented: $confirmClear) {
            Button("Clear unpinned items", role: .destructive) { env.clipboard.clear(keepPinned: true); env.selectedClipID = nil }
        } message: { Text("Pinned items are kept. This cannot be undone.") }
        .onChange(of: env.searchToken) { _, _ in searchFocused = true }
        .onAppear {
            listFocused = true
            if env.selectedClipID == nil { env.selectedClipID = items.first?.id }
        }
    }

    private var subtitle: String {
        let n = env.clipboard.items.count
        let pinned = env.clipboard.items.filter(\.isPinned).count
        let images = env.clipboard.imageBytes
        return ["\(n) of \(env.settings.value.historyLimit) items", pinned > 0 ? "\(pinned) pinned" : "", images > 0 ? "\(images.byteString) of images" : ""]
            .filter { !$0.isEmpty }.joined(separator: " · ")
    }

    private var toolbar: some View {
        HStack(spacing: 10) {
            SearchField(text: $query, placeholder: "Search text, apps, #tags", focus: $searchFocused, onDown: { move(1); listFocused = true }).frame(width: 300)
            ScrollView(.horizontal, showsIndicators: false) {
                HStack(spacing: 6) {
                    ForEach(filters) { f in Pill(title: f.label, selected: filter == f) { filter = f } }
                }
            }
        }
        .padding(.horizontal, 22).padding(.bottom, 12)
    }

    private var filters: [ClipFilter] {
        let used = env.clipboard.usedFilters()
        return used.contains(filter) ? used : used + [filter]
    }

    private var list: some View {
        let list = items
        return SwiftUI.Group {
            if list.isEmpty {
                EmptyState(pose: query.isEmpty ? .alert : .search, title: query.isEmpty ? "Your history is empty" : "No matches",
                           message: query.isEmpty ? "Copy something anywhere on your Mac. Press \(env.settings.value.hotkeyClipboard.display) to bring it back." : "")
            } else {
                KeyboardList(selection: env.selectedClipID, focus: $listFocused, move: move) {
                    LazyVStack(alignment: .leading, spacing: theme.rowSpacing) {
                        ForEach(groups(list)) { group in
                            if !group.title.isEmpty {
                                SectionTitle(title: group.title).padding(.horizontal, 8).padding(.top, 10).padding(.bottom, 4)
                            }
                            ForEach(group.items) { item in
                                ClipRow(item: item, index: 99, selected: env.selectedClipID == item.id)
                                    .id(item.id)
                                    .onTapGesture { env.selectedClipID = item.id; listFocused = true }
                                    .contextMenu { contextMenu(item) }
                            }
                        }
                    }
                    .padding(8)
                }
                .environment(\.searchText, query)
                .onKeyPress(.return) {
                    guard let item = selected else { return .ignored }
                    env.copy(item); Toast.shared.show("Copied")
                    return .handled
                }
                .onDeleteCommand { if let item = selected { delete(item) } }
            }
        }
    }

    private var selected: ClipItem? { env.selectedClipID.flatMap { env.clipboard.item($0) } }

    private func move(_ delta: Int) {
        if let id = KeyboardStep.next(from: env.selectedClipID, by: delta, in: items.map(\.id)) { env.selectedClipID = id }
    }

    /// Deletes and selects the neighbour, so you can keep going with the keyboard.
    private func delete(_ item: ClipItem) {
        let ids = items.map(\.id)
        let i = ids.firstIndex(of: item.id) ?? 0
        env.selectedClipID = ids.indices.contains(i + 1) ? ids[i + 1] : (i > 0 ? ids[i - 1] : nil)
        env.deleteClips([item.id])
    }

    private struct Group: Identifiable { let title: String; var items: [ClipItem]; var id: String { title } }

    /// Pinned, Today, Yesterday… Search results stay one plain list.
    private func groups(_ list: [ClipItem]) -> [Group] {
        guard query.isEmpty else { return [Group(title: "", items: list)] }
        let cal = Calendar.current, week = Date().addingTimeInterval(-7 * 86_400)
        var out: [Group] = []
        for item in list {
            let title: String
            if item.isPinned && env.settings.value.pinnedOnTop { title = "Pinned" }
            else if cal.isDateInToday(item.copiedAt) { title = "Today" }
            else if cal.isDateInYesterday(item.copiedAt) { title = "Yesterday" }
            else if item.copiedAt > week { title = "This week" }
            else { title = "Earlier" }
            if out.last?.title == title { out[out.count - 1].items.append(item) } else { out.append(Group(title: title, items: [item])) }
        }
        return out
    }

    @ViewBuilder private func contextMenu(_ item: ClipItem) -> some View {
        Button("Copy") { env.copy(item); Toast.shared.show("Copied") }
        if item.kind == .text { Button("Copy as plain text") { env.copy(item, plain: true); Toast.shared.show("Copied") } }
        Button(item.isPinned ? "Unpin" : "Pin") { env.clipboard.togglePin(item.id) }
        Divider()
        if item.kind == .text || item.kind == .link {
            Button("Save as snippet…") { env.saveAsSnippet(item) }
            Button("Move to vault as secure note…") { env.moveToVault(item) }
        }
        if item.kind == .image { Button("Extract text (OCR)") { env.recognizeText(item) } }
        Divider()
        Button("Delete", role: .destructive) { delete(item) }
    }

    @ViewBuilder private var detail: some View {
        if let id = env.selectedClipID, let item = env.clipboard.item(id) {
            ClipDetail(env: env, item: item, delete: { delete(item) }).environment(\.searchText, query).id(item.id)
        } else {
            EmptyState(pose: .carry, title: "Select an item", message: "Preview, tag, transform or pin it here.")
        }
    }
}

private struct ClipDetail: View {
    let env: AppEnvironment
    let item: ClipItem
    let delete: () -> Void
    @Environment(\.theme) private var theme
    @State private var title = ""

    var body: some View {
        VStack(alignment: .leading, spacing: 0) {
            HStack(spacing: 10) {
                ClipThumb(item: item, size: 34)
                VStack(alignment: .leading, spacing: 2) {
                    TextField("", text: $title, prompt: Text("Add a name").foregroundStyle(theme.textTertiary))
                        .textFieldStyle(.plain)
                        .font(theme.display(15, .bold))
                        .foregroundStyle(theme.text)
                        .onSubmit(saveTitle)
                    Text(origin).font(theme.font(size: 11)).foregroundStyle(theme.textTertiary).lineLimit(1)
                        .help(item.copiedAt.formatted(date: .complete, time: .shortened))
                    SensitiveNote(item: item)
                }
                Spacer()
                IconButton(symbol: item.isPinned ? "pin.fill" : "pin", help: item.isPinned ? "Unpin" : "Pin",
                           tint: item.isPinned ? theme.accent : nil) { env.clipboard.togglePin(item.id) }
                IconButton(symbol: "trash", help: "Delete", tint: theme.danger) {
                    delete()
                }
            }
            .padding(16)

            Divider().overlay(theme.border)
            ClipPreview(item: item).frame(maxHeight: .infinity)
            Divider().overlay(theme.border)

            VStack(alignment: .leading, spacing: 12) {
                TagEditor(tags: item.tags, suggestions: env.clipboard.allTags) { env.clipboard.setTags(item.id, $0) }
                FlowLayout(spacing: 8) {
                    Button { env.copy(item); Toast.shared.show("Copied") } label: { Label("Copy", systemImage: "doc.on.doc") }
                        .buttonStyle(PrimaryButtonStyle())
                    if item.kind == .text || item.kind == .link {
                        Button {
                            NativeMenu.show(TextTransform.allCases.map { t in
                                NativeMenu.Item(title: t.label, symbol: t.symbol) { transform(t) }
                            })
                        } label: { Label("Transform", systemImage: "wand.and.stars") }
                            .buttonStyle(SecondaryButtonStyle())
                        Button { env.saveAsSnippet(item) } label: { Label("Snippet", systemImage: "character.cursor.ibeam") }
                            .buttonStyle(SecondaryButtonStyle())
                        Button { env.moveToVault(item) } label: { Label("To vault", systemImage: "lock.doc") }
                            .buttonStyle(SecondaryButtonStyle())
                    }
                    if item.kind == .image {
                        Button { env.recognizeText(item) } label: { Label("Extract text", systemImage: "text.viewfinder") }
                            .buttonStyle(SecondaryButtonStyle())
                    }
                    if item.kind == .file, let url = item.fileURLs.first {
                        Button { NSWorkspace.shared.activateFileViewerSelecting([url]) } label: { Label("Reveal", systemImage: "folder") }
                            .buttonStyle(SecondaryButtonStyle())
                    }
                }
            }
            .padding(16)
        }
        .onAppear { title = item.title ?? "" }
    }

    /// "Xcode · 2 minutes ago · 62 characters · 3 lines"
    private var origin: String {
        [item.sourceAppName ?? "", item.copiedAt.formatted(.relative(presentation: .named)), item.stats,
         item.useCount > 0 ? "used \(item.useCount)×" : ""].filter { !$0.isEmpty }.joined(separator: " · ")
    }

    private func saveTitle() {
        let t = title.trimmingCharacters(in: .whitespaces)
        env.clipboard.update(item.id) { $0.title = t.isEmpty ? nil : t }
    }

    private func transform(_ t: TextTransform) {
        guard let text = item.text, let out = t.apply(text) else {
            Toast.shared.show("Couldn't apply \(t.label)", icon: "exclamationmark.triangle.fill")
            return
        }
        env.paste.writeText(out)
        var new = ClipItem(kind: .text, text: out, hash: ClipItem.hash(of: out))
        new.sourceAppName = "Copia · \(t.label)"
        new.sourceBundleID = AppPaths.bundleID
        env.clipboard.insert(new)
        env.selectedClipID = env.clipboard.items.first?.id
        Toast.shared.show("\(t.label) copied", icon: "wand.and.stars")
    }
}
