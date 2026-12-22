import SwiftUI
import AppKit

// MARK: - Buttons

struct PrimaryButtonStyle: ButtonStyle {
    @Environment(\.theme) private var theme
    @Environment(\.isEnabled) private var enabled
    var destructive = false

    func makeBody(configuration: Configuration) -> some View {
        let shape = RoundedRectangle(cornerRadius: theme.buttonRadius, style: .continuous)
        configuration.label
            .font(theme.font(size: 12.5, weight: .semibold))
            .foregroundStyle(destructive ? (theme.isDark ? Color(hex: 0x2A0808) : .white) : theme.accentText)
            .padding(.horizontal, 14).padding(.vertical, 7)
            .background(shape.fill(destructive ? AnyShapeStyle(theme.danger) : AnyShapeStyle(theme.sheen)))
            .brightness(configuration.isPressed ? -0.07 : 0)
            .opacity(enabled ? 1 : 0.45)
            .contentShape(Rectangle())
    }
}

struct SecondaryButtonStyle: ButtonStyle {
    @Environment(\.theme) private var theme
    @Environment(\.isEnabled) private var enabled
    @State private var hover = false

    func makeBody(configuration: Configuration) -> some View {
        let shape = RoundedRectangle(cornerRadius: theme.buttonRadius, style: .continuous)
        configuration.label
            .font(theme.font(size: 12.5, weight: .medium))
            .foregroundStyle(theme.text)
            .padding(.horizontal, 12).padding(.vertical, 6)
            .background(shape.fill(configuration.isPressed || hover ? theme.surfaceHover : theme.surface))
            .overlay(shape.stroke(theme.border, lineWidth: 1))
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
        .accessibilityLabel(help)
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
            .background(Capsule().fill(selected ? theme.accent : (hover ? theme.surfaceHover : theme.surface)))
            .overlay(Capsule().stroke(selected ? .clear : theme.border, lineWidth: 1))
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

    var body: some View {
        content
            .padding(padding)
            .frame(maxWidth: .infinity, alignment: .leading)
            .themedSurface()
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
            if let symbol { Image(systemName: symbol).font(theme.font(size: 12, weight: .semibold)).foregroundStyle(theme.accent) }
            Text(title).font(theme.display(symbol == nil ? 12 : 14, .semibold))
                .foregroundStyle(symbol == nil ? theme.textSecondary : theme.text)
        }
        .padding(.top, symbol == nil ? 0 : 10)
        .accessibilityAddTraits(.isHeader)
    }
}

/// Nothing to show, so the magpie shows up instead.
struct EmptyState: View {
    var pose: Magpie.Pose = .alert
    let title: String
    var message: String = ""
    @Environment(\.theme) private var theme
    var body: some View {
        VStack(spacing: 8) {
            Magpie(pose: pose, height: 92).padding(.bottom, 6)
            Text(title).font(theme.display(15, .semibold)).foregroundStyle(theme.text)
            if !message.isEmpty {
                Text(message).font(theme.font(size: 12)).foregroundStyle(theme.textSecondary)
                    .multilineTextAlignment(.center).fixedSize(horizontal: false, vertical: true).frame(maxWidth: 280)
            }
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity)
        .padding()
    }
}

/// A keyboard key, drawn the same way everywhere.
struct KeyCap: View {
    let key: String
    @Environment(\.theme) private var theme
    init(_ key: String) { self.key = key }
    var body: some View {
        Text(key).font(theme.keyFont(10.5)).foregroundStyle(theme.textSecondary)
            .padding(.horizontal, 5).padding(.vertical, 1.5)
            .background(RoundedRectangle(cornerRadius: min(theme.chipRadius, 4)).fill(theme.surface))
            .overlay(RoundedRectangle(cornerRadius: min(theme.chipRadius, 4)).stroke(theme.border, lineWidth: 1))
            .fixedSize()
    }
}

struct KeyHint: View {
    let key: String
    let label: String
    @Environment(\.theme) private var theme
    var body: some View {
        HStack(spacing: 4) {
            KeyCap(key)
            Text(label).font(theme.font(size: 11)).foregroundStyle(theme.textTertiary)
        }
    }
}

// MARK: - Keyboard lists

enum KeyboardStep {
    /// The id `delta` rows away from the current one, or the first row when nothing visible is selected.
    static func next<ID: Equatable>(from current: ID?, by delta: Int, in ids: [ID]) -> ID? {
        guard !ids.isEmpty else { return nil }
        guard let current, let i = ids.firstIndex(of: current) else { return ids.first }
        return ids[min(max(0, i + delta), ids.count - 1)]
    }
}

/// A scrolling list you can walk with ↑ ↓ (and Page Up/Down). Keeps the selected row in view.
struct KeyboardList<ID: Hashable, Content: View>: View {
    let selection: ID?
    let focus: FocusState<Bool>.Binding
    let move: (Int) -> Void
    @ViewBuilder let content: Content

    var body: some View {
        ScrollViewReader { proxy in
            ScrollView { content }
                .focusable()
                .focusEffectDisabled()
                .focused(focus)
                .onKeyPress(.upArrow) { move(-1); return .handled }
                .onKeyPress(.downArrow) { move(1); return .handled }
                .onKeyPress(.pageUp) { move(-8); return .handled }
                .onKeyPress(.pageDown) { move(8); return .handled }
                .onChange(of: selection) { _, id in
                    if focus.wrappedValue, let id { proxy.scrollTo(id) }
                }
        }
    }
}

// MARK: - Inputs

struct SearchField: View {
    @Binding var text: String
    var placeholder = "Search"
    var focus: FocusState<Bool>.Binding? = nil
    var large = false
    /// ↓ pressed while typing: move on to the results.
    var onDown: (() -> Void)? = nil
    @Environment(\.theme) private var theme
    @FocusState private var ownFocus: Bool

    private var focused: Bool { focus?.wrappedValue ?? ownFocus }

    var body: some View {
        HStack(spacing: 8) {
            Image(systemName: "magnifyingglass").font(theme.font(size: large ? 15 : 12, weight: .medium))
                .foregroundStyle(theme.textTertiary)
            field
                .textFieldStyle(.plain)
                .font(theme.font(size: large ? 16 : 13))
                .foregroundStyle(theme.text)
            if !text.isEmpty {
                Button { text = "" } label: {
                    Image(systemName: "xmark.circle.fill").foregroundStyle(theme.textTertiary)
                }.buttonStyle(.plain).help("Clear search").accessibilityLabel("Clear search")
            }
        }
        .padding(.horizontal, 10).padding(.vertical, large ? 9 : 6)
        .background(RoundedRectangle(cornerRadius: theme.buttonRadius + 1, style: .continuous)
            .fill(theme.elevated))
        .overlay(RoundedRectangle(cornerRadius: theme.buttonRadius + 1, style: .continuous).stroke(theme.border, lineWidth: 1))
        // The panel's search field always has focus, so a ring there would only be noise.
        .focusRing(focused && !large, radius: theme.buttonRadius + 1)
    }

    @ViewBuilder private var field: some View {
        // The placeholder is drawn here because the system's own grey is too faint on some themes.
        let prompt = Text(placeholder).foregroundStyle(theme.textTertiary)
        if let focus {
            TextField("", text: $text, prompt: prompt).focused(focus).onKeyPress(.downArrow) { down() }
        } else {
            TextField("", text: $text, prompt: prompt).focused($ownFocus).onKeyPress(.downArrow) { down() }
        }
    }

    private func down() -> KeyPress.Result {
        guard let onDown else { return .ignored }
        onDown()
        return .handled
    }
}

extension View {
    /// The theme's keyboard-focus outline.
    func focusRing(_ on: Bool, radius: CGFloat) -> some View { modifier(FocusRing(on: on, radius: radius)) }
}

private struct FocusRing: ViewModifier {
    let on: Bool
    let radius: CGFloat
    @Environment(\.theme) private var theme
    func body(content: Content) -> some View {
        content.overlay {
            RoundedRectangle(cornerRadius: radius, style: .continuous)
                .strokeBorder(theme.accent, lineWidth: 2).opacity(on ? 1 : 0)
                .allowsHitTesting(false)
        }
        .animation(.easeOut(duration: 0.12), value: on)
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
    @FocusState private var focused: Bool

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
                .focused($focused)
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
            .overlay(RoundedRectangle(cornerRadius: theme.buttonRadius).stroke(theme.border, lineWidth: 1))
            .focusRing(focused, radius: theme.buttonRadius)
        }
    }
}

struct ThemedTextEditor: View {
    let label: String
    @Binding var text: String
    var minHeight: CGFloat = 120
    var monospaced = false
    @Environment(\.theme) private var theme
    @FocusState private var focused: Bool

    var body: some View {
        VStack(alignment: .leading, spacing: 5) {
            Text(label).font(theme.font(size: 11, weight: .semibold)).foregroundStyle(theme.textSecondary)
            TextEditor(text: $text)
                .focused($focused)
                .font(theme.font(size: 13, design: monospaced ? .monospaced : .default))
                .foregroundStyle(theme.text)
                .scrollContentBackground(.hidden)
                .padding(6)
                .frame(minHeight: minHeight)
                .background(RoundedRectangle(cornerRadius: theme.buttonRadius).fill(theme.elevated))
                .overlay(RoundedRectangle(cornerRadius: theme.buttonRadius).stroke(theme.border, lineWidth: 1))
                .focusRing(focused, radius: theme.buttonRadius)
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
        .background(Capsule().fill(theme.accentSoft))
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

/// A snippet's keyword.
struct KeywordChip: View {
    let keyword: String
    var strong = false
    @Environment(\.theme) private var theme
    var body: some View {
        MatchText(keyword)
            .font(theme.font(size: 11, weight: .semibold, design: .monospaced))
            .foregroundStyle(strong ? theme.accentText : theme.accent)
            .lineLimit(1)
            .padding(.horizontal, 6).padding(.vertical, 3)
            .background(RoundedRectangle(cornerRadius: theme.chipRadius).fill(strong ? theme.accent : theme.accentSoft))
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
        .frame(minWidth: 48, idealWidth: 120, maxWidth: 120)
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
