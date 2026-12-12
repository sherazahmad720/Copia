import SwiftUI
import AppKit

struct ClipboardScreen: View {
    @Bindable var env: AppEnvironment
    @Environment(\.theme) private var theme
    @State private var query = ""
    @State private var filter: ClipFilter = .all
    @State private var confirmClear = false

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
        .onAppear {
            if env.selectedClipID == nil { env.selectedClipID = items.first?.id }
        }
    }

    private var subtitle: String {
        let n = env.clipboard.items.count
        let pinned = env.clipboard.items.filter(\.isPinned).count
        return "\(n) of \(env.settings.value.historyLimit) items · \(pinned) pinned · \(env.clipboard.imageBytes.byteString) of images"
    }

    private var toolbar: some View {
        HStack(spacing: 10) {
            SearchField(text: $query, placeholder: "Search text, apps, tags…").frame(width: 300)
            ScrollView(.horizontal, showsIndicators: false) {
                HStack(spacing: 6) {
                    ForEach(filters) { f in Pill(title: f.label, selected: filter == f) { filter = f } }
                }
            }
        }
        .padding(.horizontal, 22).padding(.bottom, 12)
    }

    private var filters: [ClipFilter] {
        [.all, .pinned, .kind(.text), .kind(.link), .kind(.image), .kind(.file), .kind(.color)]
            + env.clipboard.allTags.map { ClipFilter.tag($0) }
    }

    private var list: some View {
        let list = items
        return Group {
            if list.isEmpty {
                EmptyState(symbol: "doc.on.clipboard", title: query.isEmpty ? "Your history is empty" : "No matches",
                           message: query.isEmpty ? "Copy something anywhere on your Mac. Press \(env.settings.value.hotkeyClipboard.display) to bring it back." : "")
            } else {
                ScrollView {
                    LazyVStack(spacing: theme.rowSpacing) {
                        ForEach(Array(list.enumerated()), id: \.element.id) { idx, item in
                            ClipRow(item: item, index: 99, selected: env.selectedClipID == item.id)
                                .onTapGesture { env.selectedClipID = item.id }
                                .contextMenu { contextMenu(item) }
                        }
                    }
                    .padding(8)
                }
            }
        }
        .background(theme.background)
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
        Button("Delete", role: .destructive) { env.clipboard.delete([item.id]) }
    }

    @ViewBuilder private var detail: some View {
        if let id = env.selectedClipID, let item = env.clipboard.item(id) {
            ClipDetail(env: env, item: item).id(item.id)
        } else {
            EmptyState(symbol: "sidebar.right", title: "Select an item", message: "Preview, tag, transform or pin it here.")
        }
    }
}

private struct ClipDetail: View {
    let env: AppEnvironment
    let item: ClipItem
    @Environment(\.theme) private var theme
    @State private var title = ""

    var body: some View {
        VStack(alignment: .leading, spacing: 0) {
            HStack(spacing: 10) {
                ClipThumb(item: item, size: 34)
                VStack(alignment: .leading, spacing: 2) {
                    TextField("Name this item (optional)", text: $title)
                        .textFieldStyle(.plain)
                        .font(theme.font(size: 14, weight: .semibold))
                        .foregroundStyle(theme.text)
                        .onSubmit(saveTitle)
                    Text(item.kind.label.capitalized + " · copied " + item.copiedAt.formatted(.relative(presentation: .named)))
                        .font(theme.font(size: 11)).foregroundStyle(theme.textTertiary)
                }
                Spacer()
                IconButton(symbol: item.isPinned ? "pin.fill" : "pin", help: item.isPinned ? "Unpin" : "Pin",
                           tint: item.isPinned ? theme.accent : nil) { env.clipboard.togglePin(item.id) }
                IconButton(symbol: "trash", help: "Delete", tint: theme.danger) {
                    env.clipboard.delete([item.id]); env.selectedClipID = nil
                }
            }
            .padding(16)

            Divider().overlay(theme.border)
            ClipPreview(item: item).frame(maxHeight: .infinity)
            Divider().overlay(theme.border)

            VStack(alignment: .leading, spacing: 12) {
                SectionTitle(title: "Tags", symbol: "number")
                TagEditor(tags: item.tags, suggestions: env.clipboard.allTags) { env.clipboard.setTags(item.id, $0) }
                HStack(spacing: 8) {
                    Button { env.copy(item); Toast.shared.show("Copied") } label: { Label("Copy", systemImage: "doc.on.doc") }
                        .buttonStyle(PrimaryButtonStyle())
                    if item.kind == .text || item.kind == .link {
                        Button {
                            NativeMenu.show(TextTransform.allCases.map { t in
                                NativeMenu.Item(title: t.label, symbol: t.symbol) { transform(t) }
                            })
                        } label: { Label("Transform", systemImage: "wand.and.stars") }
                            .buttonStyle(SecondaryButtonStyle())
                        Button { env.saveAsSnippet(item) } label: { Label("Snippet", systemImage: "text.badge.plus") }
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
