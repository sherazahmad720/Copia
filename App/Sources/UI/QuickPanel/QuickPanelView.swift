import SwiftUI
import AppKit

struct QuickPanelRoot: View {
    let env: AppEnvironment
    let model: QuickPanelModel

    var body: some View {
        QuickPanelView(env: env, model: model)
            .themed(env.theme.theme)
    }
}

struct QuickPanelView: View {
    let env: AppEnvironment
    @Bindable var model: QuickPanelModel
    @Environment(\.theme) private var theme
    @Environment(\.accessibilityReduceMotion) private var reduceMotion
    @FocusState private var searchFocused: Bool
    @Namespace private var tabs

    var body: some View {
        VStack(spacing: 0) {
            header
            searchBar
            if model.mode == .clipboard { filterBar }
            Divider().overlay(theme.border)
            content
            Divider().overlay(theme.border)
            footer
        }
        .background(alignment: .top) {
            // Sky at the top, clearing into the page.
            ZStack(alignment: .top) {
                theme.background
                LinearGradient(colors: [theme.sidebar, theme.background], startPoint: .top, endPoint: .bottom).frame(height: 170)
            }
        }
        .overlay(RoundedRectangle(cornerRadius: theme.cardRadius, style: .continuous).strokeBorder(theme.border, lineWidth: 1))
        .clipShape(RoundedRectangle(cornerRadius: theme.cardRadius, style: .continuous))
        .overlay(alignment: .bottomTrailing) {
            if model.showActions { ActionMenu(model: model).padding(.trailing, 14).padding(.bottom, 44) }
        }
        .onChange(of: model.focusToken) { _, _ in focusSearch() }
        .onAppear(perform: focusSearch)
    }

    private func focusSearch() {
        if model.mode.needsVault && !env.vault.isUnlocked { return }   // the password field takes focus
        DispatchQueue.main.async { searchFocused = true }
    }

    // MARK: Header

    private var header: some View {
        HStack(spacing: 4) {
            ForEach(QuickPanelModel.Mode.allCases) { m in
                Button { model.mode = m; model.focusToken &+= 1 } label: {
                    HStack(spacing: 6) {
                        Image(systemName: m.symbol).font(theme.font(size: 11, weight: .semibold))
                        Text(m.label).font(theme.font(size: 12, weight: .semibold))
                    }
                    .foregroundStyle(model.mode == m ? theme.text : theme.textSecondary)
                    .padding(.horizontal, 10).padding(.vertical, 5)
                    .background {
                        if model.mode == m {
                            RoundedRectangle(cornerRadius: theme.buttonRadius).fill(theme.surface)
                                .overlay(RoundedRectangle(cornerRadius: theme.buttonRadius).stroke(theme.border, lineWidth: 1))
                                .matchedGeometryEffect(id: "tab", in: tabs)
                        }
                    }
                    .contentShape(Rectangle())
                }
                .buttonStyle(.plain)
                .accessibilityAddTraits(model.mode == m ? .isSelected : [])
            }
            .animation(reduceMotion ? nil : .snappy(duration: 0.16), value: model.mode)
            Spacer()
            if model.mode == .clipboard && env.monitor.isPaused {
                Label("Paused", systemImage: "pause.circle.fill").font(theme.font(size: 11, weight: .medium))
                    .foregroundStyle(theme.warning)
            }
            if model.mode == .vault && env.vault.isUnlocked {
                IconButton(symbol: "lock.open.fill", help: "Lock vault (⌘L)", tint: theme.success, size: 11) { env.vault.lock() }
            }
            IconButton(symbol: model.showPreview ? "sidebar.trailing" : "sidebar.right", help: "Toggle preview (⌘Y)", size: 12) {
                model.showPreview.toggle()
                env.settings.value.showPreviewPane = model.showPreview
                env.quickPanel.resizeForPreview()
            }
            IconButton(symbol: "macwindow", help: "Open Copia (⌘O)", size: 12) { env.quickPanel.hide(); env.openMain() }
        }
        .padding(.horizontal, 12).padding(.top, 14).padding(.bottom, 8)
    }

    private var searchBar: some View {
        SearchField(text: model.showActions ? $model.actionQuery : $model.query, placeholder: placeholder, focus: $searchFocused, large: true)
            .disabled(model.mode.needsVault && !env.vault.isUnlocked)
            .overlay(alignment: .topTrailing) {
                // Perched on the search field, unless there's no room or it's already standing in the empty list.
                if model.showPreview && !locked && model.count > 0 {
                    Magpie(pose: pose, height: 46)
                        .background(alignment: .topLeading) { SkyLight(size: 17).offset(x: -2, y: 5) }
                        .padding(.trailing, 104).offset(y: -46)
                }
            }
            .padding(.horizontal, 12).padding(.bottom, 10)
    }

    private var locked: Bool { model.mode.needsVault && !env.vault.isUnlocked }

    private var pose: Magpie.Pose {
        if !(model.showActions ? model.actionQuery : model.query).isEmpty { return .search }
        if model.mode.needsVault { return .key }
        return env.monitor.isPaused ? .sleep : .alert
    }

    private var placeholder: String {
        if model.showActions { return "Search actions" }
        switch model.mode {
        case .clipboard: return "Search \(counted(env.clipboard.items.count, "clipboard item"))"
        case .snippets: return "Search snippets"
        case .codes: return env.vault.isUnlocked ? "Search 2FA codes" : "Vault is locked"
        case .vault: return env.vault.isUnlocked ? "Search vault or #tag" : "Vault is locked"
        }
    }

    private var filterBar: some View {
        HStack(spacing: 8) {
            ScrollViewReader { proxy in
                ScrollView(.horizontal, showsIndicators: false) {
                    HStack(spacing: 6) {
                        ForEach(model.filters) { f in
                            Pill(title: f.label, selected: model.filter == f) { model.filter = f; model.focusToken &+= 1 }.id(f)
                        }
                    }
                    .padding(.vertical, 1).padding(.leading, 12)
                }
                .onChange(of: model.filter) { _, f in proxy.scrollTo(f) }
            }
            if model.query.isEmpty { KeyCap("← →").help("Change the filter").padding(.trailing, 12) }
        }
        .padding(.bottom, 8)
    }

    // MARK: Content

    @ViewBuilder private var content: some View {
        HStack(spacing: 0) {
            // With nothing to preview, the message gets the whole width.
            let split = model.showPreview && !locked && model.count > 0
            list.frame(width: split ? 360 : nil).frame(maxWidth: split ? nil : .infinity)
                .environment(\.searchText, model.query)
            if split {
                Divider().overlay(theme.border)
                preview.frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .topLeading)
                    .environment(\.searchText, model.query)
            }
        }
        .frame(maxHeight: .infinity)
    }

    @ViewBuilder private var list: some View {
        switch model.mode {
        case .clipboard: clipList
        case .snippets: snippetList
        case .codes:
            if env.vault.isUnlocked { codeList } else { VaultPanelLock(env: env, model: model) }
        case .vault:
            if env.vault.isUnlocked { vaultList } else { VaultPanelLock(env: env, model: model) }
        }
    }

    private var codeList: some View {
        let items = model.codeResults
        return Group {
            if items.isEmpty {
                EmptyState(pose: model.query.isEmpty ? .key : .search, title: model.query.isEmpty ? "No 2FA codes yet" : "No matches",
                           message: model.query.isEmpty ? "Import from Google Authenticator or add a 2FA secret to any login in the Vault." : "")
            } else {
                ScrollViewReader { proxy in
                    ScrollView {
                        TimelineView(.periodic(from: .now, by: 1)) { ctx in
                            LazyVStack(spacing: theme.rowSpacing) {
                                ForEach(Array(items.enumerated()), id: \.element.id) { idx, v in
                                    CodeRow(item: v, date: ctx.date, index: idx, selected: idx == model.selected)
                                        .id(v.id)
                                        .onTapGesture(count: 2) { env.quickPanel.typeCode(v) }
                                        .simultaneousGesture(TapGesture().onEnded { model.selected = idx })
                                }
                            }
                            .padding(6)
                        }
                    }
                    .onChange(of: model.selected) { _, new in
                        if items.indices.contains(new) { proxy.scrollTo(items[new].id) }
                    }
                }
            }
        }
    }

    private var clipList: some View {
        let items = model.clipResults
        return Group {
            if items.isEmpty {
                EmptyState(pose: model.query.isEmpty ? .alert : .search, title: model.query.isEmpty ? "Nothing copied yet" : "No matches",
                           message: model.query.isEmpty ? "Copy anything — text, links, images, files — and it shows up here." : "")
            } else {
                ScrollViewReader { proxy in
                    ScrollView {
                        LazyVStack(spacing: theme.rowSpacing) {
                            ForEach(Array(items.enumerated()), id: \.element.id) { idx, item in
                                ClipRow(item: item, index: idx, selected: idx == model.selected)
                                    .id(item.id)
                                    .onTapGesture(count: 2) { env.quickPanel.pasteClip(item, plain: false) }
                                    .simultaneousGesture(TapGesture().onEnded { model.selected = idx })
                            }
                        }
                        .padding(6)
                    }
                    .onChange(of: model.selected) { _, new in
                        if items.indices.contains(new) { proxy.scrollTo(items[new].id) }
                    }
                }
            }
        }
    }

    private var snippetList: some View {
        let items = model.snippetResults
        return Group {
            if items.isEmpty {
                EmptyState(pose: model.query.isEmpty ? .carry : .search, title: model.query.isEmpty ? "No snippets" : "No matches", message: !model.query.isEmpty ? "" : "Create snippets in Copia, then type \(env.settings.value.snippetTrigger)keyword anywhere.")
            } else {
                ScrollViewReader { proxy in
                    ScrollView {
                        LazyVStack(spacing: theme.rowSpacing) {
                            ForEach(Array(items.enumerated()), id: \.element.id) { idx, s in
                                SnippetRow(snippet: s, index: idx, selected: idx == model.selected)
                                    .id(s.id)
                                    .onTapGesture(count: 2) { env.quickPanel.insertSnippet(s) }
                                    .simultaneousGesture(TapGesture().onEnded { model.selected = idx })
                            }
                        }
                        .padding(6)
                    }
                    .onChange(of: model.selected) { _, new in
                        if items.indices.contains(new) { proxy.scrollTo(items[new].id) }
                    }
                }
            }
        }
    }

    private var vaultList: some View {
        let items = model.vaultResults
        return Group {
            if items.isEmpty {
                EmptyState(pose: model.query.isEmpty ? .key : .search, title: model.query.isEmpty ? "Vault is empty" : "No matches",
                           message: model.query.isEmpty ? "Add logins in Copia or save them from Chrome." : "")
            } else {
                ScrollViewReader { proxy in
                    ScrollView {
                        LazyVStack(spacing: theme.rowSpacing) {
                            ForEach(Array(items.enumerated()), id: \.element.id) { idx, v in
                                VaultRow(item: v, selected: idx == model.selected)
                                    .id(v.id)
                                    .onTapGesture(count: 2) { env.quickPanel.vaultPrimary(v) }
                                    .simultaneousGesture(TapGesture().onEnded { model.selected = idx })
                            }
                        }
                        .padding(6)
                    }
                    .onChange(of: model.selected) { _, new in
                        if items.indices.contains(new) { proxy.scrollTo(items[new].id) }
                    }
                }
            }
        }
    }

    @ViewBuilder private var preview: some View {
        switch model.mode {
        case .clipboard:
            if let item = model.selectedClip { ClipPreview(item: item, compact: true) } else { Color.clear }
        case .snippets:
            if let s = model.selectedSnippet { SnippetPreview(snippet: s) } else { Color.clear }
        case .codes:
            if env.vault.isUnlocked, let v = model.selectedCode { CodePreview(item: v) } else { Color.clear }
        case .vault:
            if env.vault.isUnlocked, let v = model.selectedVault { VaultQuickPreview(item: v) } else { Color.clear }
        }
    }

    // MARK: Footer

    private var footer: some View {
        HStack(spacing: 14) {
            switch model.mode {
            case _ where locked:
                KeyHint(key: "↩", label: "Unlock")
            case .clipboard:
                KeyHint(key: "↩", label: "Paste")
                KeyHint(key: "⇧↩", label: "Plain")
                KeyHint(key: "⌘P", label: model.selectedClip?.isPinned == true ? "Unpin" : "Pin")
                if env.clipboard.canUndoDelete && model.query.isEmpty {
                    KeyHint(key: "⌘Z", label: "Undo delete")
                } else {
                    KeyHint(key: "⌘⌫", label: "Delete")
                }
            case .snippets:
                KeyHint(key: "↩", label: "Insert")
                KeyHint(key: "⌘C", label: "Copy")
            case .codes:
                KeyHint(key: "↩", label: "Type code")
                KeyHint(key: "⌘C", label: "Copy")
                KeyHint(key: "⌘1–9", label: "Quick")
            case .vault:
                KeyHint(key: "↩", label: "Password")
                KeyHint(key: "⇧↩", label: "User")
                KeyHint(key: "⌥↩", label: "Code")
                KeyHint(key: "⌃↩", label: "Fill")
            }
            Spacer()
            if !locked { KeyHint(key: "⌘K", label: "Actions") }
            KeyHint(key: "⇥", label: "Switch")
        }
        .padding(.horizontal, 14).padding(.vertical, 8)
        .background(theme.sidebar.opacity(0.6))
    }
}

// MARK: - Rows

struct ClipRow: View {
    let item: ClipItem
    let index: Int
    let selected: Bool
    @Environment(\.theme) private var theme
    @Environment(\.searchText) private var query

    var body: some View {
        HStack(spacing: 10) {
            ClipThumb(item: item, size: 30)
            VStack(alignment: .leading, spacing: 2) {
                MatchText(item.label(matching: query))
                    .font(item.looksLikeCode ? theme.font(size: 12, weight: .regular, design: .monospaced) : theme.font(size: 12.5, weight: .medium))
                    .foregroundStyle(theme.text)
                    .lineLimit(item.kind == .text ? 2 : 1)
                HStack(spacing: 5) {
                    SourceAppIcon(bundleID: item.sourceBundleID, size: 11)
                    MatchText(meta).font(theme.font(size: 10.5)).foregroundStyle(theme.textTertiary).lineLimit(1)
                }
            }
            Spacer(minLength: 4)
            if item.isSensitive { Image(systemName: "eye.slash.fill").font(theme.font(size: 10)).foregroundStyle(theme.warning).help("Sensitive — auto-deletes") }
            if item.isPinned { Image(systemName: "pin.fill").font(theme.font(size: 10)).foregroundStyle(theme.treasure) }
            if index < 9 {
                Text("⌘\(index + 1)").font(theme.keyFont(10, weight: .medium))
                    .foregroundStyle(selected ? theme.textSecondary : theme.textTertiary)
            }
        }
        .rowChrome(selected: selected)
    }

    private var meta: String {
        var parts: [String] = []
        if let app = item.sourceAppName { parts.append(app) }
        parts.append(item.copiedAt.shortRelative)
        if !item.tags.isEmpty { parts.append(item.tags.map { "#\($0)" }.joined(separator: " ")) }
        return parts.joined(separator: " · ")
    }
}

struct ClipThumb: View {
    let item: ClipItem
    var size: CGFloat = 30
    @Environment(\.theme) private var theme

    var body: some View {
        Group {
            if item.kind == .image, let name = item.imageFile, let img = ImageStore.thumbnail(name) {
                Image(nsImage: img).resizable().aspectRatio(contentMode: .fill)
            } else if item.kind == .color, let t = item.text {
                ColorSwatch(hex: t.trimmingCharacters(in: .whitespacesAndNewlines))
            } else if item.kind == .file, let url = item.fileURLs.first {
                Image(nsImage: NSWorkspace.shared.icon(forFile: url.path)).resizable()
            } else {
                IconTile(symbol: item.kind.symbol, size: size, tint: theme.tint(item.kind))
            }
        }
        .frame(width: size, height: size)
        .clipShape(RoundedRectangle(cornerRadius: size * 0.28, style: .continuous))
    }
}

struct SnippetRow: View {
    let snippet: Snippet
    let index: Int
    let selected: Bool
    @Environment(\.theme) private var theme

    var body: some View {
        HStack(spacing: 10) {
            VStack(alignment: .leading, spacing: 2) {
                MatchText(snippet.displayTitle).font(theme.font(size: 12.5, weight: .medium)).foregroundStyle(theme.text).lineLimit(1)
                MatchText(snippet.preview).font(theme.font(size: 11)).foregroundStyle(theme.textTertiary).lineLimit(1)
            }
            Spacer(minLength: 4)
            if snippet.vaultLink != nil { Image(systemName: "link").font(theme.font(size: 10)).foregroundStyle(theme.accent) }
            else if snippet.isProtected { Image(systemName: "lock.fill").font(theme.font(size: 10)).foregroundStyle(theme.warning) }
            // On the right, so titles line up whatever the keyword's length.
            if !snippet.keyword.isEmpty { KeywordChip(keyword: snippet.keyword).layoutPriority(1) }
        }
        .rowChrome(selected: selected)
    }
}

struct VaultAvatar: View {
    let item: VaultItem
    var size: CGFloat = 30
    @Environment(\.theme) private var theme

    var body: some View {
        let palette: [UInt32] = [0x0D6E80, 0x2A62B8, 0x6450BE, 0x1F7A5A, 0xA84A28, 0x9E3A6C, 0x7D5C0E, 0x4A6272]   // all readable under white
        let key = item.primaryHost ?? item.title
        let idx = abs(key.unicodeScalars.reduce(0) { $0 &+ Int($1.value) }) % palette.count
        ZStack {
            RoundedRectangle(cornerRadius: size * 0.28, style: .continuous).fill(Color(hex: palette[idx]))
            if item.kind == .login {
                Text(String((item.title.first ?? "?")).uppercased())
                    .font(theme.display(size * 0.45, .bold))
                    .foregroundStyle(.white)
            } else {
                Image(systemName: item.kind.symbol).font(theme.font(size: size * 0.4, weight: .semibold)).foregroundStyle(.white)
            }
        }
        .frame(width: size, height: size)
    }
}

struct VaultRow: View {
    let item: VaultItem
    let selected: Bool
    @Environment(\.theme) private var theme

    var body: some View {
        HStack(spacing: 10) {
            VaultAvatar(item: item)
            VStack(alignment: .leading, spacing: 2) {
                MatchText(item.title).font(theme.font(size: 12.5, weight: .medium)).foregroundStyle(theme.text).lineLimit(1)
                MatchText(item.subtitle).font(theme.font(size: 11)).foregroundStyle(theme.textTertiary).lineLimit(1)
            }
            Spacer(minLength: 4)
            if item.hasTOTP { Image(systemName: "ellipsis.rectangle").font(theme.font(size: 10)).foregroundStyle(theme.textTertiary) }
            if item.favorite { Image(systemName: "star.fill").font(theme.font(size: 10)).foregroundStyle(theme.treasure) }
        }
        .rowChrome(selected: selected)
    }
}

// MARK: - Previews

struct ClipPreview: View {
    let item: ClipItem
    /// The quick panel shows where an item came from here; the main window has that in its header.
    var compact = false
    @Environment(\.theme) private var theme

    var body: some View {
        VStack(alignment: .leading, spacing: 0) {
            ScrollView {
                VStack(alignment: .leading, spacing: 12) {
                    contentView
                }
                .frame(maxWidth: .infinity, alignment: .leading)
                .padding(compact ? 14 : 18)
            }
            if compact {
                Divider().overlay(theme.border)
                metaView.padding(.horizontal, 14).padding(.vertical, 10)
            }
        }
    }

    @ViewBuilder private var contentView: some View {
        switch item.kind {
        case .image:
            if let name = item.imageFile, let img = ImageStore.image(name) {
                Image(nsImage: img).resizable().aspectRatio(contentMode: .fit)
                    .clipShape(RoundedRectangle(cornerRadius: theme.rowRadius))
                    .overlay(RoundedRectangle(cornerRadius: theme.rowRadius).stroke(theme.border, lineWidth: 1))
                    .frame(maxWidth: .infinity)
            }
        case .color:
            ColorPreview(hex: (item.text ?? "").trimmingCharacters(in: .whitespacesAndNewlines))
        case .link:
            if let url = item.linkURL, let host = url.host() {
                VStack(alignment: .leading, spacing: 4) {
                    MatchText(host.hasPrefix("www.") ? String(host.dropFirst(4)) : host)
                        .font(theme.display(17, .bold)).foregroundStyle(theme.text)
                    MatchText(url.absoluteString)
                        .font(theme.font(size: 12)).foregroundStyle(theme.textSecondary)
                        .textSelection(.enabled).fixedSize(horizontal: false, vertical: true)
                }
                Button { NSWorkspace.shared.open(url) } label: { Label("Open link", systemImage: "arrow.up.right") }
                    .buttonStyle(SecondaryButtonStyle())
            } else { plain }
        case .file:
            ForEach(item.fileURLs, id: \.self) { url in
                HStack(spacing: 10) {
                    Image(nsImage: NSWorkspace.shared.icon(forFile: url.path)).resizable().frame(width: 32, height: 32)
                    VStack(alignment: .leading, spacing: 1) {
                        Text(url.lastPathComponent).font(theme.font(size: 13, weight: .medium)).foregroundStyle(theme.text)
                        Text(url.deletingLastPathComponent().path).font(theme.font(size: 11)).foregroundStyle(theme.textTertiary)
                            .lineLimit(1).truncationMode(.middle)
                    }
                }
            }
        case .text: plain
        }
    }

    private var plain: some View {
        MatchText(String((item.text ?? "").prefix(compact ? 6000 : 60000)))
            .font(theme.font(size: compact ? 12.5 : 13, design: item.looksLikeCode ? .monospaced : .default))
            .lineSpacing(item.looksLikeCode ? 2 : 3)
            .foregroundStyle(theme.text)
            .textSelection(.enabled)
            .frame(maxWidth: .infinity, alignment: .leading)
    }

    private var metaView: some View {
        VStack(alignment: .leading, spacing: 6) {
            HStack(spacing: 6) {
                SourceAppIcon(bundleID: item.sourceBundleID, size: 14)
                Text(item.sourceAppName ?? "Unknown app").font(theme.font(size: 11.5, weight: .medium)).foregroundStyle(theme.textSecondary)
                Spacer()
                Text(item.copiedAt.formatted(date: .abbreviated, time: .shortened)).font(theme.font(size: 11)).foregroundStyle(theme.textTertiary)
            }
            if !stats.isEmpty { Text(stats).font(theme.font(size: 11)).foregroundStyle(theme.textTertiary) }
            if !item.tags.isEmpty {
                FlowLayout(spacing: 4) { ForEach(item.tags, id: \.self) { TagChip(tag: $0) } }
            }
            SensitiveNote(item: item)
        }
    }

    private var stats: String {
        [item.stats, item.useCount > 0 ? "used \(item.useCount)×" : ""].filter { !$0.isEmpty }.joined(separator: " · ")
    }
}

struct SensitiveNote: View {
    let item: ClipItem
    @Environment(\.theme) private var theme
    var body: some View {
        if item.isSensitive, let exp = item.expiresAt {
            Label("Sensitive · deletes \(exp.formatted(.relative(presentation: .named)))", systemImage: "eye.slash")
                .font(theme.font(size: 11)).foregroundStyle(theme.warning)
        }
    }
}

/// A big swatch plus the colour written the ways people paste it.
struct ColorPreview: View {
    let hex: String
    @Environment(\.theme) private var theme

    var body: some View {
        VStack(alignment: .leading, spacing: 12) {
            RoundedRectangle(cornerRadius: theme.rowRadius).fill(Color(hexString: hex) ?? .gray).frame(height: 110)
                .overlay(RoundedRectangle(cornerRadius: theme.rowRadius).stroke(theme.border, lineWidth: 1))
            VStack(spacing: 2) {
                ForEach(Self.formats(hex), id: \.0) { name, value in
                    HStack(spacing: 10) {
                        Text(name).font(theme.font(size: 11, weight: .semibold)).foregroundStyle(theme.textTertiary).frame(width: 36, alignment: .leading)
                        Text(value).font(theme.font(size: 12.5, design: .monospaced)).foregroundStyle(theme.text).textSelection(.enabled)
                        Spacer()
                        IconButton(symbol: "doc.on.doc", help: "Copy \(name)", size: 11) {
                            AppEnvironment.shared.paste.writeText(value); Toast.shared.show("\(name) copied")
                        }
                    }
                }
            }
        }
    }

    static func formats(_ hex: String) -> [(String, String)] {
        guard let c = Color(hexString: hex), let n = NSColor(c).usingColorSpace(.sRGB) else { return [("HEX", hex)] }
        let (r, g, b) = (n.redComponent, n.greenComponent, n.blueComponent)
        let hi = max(r, g, b), lo = min(r, g, b), d = hi - lo, l = (hi + lo) / 2
        let s = d == 0 ? 0 : d / (1 - abs(2 * l - 1))
        var h: CGFloat = 0
        if d > 0 {
            if hi == r { h = ((g - b) / d).truncatingRemainder(dividingBy: 6) } else if hi == g { h = (b - r) / d + 2 } else { h = (r - g) / d + 4 }
            h *= 60
            if h < 0 { h += 360 }
        }
        func i(_ v: CGFloat) -> Int { Int((v * 255).rounded()) }
        func p(_ v: CGFloat) -> Int { Int((v * 100).rounded()) }
        return [("HEX", String(format: "#%02X%02X%02X", i(r), i(g), i(b))),
                ("RGB", "rgb(\(i(r)), \(i(g)), \(i(b)))"),
                ("HSL", "hsl(\(Int(h.rounded()) % 360), \(p(s))%, \(p(l))%)")]
    }
}

struct SnippetPreview: View {
    let snippet: Snippet
    @Environment(\.theme) private var theme

    var body: some View {
        VStack(alignment: .leading, spacing: 10) {
            HStack {
                Text(snippet.displayTitle).font(theme.display(16, .bold)).foregroundStyle(theme.text)
                Spacer()
                if !snippet.folder.isEmpty { Text(snippet.folder).font(theme.font(size: 11)).foregroundStyle(theme.textTertiary) }
            }
            Text("Type \(AppEnvironment.shared.settings.value.snippetTrigger)\(snippet.keyword)")
                .font(theme.font(size: 11.5, design: .monospaced)).foregroundStyle(theme.accent)
            Divider().overlay(theme.border)
            ScrollView {
                Text(snippet.vaultLink.map { "Linked to \(AppEnvironment.shared.linkDescription($0) ?? "a vault item") — always types its current value." }
                     ?? (snippet.isProtected ? "Protected — unlock the vault to view." : snippet.content))
                    .font(theme.font(size: 12.5)).lineSpacing(3).foregroundStyle(theme.text).textSelection(.enabled)
                    .frame(maxWidth: .infinity, alignment: .leading)
            }
            if snippet.useCount > 0 {
                Text("Used \(snippet.useCount)×").font(theme.font(size: 11)).foregroundStyle(theme.textTertiary)
            }
        }
        .padding(14)
    }
}

/// The selected vault item, with the key that copies each field beside it.
struct VaultQuickPreview: View {
    let item: VaultItem
    @Environment(\.theme) private var theme

    var body: some View {
        VStack(alignment: .leading, spacing: 14) {
            HStack(spacing: 12) {
                VaultAvatar(item: item, size: 40)
                VStack(alignment: .leading, spacing: 2) {
                    Text(item.title).font(theme.display(16, .bold)).foregroundStyle(theme.text).lineLimit(2)
                    Text(item.kind.label).font(theme.font(size: 11)).foregroundStyle(theme.textTertiary)
                }
            }
            VStack(alignment: .leading, spacing: 0) {
                switch item.kind {
                case .login:
                    field("Username", item.username, key: "⇧↩")
                    field("Password", String(repeating: "•", count: min(14, max(8, item.password.count))), key: "↩")
                    if let cfg = TOTPConfig.parse(item.totpSecret), item.hasTOTP { row("Code", key: "⌥↩") { TOTPView(config: cfg) } }
                    if let u = item.urls.first { field("Website", u) }
                case .card:
                    field("Cardholder", item.cardholder)
                    field("Number", item.subtitle, key: "↩")
                    field("Expires", item.cardExpiry)
                case .note:
                    field("Secure note", "Hidden until you copy it", key: "↩")
                case .otp:
                    field("Account", item.username)
                    if let cfg = TOTPConfig.parse(item.totpSecret) { row("Code", key: "↩") { TOTPView(config: cfg) } }
                }
            }
            if !item.tags.isEmpty { FlowLayout(spacing: 4) { ForEach(item.tags, id: \.self) { TagChip(tag: $0) } } }
        }
        .frame(maxWidth: .infinity, alignment: .leading)
        .padding(18)
    }

    @ViewBuilder private func field(_ label: String, _ value: String, key: String? = nil) -> some View {
        if !value.isEmpty {
            row(label, key: key) { Text(value).font(theme.font(size: 13)).foregroundStyle(theme.text).lineLimit(1).truncationMode(.middle) }
        }
    }

    private func row(_ label: String, key: String?, @ViewBuilder _ content: () -> some View) -> some View {
        HStack(spacing: 10) {
            VStack(alignment: .leading, spacing: 3) {
                Text(label).font(theme.font(size: 11, weight: .medium)).foregroundStyle(theme.textTertiary)
                content()
            }
            Spacer(minLength: 4)
            if let key { KeyCap(key) }
        }
        .padding(.vertical, 9)
        .overlay(alignment: .bottom) { Rectangle().fill(theme.border).frame(height: 1) }
    }
}

/// The selected 2FA code, large enough to read across a desk. Shows the next code when this one is about to expire.
struct CodePreview: View {
    let item: VaultItem
    @Environment(\.theme) private var theme

    var body: some View {
        VStack(alignment: .leading, spacing: 18) {
            HStack(spacing: 12) {
                VaultAvatar(item: item, size: 40)
                VStack(alignment: .leading, spacing: 2) {
                    Text(item.title).font(theme.display(16, .bold)).foregroundStyle(theme.text).lineLimit(2)
                    if !item.subtitle.isEmpty { Text(item.subtitle).font(theme.font(size: 12)).foregroundStyle(theme.textSecondary).lineLimit(1) }
                }
            }
            if let cfg = TOTPConfig.parse(item.totpSecret) {
                TimelineView(.periodic(from: .now, by: 1)) { ctx in
                    let left = cfg.secondsRemaining(at: ctx.date)
                    VStack(alignment: .leading, spacing: 10) {
                        HStack(spacing: 14) {
                            Text(TOTPConfig.grouped(cfg.code(at: ctx.date)))
                                .font(theme.font(size: 42, weight: .semibold, design: .monospaced))
                                .minimumScaleFactor(0.6).lineLimit(1)
                                .foregroundStyle(left <= 5 ? theme.danger : theme.text)
                                .textSelection(.enabled)
                            CountdownRing(remaining: left, period: cfg.period, size: 34)
                        }
                        Text(left <= 10 ? "Next: \(TOTPConfig.grouped(cfg.code(at: ctx.date.addingTimeInterval(Double(cfg.period)))))" : "New code in \(left) seconds")
                            .font(theme.font(size: 12, weight: .medium)).monospacedDigit().foregroundStyle(theme.textSecondary)
                    }
                }
            } else {
                Text("This item's secret key isn't valid.").font(theme.font(size: 12.5)).foregroundStyle(theme.danger)
            }
        }
        .frame(maxWidth: .infinity, alignment: .leading)
        .padding(18)
    }
}

struct CountdownRing: View {
    let remaining: Int
    let period: Int
    var size: CGFloat = 24
    @Environment(\.theme) private var theme

    var body: some View {
        ZStack {
            Circle().stroke(theme.textTertiary.opacity(0.28), lineWidth: size * 0.11)
            Circle().trim(from: 0, to: CGFloat(remaining) / CGFloat(max(period, 1)))
                .stroke(remaining <= 5 ? theme.danger : theme.accent, style: StrokeStyle(lineWidth: size * 0.11, lineCap: .round))
                .rotationEffect(.degrees(-90))
            Text("\(remaining)").font(theme.keyFont(size * 0.38, weight: .bold)).foregroundStyle(theme.textSecondary)
        }
        .padding(size * 0.055)
        .frame(width: size, height: size)
        .accessibilityLabel("\(remaining) seconds left")
    }
}

struct TOTPView: View {
    let config: TOTPConfig
    var onCopy: ((String) -> Void)? = nil
    @Environment(\.theme) private var theme

    var body: some View {
        TimelineView(.periodic(from: .now, by: 1)) { ctx in
            let code = config.code(at: ctx.date)
            let remaining = config.secondsRemaining(at: ctx.date)
            HStack(spacing: 10) {
                Text(TOTPConfig.grouped(code))
                    .font(theme.font(size: 20, weight: .semibold, design: .monospaced)).foregroundStyle(theme.text)
                CountdownRing(remaining: remaining, period: config.period, size: 24)
                if let onCopy {
                    IconButton(symbol: "doc.on.doc", help: "Copy code") { onCopy(code) }
                }
            }
        }
    }
}

struct VaultPanelLock: View {
    let env: AppEnvironment
    @Bindable var model: QuickPanelModel
    @Environment(\.theme) private var theme
    @FocusState private var pwFocused: Bool

    var body: some View {
        VStack(spacing: 14) {
            Magpie(pose: env.vault.state == .missing ? .key : .sleep, height: 96)
            if env.vault.state == .missing {
                Text("No vault yet").font(theme.font(size: 14, weight: .semibold)).foregroundStyle(theme.text)
                Button("Create your vault…") { env.quickPanel.hide(); env.openMain(.vault) }.buttonStyle(PrimaryButtonStyle())
            } else {
                Text("Vault locked").font(theme.font(size: 14, weight: .semibold)).foregroundStyle(theme.text)
                HStack {
                    SecureField("Master password", text: $model.unlockPassword)
                        .textFieldStyle(.plain)
                        .font(theme.font(size: 13))
                        .padding(.horizontal, 10).padding(.vertical, 7)
                        .background(RoundedRectangle(cornerRadius: theme.buttonRadius).fill(theme.elevated))
                        .overlay(RoundedRectangle(cornerRadius: theme.buttonRadius).stroke(theme.border, lineWidth: 1))
                        .focusRing(pwFocused, radius: theme.buttonRadius)
                        .onSubmit { env.quickPanel.unlockWithPassword() }
                        .focused($pwFocused)
                        .frame(width: 220)
                    if env.vault.canUseBiometrics {
                        IconButton(symbol: "touchid", help: "Unlock with Touch ID", tint: theme.accent, size: 16) {
                            env.quickPanel.unlockWithBiometrics()
                        }
                    }
                }
                if env.vault.isWorking { ProgressView().controlSize(.small) }
                if let err = model.unlockError {
                    Text(err).font(theme.font(size: 11.5)).foregroundStyle(theme.danger)
                }
            }
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity)
        .onAppear { DispatchQueue.main.async { pwFocused = true } }
        .onChange(of: model.focusToken) { _, _ in DispatchQueue.main.async { pwFocused = true } }
    }
}

struct ActionMenu: View {
    let model: QuickPanelModel
    @Environment(\.theme) private var theme

    var body: some View {
        let actions = model.visibleActions
        VStack(alignment: .leading, spacing: 0) {
            Text(actions.isEmpty ? "No matching actions" : "Actions").font(theme.font(size: 10.5, weight: .bold)).foregroundStyle(theme.textTertiary)
                .padding(.horizontal, 12).padding(.top, 10).padding(.bottom, 4)
            ScrollViewReader { proxy in
                ScrollView {
                    VStack(spacing: 1) {
                        ForEach(Array(actions.enumerated()), id: \.element.id) { idx, a in
                            HStack(spacing: 8) {
                                Image(systemName: a.symbol).frame(width: 16)
                                    .foregroundStyle(a.destructive ? theme.danger : theme.textSecondary)
                                MatchText(a.title).font(theme.font(size: 12.5)).lineLimit(1)
                                    .foregroundStyle(a.destructive ? theme.danger : theme.text)
                                Spacer()
                                if !a.shortcut.isEmpty { Text(a.shortcut).font(theme.keyFont(11, weight: .medium)).foregroundStyle(theme.textTertiary) }
                            }
                            .padding(.horizontal, 10).padding(.vertical, 6)
                            .background(RoundedRectangle(cornerRadius: theme.chipRadius).fill(idx == model.actionSelected ? theme.selection : .clear))
                            .contentShape(Rectangle())
                            .onTapGesture { a.run(); model.showActions = false }
                            .id(idx)
                        }
                    }
                    .padding(4)
                }
                .onChange(of: model.actionSelected) { _, n in proxy.scrollTo(n) }
            }
        }
        .frame(width: 290, height: min(340, CGFloat(actions.count) * 30 + 40))
        .environment(\.searchText, model.actionQuery)
        .background(RoundedRectangle(cornerRadius: theme.cardRadius).fill(theme.elevated).modifier(SoftShadow()))
        .overlay(RoundedRectangle(cornerRadius: theme.cardRadius).stroke(theme.border, lineWidth: 1))
    }
}

/// 2FA row: big live code + countdown ring (Codes tab).
struct CodeRow: View {
    let item: VaultItem
    let date: Date
    let index: Int
    let selected: Bool
    @Environment(\.theme) private var theme

    var body: some View {
        let cfg = TOTPConfig.parse(item.totpSecret)
        let code = cfg?.code(at: date) ?? "------"
        let remaining = cfg?.secondsRemaining(at: date) ?? 0
        let period = cfg?.period ?? 30
        HStack(spacing: 10) {
            VaultAvatar(item: item, size: 30)
            VStack(alignment: .leading, spacing: 1) {
                MatchText(item.title).font(theme.font(size: 12, weight: .medium)).foregroundStyle(theme.textSecondary).lineLimit(1)
                Text(TOTPConfig.grouped(code))
                    .font(theme.font(size: 19, weight: .semibold, design: .monospaced))
                    .foregroundStyle(remaining <= 5 ? theme.danger : theme.text)
                    .contentTransition(.numericText())
            }
            Spacer(minLength: 4)
            CountdownRing(remaining: remaining, period: period, size: 24)
            if index < 9 {
                Text("⌘\(index + 1)").font(theme.keyFont(10, weight: .medium)).foregroundStyle(theme.textTertiary)
            }
        }
        .rowChrome(selected: selected)
    }
}
