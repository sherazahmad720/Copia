import SwiftUI
import AppKit

// MARK: - Root

extension View {
    /// Applies a theme to a whole window: environment, default font, tint, colour scheme.
    func themed(_ theme: Theme) -> some View {
        self
            .environment(\.theme, theme)
            .font(theme.font(size: 13))
            .tint(theme.accent)
            .preferredColorScheme(theme.colorScheme)
    }
}

// MARK: - Surfaces

struct ThemedSurface: ViewModifier {
    @Environment(\.theme) private var theme
    var elevated = false

    func body(content: Content) -> some View {
        let shape = RoundedRectangle(cornerRadius: theme.cardRadius, style: .continuous)
        content
            .background(shape.fill(elevated ? theme.elevated : theme.surface).modifier(SoftShadow(on: elevated)))
            .overlay(shape.stroke(theme.border, lineWidth: 1))
            .clipShape(shape)
    }
}

/// Only things that float (menus, toasts) cast a shadow.
struct SoftShadow: ViewModifier {
    var on = true
    @Environment(\.theme) private var theme
    func body(content: Content) -> some View {
        content.shadow(color: .black.opacity(on ? (theme.isDark ? 0.4 : 0.14) : 0), radius: 14, y: 5)
    }
}

extension View {
    func themedSurface(elevated: Bool = false) -> some View { modifier(ThemedSurface(elevated: elevated)) }
}

// MARK: - Rows

struct RowChrome: ViewModifier {
    @Environment(\.theme) private var theme
    let selected: Bool
    @State private var hover = false

    func body(content: Content) -> some View {
        content
            .padding(.leading, 10).padding(.trailing, 8)
            .padding(.vertical, theme.rowPadding)
            .background(RoundedRectangle(cornerRadius: theme.rowRadius, style: .continuous)
                .fill(selected ? theme.selection : (hover ? theme.surfaceHover.opacity(0.7) : .clear)))
            .overlay(alignment: .leading) {
                // A single feather marks where you are.
                if selected { Capsule().fill(theme.sheen).frame(width: 3).padding(.vertical, 9).padding(.leading, 2) }
            }
            .contentShape(Rectangle())
            .onHover { hover = $0 }
    }
}

extension View {
    func rowChrome(selected: Bool) -> some View { modifier(RowChrome(selected: selected)) }
}

// MARK: - Icons

/// An SF Symbol on a soft tile of its own colour.
struct IconTile: View {
    let symbol: String
    var size: CGFloat = 28
    var tint: Color? = nil
    @Environment(\.theme) private var theme

    var body: some View {
        let color = tint ?? theme.accent
        Image(systemName: symbol).font(.system(size: size * 0.44, weight: .semibold))
            .foregroundStyle(color).frame(width: size, height: size)
            .background(RoundedRectangle(cornerRadius: size * 0.28, style: .continuous).fill(color.opacity(theme.isDark ? 0.18 : 0.12)))
    }
}

extension Theme {
    func tint(_ kind: ClipKind) -> Color {
        switch kind {
        case .text, .color: return kinds[0]
        case .link: return kinds[1]
        case .image: return kinds[2]
        case .file: return kinds[3]
        }
    }
}
