import SwiftUI
import AppKit

// MARK: - Buttons

struct PrimaryButtonStyle: ButtonStyle {
    @Environment(\.theme) private var theme
    @Environment(\.isEnabled) private var enabled
    var destructive = false

    func makeBody(configuration: Configuration) -> some View {
        let base = destructive ? theme.danger : theme.accent
        configuration.label
            .font(theme.font(size: 12.5, weight: .semibold))
            .foregroundStyle(destructive ? Color.white : theme.accentText)
            .padding(.horizontal, 14).padding(.vertical, 7)
            .background(RoundedRectangle(cornerRadius: theme.buttonRadius, style: .continuous)
                .fill(base.opacity(configuration.isPressed ? 0.8 : 1)))
            .overlay(RoundedRectangle(cornerRadius: theme.buttonRadius, style: .continuous)
                .stroke(theme.id == .riso ? theme.border : .clear, lineWidth: 2))
            .background(theme.shadow == .hard && !configuration.isPressed
                        ? Rectangle().fill(theme.border).offset(x: 3, y: 3) : nil)
            .offset(x: theme.shadow == .hard && configuration.isPressed ? 3 : 0, y: theme.shadow == .hard && configuration.isPressed ? 3 : 0)
            .shadow(color: theme.selectionGlow ? base.opacity(0.45) : .clear, radius: 8)
            .opacity(enabled ? 1 : 0.45)
            .contentShape(Rectangle())
    }
}

struct SecondaryButtonStyle: ButtonStyle {
    @Environment(\.theme) private var theme
    @Environment(\.isEnabled) private var enabled
    @State private var hover = false

    func makeBody(configuration: Configuration) -> some View {
        configuration.label
            .font(theme.font(size: 12.5, weight: .medium))
            .foregroundStyle(theme.text)
            .padding(.horizontal, 12).padding(.vertical, 6)
            .background(RoundedRectangle(cornerRadius: theme.buttonRadius, style: .continuous)
                .fill(configuration.isPressed ? theme.surfaceHover : (hover ? theme.surfaceHover : theme.surface)))
            .overlay(RoundedRectangle(cornerRadius: theme.buttonRadius, style: .continuous).stroke(theme.border, lineWidth: theme.borderWidth))
            .background(theme.shadow == .hard && !configuration.isPressed
                        ? Rectangle().fill(theme.border).offset(x: 3, y: 3) : nil)
            .offset(x: theme.shadow == .hard && configuration.isPressed ? 3 : 0, y: theme.shadow == .hard && configuration.isPressed ? 3 : 0)
            .opacity(enabled ? 1 : 0.45)
            .contentShape(Rectangle())
            .onHover { hover = $0 }
    }
}

struct IconButton: View {
    let symbol: String
    var help: String = ""
    var tint: Color? = nil
    var size: CGFloat = 13
    let action: () -> Void
    @Environment(\.theme) private var theme
    @State private var hover = false

    var body: some View {
        Button(action: action) {
            Image(systemName: symbol)
                .font(theme.font(size: size, weight: .medium))
                .foregroundStyle(tint ?? (hover ? theme.text : theme.textSecondary))
                .frame(width: 28, height: 28)
                .background(RoundedRectangle(cornerRadius: min(theme.buttonRadius, 7)).fill(hover ? theme.surfaceHover : .clear))
                .contentShape(Rectangle())
        }
        .buttonStyle(.plain)
        .help(help)
        .onHover { hover = $0 }
    }
}

struct Pill: View {
    let title: String
    var symbol: String? = nil
    let selected: Bool
    let action: () -> Void
    @Environment(\.theme) private var theme
    @State private var hover = false

    var body: some View {
        Button(action: action) {
            HStack(spacing: 5) {
                if let symbol { Image(systemName: symbol).font(theme.font(size: 10.5, weight: .semibold)) }
                Text(title).font(theme.font(size: 12, weight: selected ? .semibold : .medium))
            }
            .foregroundStyle(selected ? theme.accentText : theme.textSecondary)
            .padding(.horizontal, 10).padding(.vertical, 5)
            .background(RoundedRectangle(cornerRadius: theme.pillRadius, style: .continuous)
                .fill(selected ? theme.accent : (hover ? theme.surfaceHover : theme.surface)))
            .overlay(RoundedRectangle(cornerRadius: theme.pillRadius, style: .continuous)
                .stroke(selected && theme.id != .riso ? Color.clear : theme.border, lineWidth: theme.id == .riso ? 2 : 1))
            .contentShape(Rectangle())
        }
        .buttonStyle(.plain)
        .onHover { hover = $0 }
    }
}

// MARK: - Containers

struct Card<Content: View>: View {
    var padding: CGFloat = 16
    @ViewBuilder let content: Content
    @Environment(\.theme) private var theme

    var body: some View {
        content
            .padding(padding)
            .frame(maxWidth: .infinity, alignment: .leading)
            .themedSurface()
            .padding(.trailing, theme.shadow == .hard ? 4 : 0)
            .padding(.bottom, theme.shadow == .hard ? 4 : 0)
    }
}

struct SettingRow<Trailing: View>: View {
    let title: String
    var subtitle: String? = nil
    @ViewBuilder let trailing: Trailing
    @Environment(\.theme) private var theme

    var body: some View {
        HStack(alignment: .center, spacing: 16) {
            VStack(alignment: .leading, spacing: 2) {
                Text(title).font(theme.font(size: 13, weight: .medium)).foregroundStyle(theme.text)
                if let subtitle {
                    Text(subtitle).font(theme.font(size: 11.5)).foregroundStyle(theme.textSecondary)
                        .fixedSize(horizontal: false, vertical: true)
                }
            }
            Spacer(minLength: 12)
            trailing
        }
        .padding(.vertical, 6)
    }
}

struct SectionTitle: View {
    let title: String
    var symbol: String? = nil
    @Environment(\.theme) private var theme
    var body: some View {
        HStack(spacing: 6) {
            if let symbol, !theme.labelTag { Image(systemName: symbol).foregroundStyle(theme.accent) }
            Text(theme.labelPrefix + title.uppercased())
                .font(theme.id == .folio ? theme.display(11, .semibold) : theme.font(size: 10.5, weight: .bold))
                .tracking(theme.labelTracking)
                .foregroundStyle(theme.labelTag ? theme.text : (theme.labelAccent ? theme.accent : theme.textTertiary))
                .padding(.horizontal, theme.labelTag ? 6 : 0).padding(.vertical, theme.labelTag ? 2 : 0)
                .background(theme.labelTag ? Color(hex: 0xFFE14D) : .clear)
                .overlay(theme.labelTag ? Rectangle().stroke(theme.border, lineWidth: 1.5) : nil)
        }
    }
}

struct EmptyState: View {
    let symbol: String
    let title: String
    var message: String = ""
    @Environment(\.theme) private var theme
    var body: some View {
        VStack(spacing: 10) {
            IconTile(symbol: symbol, size: 52, tint: theme.iconContainer == .none ? theme.textTertiary : nil)
            Text(title).font(theme.font(size: 14, weight: .semibold)).foregroundStyle(theme.text)
            if !message.isEmpty {
                Text(message).font(theme.font(size: 12)).foregroundStyle(theme.textSecondary)
                    .multilineTextAlignment(.center).frame(maxWidth: 280)
            }
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity)
        .padding()
    }
}

struct KeyHint: View {
    let key: String
    let label: String
    @Environment(\.theme) private var theme
    var body: some View {
        HStack(spacing: 4) {
            Text(key).font(theme.font(size: 10.5, weight: .semibold, design: .rounded)).foregroundStyle(theme.textSecondary)
                .padding(.horizontal, 5).padding(.vertical, 1.5)
                .background(RoundedRectangle(cornerRadius: min(theme.buttonRadius, 4)).fill(theme.surface))
                .overlay(RoundedRectangle(cornerRadius: min(theme.buttonRadius, 4)).stroke(theme.border, lineWidth: theme.id == .riso ? 1.5 : 1))
            Text(label).font(theme.font(size: 11)).foregroundStyle(theme.textTertiary)
        }
    }
}

// MARK: - Inputs

struct SearchField: View {
    @Binding var text: String
    var placeholder = "Search"
    var focus: FocusState<Bool>.Binding? = nil
    var large = false
    @Environment(\.theme) private var theme

    var body: some View {
        HStack(spacing: 8) {
            if theme.id == .phosphor {
                Text(">").font(theme.font(size: large ? 16 : 13, weight: .bold, design: .monospaced)).foregroundStyle(theme.accent)
            } else {
                Image(systemName: "magnifyingglass").font(theme.font(size: large ? 15 : 12, weight: .medium))
                    .foregroundStyle(theme.textTertiary)
            }
            field
                .textFieldStyle(.plain)
                .font(theme.font(size: large ? 16 : 13))
                .foregroundStyle(theme.text)
            if !text.isEmpty {
                Button { text = "" } label: {
                    Image(systemName: "xmark.circle.fill").foregroundStyle(theme.textTertiary)
                }.buttonStyle(.plain)
            }
        }
        .overlay(alignment: .trailing) {
            if theme.blinkingCursor && text.isEmpty { BlinkingCursor().padding(.trailing, 10) }
        }
        .padding(.horizontal, 10).padding(.vertical, large ? 9 : 6)
        .background(RoundedRectangle(cornerRadius: theme.buttonRadius + 1, style: .continuous)
            .fill(theme.glass ? AnyShapeStyle(.ultraThinMaterial) : AnyShapeStyle(theme.elevated)))
        .overlay(RoundedRectangle(cornerRadius: theme.buttonRadius + 1, style: .continuous).stroke(theme.border, lineWidth: theme.borderWidth))
    }

    @ViewBuilder private var field: some View {
        if let focus {
            TextField(placeholder, text: $text).focused(focus)
        } else {
            TextField(placeholder, text: $text)
        }
    }
}

struct ThemedField: View {
    let label: String
    @Binding var text: String
    var placeholder = ""
    var monospaced = false
    var secure = false
    @Environment(\.theme) private var theme
    @State private var reveal = false

    var body: some View {
        VStack(alignment: .leading, spacing: 5) {
            Text(label).font(theme.font(size: 11, weight: .semibold)).foregroundStyle(theme.textSecondary)
            HStack(spacing: 6) {
                Group {
                    if secure && !reveal {
                        SecureField(placeholder, text: $text)
                    } else {
                        TextField(placeholder, text: $text)
                    }
                }
                .textFieldStyle(.plain)
                .font(theme.font(size: 13, design: monospaced ? .monospaced : .default))
                .foregroundStyle(theme.text)
                if secure {
                    Button { reveal.toggle() } label: {
                        Image(systemName: reveal ? "eye.slash" : "eye").foregroundStyle(theme.textTertiary)
                    }.buttonStyle(.plain)
                }
            }
            .padding(.horizontal, 10).padding(.vertical, 7)
            .background(RoundedRectangle(cornerRadius: theme.buttonRadius).fill(theme.elevated))
            .overlay(RoundedRectangle(cornerRadius: theme.buttonRadius).stroke(theme.border, lineWidth: theme.borderWidth))
        }
    }
}

struct ThemedTextEditor: View {
    let label: String
    @Binding var text: String
    var minHeight: CGFloat = 120
    var monospaced = false
    @Environment(\.theme) private var theme

    var body: some View {
        VStack(alignment: .leading, spacing: 5) {
            Text(label).font(theme.font(size: 11, weight: .semibold)).foregroundStyle(theme.textSecondary)
            TextEditor(text: $text)
                .font(theme.font(size: 13, design: monospaced ? .monospaced : .default))
                .foregroundStyle(theme.text)
                .scrollContentBackground(.hidden)
                .padding(6)
                .frame(minHeight: minHeight)
                .background(RoundedRectangle(cornerRadius: theme.buttonRadius).fill(theme.elevated))
                .overlay(RoundedRectangle(cornerRadius: theme.buttonRadius).stroke(theme.border, lineWidth: theme.borderWidth))
        }
    }
}

// MARK: - Tags

struct FlowLayout: Layout {
    var spacing: CGFloat = 6

    func sizeThatFits(proposal: ProposedViewSize, subviews: Subviews, cache: inout ()) -> CGSize {
        let width = proposal.width ?? 400
        var x: CGFloat = 0, y: CGFloat = 0, rowH: CGFloat = 0, maxX: CGFloat = 0
        for v in subviews {
            let s = v.sizeThatFits(.unspecified)
            if x + s.width > width, x > 0 { x = 0; y += rowH + spacing; rowH = 0 }
            x += s.width + spacing
            maxX = max(maxX, x)
            rowH = max(rowH, s.height)
        }
        return CGSize(width: min(maxX, width), height: y + rowH)
    }

    func placeSubviews(in bounds: CGRect, proposal: ProposedViewSize, subviews: Subviews, cache: inout ()) {
        var x = bounds.minX, y = bounds.minY, rowH: CGFloat = 0
        for v in subviews {
            let s = v.sizeThatFits(.unspecified)
            if x + s.width > bounds.maxX, x > bounds.minX { x = bounds.minX; y += rowH + spacing; rowH = 0 }
            v.place(at: CGPoint(x: x, y: y), proposal: ProposedViewSize(s))
            x += s.width + spacing
            rowH = max(rowH, s.height)
        }
    }
}

struct TagChip: View {
    let tag: String
    var onRemove: (() -> Void)? = nil
    @Environment(\.theme) private var theme
    var body: some View {
        HStack(spacing: 4) {
            Text("#" + tag).font(theme.font(size: 11, weight: .medium))
            if let onRemove {
                Button(action: onRemove) { Image(systemName: "xmark").font(theme.font(size: 8, weight: .bold)) }
                    .buttonStyle(.plain)
            }
        }
        .foregroundStyle(theme.accent)
        .padding(.horizontal, 8).padding(.vertical, 3)
        .background(RoundedRectangle(cornerRadius: theme.pillRadius).fill(theme.accentSoft))
        .overlay(theme.id == .riso ? RoundedRectangle(cornerRadius: 0).stroke(theme.border, lineWidth: 1.5) : nil)
    }
}

struct TagEditor: View {
    let tags: [String]
    var suggestions: [String] = []
    let onChange: ([String]) -> Void
    @State private var draft = ""
    @Environment(\.theme) private var theme

    var body: some View {
        VStack(alignment: .leading, spacing: 8) {
            FlowLayout(spacing: 6) {
                ForEach(tags, id: \.self) { t in
                    TagChip(tag: t) { onChange(tags.filter { $0 != t }) }
                }
                TextField("Add tag…", text: $draft)
                    .textFieldStyle(.plain)
                    .font(theme.font(size: 11.5))
                    .foregroundStyle(theme.text)
                    .frame(width: 90)
                    .onSubmit(commit)
                    .onChange(of: draft) { _, v in if v.hasSuffix(",") || v.hasSuffix(" ") { commit() } }
            }
            let unused = suggestions.filter { !tags.contains($0) }.prefix(8)
            if !unused.isEmpty {
                HStack(spacing: 6) {
                    ForEach(Array(unused), id: \.self) { s in
                        Button { onChange(tags + [s]) } label: {
                            Text("+ \(s)").font(theme.font(size: 10.5)).foregroundStyle(theme.textSecondary)
                        }.buttonStyle(.plain)
                    }
                }
            }
        }
    }

    private func commit() {
        let t = draft.trimmingCharacters(in: CharacterSet(charactersIn: ", #").union(.whitespaces)).lowercased()
        draft = ""
        guard !t.isEmpty, !tags.contains(t) else { return }
        onChange(tags + [t])
    }
}

// MARK: - Misc

struct StrengthMeter: View {
    let password: String
    @Environment(\.theme) private var theme

    var body: some View {
        let s = PasswordStrength.evaluate(password)
        let colors: [Color] = [theme.danger, theme.danger, theme.warning, theme.success, theme.success]
        let bars = HStack(spacing: 3) {
            ForEach(0..<4, id: \.self) { i in
                Capsule().fill(i < max(1, s.score) && !password.isEmpty ? colors[s.score] : theme.border)
                    .frame(height: 4)
            }
        }
        .frame(width: 120)
        let label = Text(password.isEmpty ? "" : "\(s.label) · \(Int(s.entropyBits)) bits")
            .font(theme.font(size: 11)).foregroundStyle(theme.textSecondary).lineLimit(1).fixedSize()
        // Narrow columns stack the label under the bars instead of wrapping it one letter per line.
        ViewThatFits(in: .horizontal) {
            HStack(spacing: 8) { bars; label }
            VStack(alignment: .leading, spacing: 3) { bars; label }
            bars
        }
    }
}

struct SourceAppIcon: View {
    let bundleID: String?
    var size: CGFloat = 16
    var body: some View {
        if let img = AppIconCache.icon(for: bundleID) {
            Image(nsImage: img).resizable().frame(width: size, height: size)
        }
    }
}

struct ColorSwatch: View {
    let hex: String
    var body: some View {
        RoundedRectangle(cornerRadius: 5).fill(Color(hexString: hex) ?? .gray)
            .overlay(RoundedRectangle(cornerRadius: 5).stroke(Color.primary.opacity(0.15)))
    }
}

extension Color {
    init?(hexString: String) {
        var s = hexString.trimmingCharacters(in: .whitespaces)
        if s.hasPrefix("#") { s.removeFirst() }
        if s.count == 3 { s = s.map { "\($0)\($0)" }.joined() }
        guard s.count == 6 || s.count == 8, let v = UInt64(s, radix: 16) else { return nil }
        if s.count == 8 {
            self.init(.sRGB, red: Double((v >> 24) & 0xff) / 255, green: Double((v >> 16) & 0xff) / 255,
                      blue: Double((v >> 8) & 0xff) / 255, opacity: Double(v & 0xff) / 255)
        } else {
            self.init(hex: UInt32(v))
        }
    }
}

/// Picks .app bundles for ignore lists.
@MainActor
enum AppPicker {
    static func pick() -> [AppRef] {
        let panel = NSOpenPanel()
        panel.title = "Choose apps"
        panel.allowedContentTypes = [.applicationBundle]
        panel.allowsMultipleSelection = true
        panel.directoryURL = URL(fileURLWithPath: "/Applications")
        guard panel.runModal() == .OK else { return [] }
        return panel.urls.compactMap { url in
            guard let id = Bundle(url: url)?.bundleIdentifier else { return nil }
            return AppRef(bundleID: id, name: FileManager.default.displayName(atPath: url.path).replacingOccurrences(of: ".app", with: ""))
        }
    }
}

struct AppListEditor: View {
    let apps: [AppRef]
    let onChange: ([AppRef]) -> Void
    @Environment(\.theme) private var theme

    var body: some View {
        VStack(alignment: .leading, spacing: 6) {
            ForEach(apps) { app in
                HStack(spacing: 8) {
                    SourceAppIcon(bundleID: app.bundleID, size: 18)
                    Text(app.name).font(theme.font(size: 12.5)).foregroundStyle(theme.text)
                    Text(app.bundleID).font(theme.font(size: 10.5)).foregroundStyle(theme.textTertiary)
                    Spacer()
                    IconButton(symbol: "minus.circle", help: "Remove", size: 12) {
                        onChange(apps.filter { $0.bundleID != app.bundleID })
                    }
                }
            }
            Button {
                let picked = AppPicker.pick().filter { p in !apps.contains { $0.bundleID == p.bundleID } }
                if !picked.isEmpty { onChange(apps + picked) }
            } label: { Label("Add app…", systemImage: "plus") }
                .buttonStyle(SecondaryButtonStyle())
        }
    }
}

/// Pops a native menu under the mouse. Used instead of SwiftUI `Menu` where a filled,
/// themed button is needed (macOS draws Menu labels in the accent colour, which vanishes on accent fills).
@MainActor
enum NativeMenu {
    struct Item {
        let title: String
        var symbol: String? = nil
        let action: () -> Void
    }

    static func show(_ items: [Item]) {
        let menu = NSMenu()
        for i in items {
            let mi = ClosureMenuItem(title: i.title, keyEquivalent: "", handler: i.action)
            if let s = i.symbol { mi.image = NSImage(systemSymbolName: s, accessibilityDescription: nil) }
            menu.addItem(mi)
        }
        menu.popUp(positioning: nil, at: NSEvent.mouseLocation, in: nil)
    }
}
