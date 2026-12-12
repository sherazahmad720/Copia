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
    @FocusState private var searchFocused: Bool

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
        .background(ThemedBackdrop())
        .overlay(RoundedRectangle(cornerRadius: theme.panelRadius, style: .continuous)
            .stroke(theme.id == .riso ? theme.border : theme.border, lineWidth: theme.id == .riso ? 2.5 : 1))
        .clipShape(RoundedRectangle(cornerRadius: theme.panelRadius, style: .continuous))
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
                    .foregroundStyle(model.mode == m ? theme.text : theme.textTertiary)
                    .padding(.horizontal, 10).padding(.vertical, 5)
                    .background(RoundedRectangle(cornerRadius: min(theme.buttonRadius, 7)).fill(model.mode == m ? (theme.kindTags ? Color(hex: 0xFFE14D) : theme.surface) : .clear))
                    .overlay(RoundedRectangle(cornerRadius: min(theme.buttonRadius, 7)).stroke(model.mode == m ? theme.border : .clear, lineWidth: theme.id == .riso ? 2 : 1))
                }
                .buttonStyle(.plain)
            }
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
        .padding(.horizontal, 10).padding(.top, 10).padding(.bottom, 6)
    }

    private var searchBar: some View {
        SearchField(text: $model.query, placeholder: placeholder, focus: $searchFocused, large: true)
            .disabled(model.mode.needsVault && !env.vault.isUnlocked)
            .padding(.horizontal, 12).padding(.bottom, 8)
    }

    private var placeholder: String {
        switch model.mode {
        case .clipboard: return "Search \(env.clipboard.items.count) clipboard items"
        case .snippets: return "Search snippets"
        case .codes: return env.vault.isUnlocked ? "Search 2FA codes" : "Vault is locked"
        case .vault: return env.vault.isUnlocked ? "Search vault or #tag" : "Vault is locked"
        }
    }

    private var filterBar: some View {
        ScrollView(.horizontal, showsIndicators: false) {
            HStack(spacing: 6) {
                ForEach(model.filters) { f in
                    Pill(title: f.label, selected: model.filter == f) { model.filter = f; model.focusToken &+= 1 }
                }
            }
            .padding(.horizontal, 12)
        }
        .padding(.bottom, 8)
    }

    // MARK: Content

    @ViewBuilder private var content: some View {
        HStack(spacing: 0) {
            list.frame(width: model.showPreview ? 360 : nil)
            if model.showPreview {
                Divider().overlay(theme.border)
                preview.frame(maxWidth: .infinity, maxHeight: .infinity)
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
                EmptyState(symbol: "clock.badge.checkmark", title: model.query.isEmpty ? "No 2FA codes yet" : "No matches",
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
                EmptyState(symbol: "doc.on.clipboard", title: model.query.isEmpty ? "Nothing copied yet" : "No matches",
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
                EmptyState(symbol: "text.badge.plus", title: "No snippets", message: "Create snippets in Copia, then type \(env.settings.value.snippetTrigger)keyword anywhere.")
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
                EmptyState(symbol: "key", title: model.query.isEmpty ? "Vault is empty" : "No matches",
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
            if env.vault.isUnlocked, let v = model.selectedCode { VaultQuickPreview(item: v) } else { Color.clear }
        case .vault:
            if env.vault.isUnlocked, let v = model.selectedVault { VaultQuickPreview(item: v) } else { Color.clear }
        }
    }

    // MARK: Footer

    private var footer: some View {
        HStack(spacing: 14) {
            switch model.mode {
            case .clipboard:
                KeyHint(key: "↩", label: "Paste")
                KeyHint(key: "⇧↩", label: "Plain")
                KeyHint(key: "⌘P", label: "Pin")
                KeyHint(key: "⌘⌫", label: "Delete")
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
            KeyHint(key: "⌘K", label: "Actions")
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

    var body: some View {
        HStack(spacing: 10) {
            if theme.dropCapPinned && item.isPinned && (item.kind == .text || item.kind == .link) {
                Text(String(item.displayTitle.first ?? "•"))
                    .font(theme.display(26, .bold)).foregroundStyle(theme.accent)
                    .frame(width: 30, height: 30)
                    .overlay(alignment: .topTrailing) { Rectangle().fill(theme.accent).frame(width: 2, height: 12).offset(x: 4, y: -4) }
            } else {
                ClipThumb(item: item, size: 30)
            }
            VStack(alignment: .leading, spacing: 2) {
                Text(item.displayTitle)
                    .font(theme.font(size: 12.5, weight: .medium))
                    .foregroundStyle(theme.text)
                    .lineLimit(item.kind == .text ? 2 : 1)
                HStack(spacing: 5) {
                    SourceAppIcon(bundleID: item.sourceBundleID, size: 11)
                    Text(meta).font(theme.font(size: 10.5)).foregroundStyle(theme.textTertiary).lineLimit(1)
                }
            }
            Spacer(minLength: 4)
            if item.isSensitive { Image(systemName: "eye.slash.fill").font(theme.font(size: 10)).foregroundStyle(theme.warning).help("Sensitive — auto-deletes") }
            if item.isPinned { Image(systemName: "pin.fill").font(theme.font(size: 10)).foregroundStyle(theme.accent) }
            if index < 9 {
                Text("⌘\(index + 1)").font(theme.font(size: 10, weight: .medium, design: .rounded))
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
                IconTile(symbol: item.kind.symbol, size: size, fillOverride: theme.kindTags ? item.kind.risoColor : nil)
            }
        }
        .frame(width: size, height: size)
        .clipShape(RoundedRectangle(cornerRadius: theme.iconContainer == .circle && item.kind != .image ? size / 2 : min(theme.rowRadius + 2, 7), style: .continuous))
        .overlay(theme.id == .riso && (item.kind == .image || item.kind == .color) ? Rectangle().stroke(theme.border, lineWidth: 2) : nil)
    }
}

struct SnippetRow: View {
    let snippet: Snippet
    let index: Int
    let selected: Bool
    @Environment(\.theme) private var theme

    var body: some View {
        HStack(spacing: 10) {
            Text(snippet.keyword.isEmpty ? "—" : snippet.keyword)
                .font(theme.font(size: 11, weight: .semibold, design: .monospaced))
                .foregroundStyle(theme.accent)
                .padding(.horizontal, 6).padding(.vertical, 3)
                .background(RoundedRectangle(cornerRadius: min(theme.pillRadius, 6)).fill(theme.accentSoft))
                .overlay(theme.id == .riso ? Rectangle().stroke(theme.border, lineWidth: 1.5) : nil)
            VStack(alignment: .leading, spacing: 2) {
                Text(snippet.displayTitle).font(theme.font(size: 12.5, weight: .medium)).foregroundStyle(theme.text).lineLimit(1)
                Text(snippet.preview).font(theme.font(size: 11)).foregroundStyle(theme.textTertiary).lineLimit(1)
            }
            Spacer(minLength: 4)
            if snippet.vaultLink != nil { Image(systemName: "link").font(theme.font(size: 10)).foregroundStyle(theme.accent) }
            else if snippet.isProtected { Image(systemName: "lock.fill").font(theme.font(size: 10)).foregroundStyle(theme.warning) }
        }
        .rowChrome(selected: selected)
    }
}

struct VaultAvatar: View {
    let item: VaultItem
    var size: CGFloat = 30
    @Environment(\.theme) private var theme

    var body: some View {
        let palette: [UInt32] = [0x6C5CE7, 0x0984E3, 0x00B894, 0xE17055, 0xD63031, 0xE84393, 0x00CEC9, 0xFDCB6E]
        let key = item.primaryHost ?? item.title
        let idx = abs(key.unicodeScalars.reduce(0) { $0 &+ Int($1.value) }) % palette.count
        ZStack {
            Group {
                if theme.iconContainer == .circle { Circle().fill(Color(hex: palette[idx]).gradient) }
                else if theme.id == .riso { Rectangle().fill(Color(hex: palette[idx])).overlay(Rectangle().stroke(theme.border, lineWidth: 2)) }
                else if theme.id == .phosphor { RoundedRectangle(cornerRadius: 2).stroke(theme.accent, lineWidth: 1) }
                else if theme.id == .folio { RoundedRectangle(cornerRadius: 4).fill(theme.accent.opacity(0.12)) }
                else { RoundedRectangle(cornerRadius: 8, style: .continuous).fill(Color(hex: palette[idx]).gradient) }
            }
            if item.kind == .login {
                Text(String((item.title.first ?? "?")).uppercased())
                    .font(theme.display(size * 0.45, .bold))
                    .foregroundStyle(theme.id == .phosphor ? theme.accent : (theme.id == .folio ? theme.accent : .white))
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
                Text(item.title).font(theme.font(size: 12.5, weight: .medium)).foregroundStyle(theme.text).lineLimit(1)
                Text(item.subtitle).font(theme.font(size: 11)).foregroundStyle(theme.textTertiary).lineLimit(1)
            }
            Spacer(minLength: 4)
            if item.hasTOTP { Image(systemName: "clock.badge.checkmark").font(theme.font(size: 10)).foregroundStyle(theme.textTertiary) }
            if item.favorite { Image(systemName: "star.fill").font(theme.font(size: 10)).foregroundStyle(theme.warning) }
        }
        .rowChrome(selected: selected)
    }
}

// MARK: - Previews

struct ClipPreview: View {
    let item: ClipItem
    var compact = false
    @Environment(\.theme) private var theme

    var body: some View {
        VStack(alignment: .leading, spacing: 0) {
            ScrollView {
                VStack(alignment: .leading, spacing: 12) {
                    contentView
                }
                .frame(maxWidth: .infinity, alignment: .leading)
                .padding(14)
            }
            Divider().overlay(theme.border)
            metaView.padding(12)
        }
    }

    @ViewBuilder private var contentView: some View {
        switch item.kind {
        case .image:
            if let name = item.imageFile, let img = ImageStore.image(name) {
                Image(nsImage: img).resizable().aspectRatio(contentMode: .fit)
                    .clipShape(RoundedRectangle(cornerRadius: 8))
                    .frame(maxWidth: .infinity)
            }
        case .color:
            let hex = (item.text ?? "").trimmingCharacters(in: .whitespacesAndNewlines)
            ColorSwatch(hex: hex).frame(height: 120)
            Text(hex.uppercased()).font(theme.font(size: 15, weight: .semibold, design: .monospaced)).foregroundStyle(theme.text)
                .textSelection(.enabled)
        case .file:
            ForEach(item.fileURLs, id: \.self) { url in
                HStack(spacing: 8) {
                    Image(nsImage: NSWorkspace.shared.icon(forFile: url.path)).resizable().frame(width: 22, height: 22)
                    VStack(alignment: .leading, spacing: 1) {
                        Text(url.lastPathComponent).font(theme.font(size: 12.5, weight: .medium)).foregroundStyle(theme.text)
                        Text(url.deletingLastPathComponent().path).font(theme.font(size: 10.5)).foregroundStyle(theme.textTertiary).lineLimit(1)
                    }
                }
            }
        default:
            Text(String((item.text ?? "").prefix(compact ? 6000 : 60000)))
                .font(theme.font(size: 12.5, design: looksLikeCode ? .monospaced : .default))
                .foregroundStyle(theme.text)
                .textSelection(.enabled)
                .frame(maxWidth: .infinity, alignment: .leading)
        }
    }

    private var looksLikeCode: Bool {
        guard let t = item.text else { return false }
        let markers = ["{", "}", ";", "=>", "func ", "def ", "const ", "</", "SELECT "]
        return markers.filter { t.contains($0) }.count >= 2
    }

    private var metaView: some View {
        VStack(alignment: .leading, spacing: 6) {
            HStack(spacing: 6) {
                SourceAppIcon(bundleID: item.sourceBundleID, size: 14)
                Text(item.sourceAppName ?? "Unknown app").font(theme.font(size: 11.5, weight: .medium)).foregroundStyle(theme.textSecondary)
                Spacer()
                Text(item.copiedAt.formatted(date: .abbreviated, time: .shortened)).font(theme.font(size: 11)).foregroundStyle(theme.textTertiary)
            }
            Text(stats).font(theme.font(size: 11)).foregroundStyle(theme.textTertiary)
            if !item.tags.isEmpty {
                FlowLayout(spacing: 4) { ForEach(item.tags, id: \.self) { TagChip(tag: $0) } }
            }
            if item.isSensitive, let exp = item.expiresAt {
                Label("Sensitive · deletes \(exp.formatted(.relative(presentation: .named)))", systemImage: "eye.slash")
                    .font(theme.font(size: 11)).foregroundStyle(theme.warning)
            }
        }
    }

    private var stats: String {
        switch item.kind {
        case .image:
            let bytes = Int64(item.imageBytes ?? 0).byteString
            return "\(item.imageWidth ?? 0)×\(item.imageHeight ?? 0) px · \(bytes)"
        case .file: return "\(item.fileURLs.count) file(s)"
        default:
            let t = item.text ?? ""
            let words = t.split { $0.isWhitespace || $0.isNewline }.count
            let lines = t.split(separator: "\n", omittingEmptySubsequences: false).count
            return "\(t.count) characters · \(words) words · \(lines) lines · used \(item.useCount)×"
        }
    }
}

struct SnippetPreview: View {
    let snippet: Snippet
    @Environment(\.theme) private var theme

    var body: some View {
        VStack(alignment: .leading, spacing: 10) {
            HStack {
                Text(snippet.displayTitle).font(theme.font(size: 14, weight: .semibold)).foregroundStyle(theme.text)
                Spacer()
                if !snippet.folder.isEmpty { Text(snippet.folder).font(theme.font(size: 11)).foregroundStyle(theme.textTertiary) }
            }
            Text("Type \(AppEnvironment.shared.settings.value.snippetTrigger)\(snippet.keyword)")
                .font(theme.font(size: 11.5, design: .monospaced)).foregroundStyle(theme.accent)
            Divider().overlay(theme.border)
            ScrollView {
                Text(snippet.vaultLink.map { "Linked to \(AppEnvironment.shared.linkDescription($0) ?? "a vault item") — always types its current value." }
                     ?? (snippet.isProtected ? "Protected — unlock the vault to view." : snippet.content))
                    .font(theme.font(size: 12.5)).foregroundStyle(theme.text).textSelection(.enabled)
                    .frame(maxWidth: .infinity, alignment: .leading)
            }
            Spacer(minLength: 0)
            Text("Used \(snippet.useCount)×").font(theme.font(size: 11)).foregroundStyle(theme.textTertiary)
        }
        .padding(14)
    }
}

struct VaultQuickPreview: View {
    let item: VaultItem
    @Environment(\.theme) private var theme

    var body: some View {
        VStack(alignment: .leading, spacing: 12) {
            HStack(spacing: 10) {
                VaultAvatar(item: item, size: 38)
                VStack(alignment: .leading, spacing: 2) {
                    Text(item.title).font(theme.font(size: 15, weight: .semibold)).foregroundStyle(theme.text)
                    Text(item.kind.label).font(theme.font(size: 11)).foregroundStyle(theme.textTertiary)
                }
            }
            switch item.kind {
            case .login:
                field("Username", item.username)
                field("Password", String(repeating: "•", count: min(16, max(8, item.password.count))))
                if item.hasTOTP, let cfg = TOTPConfig.parse(item.totpSecret) { TOTPView(config: cfg) }
                if let u = item.urls.first { field("Website", u) }
            case .card:
                field("Cardholder", item.cardholder)
                field("Number", item.subtitle)
                field("Expires", item.cardExpiry)
            case .note:
                Text("Secure note · press ↩ to copy").font(theme.font(size: 12)).foregroundStyle(theme.textSecondary)
            case .otp:
                field("Account", item.username)
                if let cfg = TOTPConfig.parse(item.totpSecret) { TOTPView(config: cfg) }
                Text("↩ types the code into your app").font(theme.font(size: 11)).foregroundStyle(theme.textTertiary)
            }
            Spacer()
        }
        .padding(16)
    }

    private func field(_ label: String, _ value: String) -> some View {
        VStack(alignment: .leading, spacing: 2) {
            Text(label.uppercased()).font(theme.font(size: 9.5, weight: .bold)).tracking(0.5).foregroundStyle(theme.textTertiary)
            Text(value.isEmpty ? "—" : value).font(theme.font(size: 12.5)).foregroundStyle(theme.text).lineLimit(1)
        }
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
                Text(code.count == 6 ? String(code.prefix(3)) + " " + String(code.suffix(3)) : code)
                    .font(theme.font(size: 20, weight: .semibold, design: .monospaced)).foregroundStyle(theme.text)
                ZStack {
                    Circle().stroke(theme.border, lineWidth: 3)
                    Circle().trim(from: 0, to: CGFloat(remaining) / CGFloat(config.period))
                        .stroke(remaining <= 5 ? theme.danger : theme.accent, style: StrokeStyle(lineWidth: 3, lineCap: .round))
                        .rotationEffect(.degrees(-90))
                    Text("\(remaining)").font(theme.font(size: 9, weight: .bold)).foregroundStyle(theme.textSecondary)
                }
                .frame(width: 22, height: 22)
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
            Image(systemName: "lock.shield.fill").font(theme.font(size: 34)).foregroundStyle(theme.accent)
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
                        .background(RoundedRectangle(cornerRadius: 8).fill(theme.elevated))
                        .overlay(RoundedRectangle(cornerRadius: 8).stroke(theme.border))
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
        let actions = model.actions
        VStack(alignment: .leading, spacing: 0) {
            Text("Actions").font(theme.font(size: 10.5, weight: .bold)).foregroundStyle(theme.textTertiary)
                .padding(.horizontal, 12).padding(.top, 10).padding(.bottom, 4)
            ScrollViewReader { proxy in
                ScrollView {
                    VStack(spacing: 1) {
                        ForEach(Array(actions.enumerated()), id: \.element.id) { idx, a in
                            HStack(spacing: 8) {
                                Image(systemName: a.symbol).frame(width: 16)
                                    .foregroundStyle(a.destructive ? theme.danger : theme.textSecondary)
                                Text(a.title).font(theme.font(size: 12.5))
                                    .foregroundStyle(a.destructive ? theme.danger : theme.text)
                                Spacer()
                                if !a.shortcut.isEmpty { Text(a.shortcut).font(theme.font(size: 11)).foregroundStyle(theme.textTertiary) }
                            }
                            .padding(.horizontal, 10).padding(.vertical, 6)
                            .background(RoundedRectangle(cornerRadius: 6).fill(idx == model.actionSelected ? theme.selection : .clear))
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
        .background(RoundedRectangle(cornerRadius: 12).fill(theme.elevated).shadow(color: .black.opacity(0.3), radius: 16, y: 6))
        .overlay(RoundedRectangle(cornerRadius: 12).stroke(theme.border))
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
                Text(item.title).font(theme.font(size: 12, weight: .medium)).foregroundStyle(theme.textSecondary).lineLimit(1)
                Text(code.count == 6 ? String(code.prefix(3)) + " " + String(code.suffix(3)) : code)
                    .font(theme.font(size: 19, weight: .semibold, design: .monospaced))
                    .foregroundStyle(remaining <= 5 ? theme.danger : theme.text)
                    .contentTransition(.numericText())
            }
            Spacer(minLength: 4)
            ZStack {
                Circle().stroke(theme.border, lineWidth: 2.5)
                Circle().trim(from: 0, to: CGFloat(remaining) / CGFloat(max(period, 1)))
                    .stroke(remaining <= 5 ? theme.danger : theme.accent, style: StrokeStyle(lineWidth: 2.5, lineCap: .round))
                    .rotationEffect(.degrees(-90))
                Text("\(remaining)").font(theme.font(size: 9, weight: .bold)).foregroundStyle(theme.textSecondary)
            }
            .frame(width: 24, height: 24)
            if index < 9 {
                Text("⌘\(index + 1)").font(theme.font(size: 10, weight: .medium)).foregroundStyle(theme.textTertiary)
            }
        }
        .rowChrome(selected: selected)
    }
}
