import SwiftUI
import AppKit

// MARK: - Root

extension View {
    /// Applies a theme to a whole window: environment, default font, icon style, tint, colour scheme.
    func themed(_ theme: Theme) -> some View {
        self
            .environment(\.theme, theme)
            .font(theme.font(size: 13))
            .symbolVariant(theme.iconFilled ? .fill : .none)
            .symbolRenderingMode(theme.iconRendering)
            .tint(theme.accent)
            .preferredColorScheme(theme.colorScheme)
    }
}

// MARK: - Backdrop

/// Window background: colour + Gemini art / texture / terminal effects + grain.
struct ThemedBackdrop: View {
    @Environment(\.theme) private var theme

    var body: some View {
        ZStack {
            theme.background
            switch theme.backdrop {
            case .none:
                EmptyView()
            case .image(let name, let opacity, let tiled):
                if let img = ThemeArt.image(name) {
                    if tiled {
                        Image(nsImage: img).resizable(resizingMode: .tile).opacity(opacity)
                    } else {
                        Image(nsImage: img).resizable().aspectRatio(contentMode: .fill).opacity(opacity)
                    }
                }
            case .terminal:
                ScanlineView()
                RadialGradient(colors: [.clear, .black.opacity(0.45)], center: .center, startRadius: 200, endRadius: 900)
            }
            if theme.grain > 0, let noise = ThemeArt.noise {
                Image(nsImage: noise).resizable(resizingMode: .tile).opacity(theme.grain).blendMode(.overlay)
            }
        }
        .clipped()
        .allowsHitTesting(false)
    }
}

private struct ScanlineView: View {
    @Environment(\.theme) private var theme
    var body: some View {
        Canvas { ctx, size in
            var y: CGFloat = 0
            while y < size.height {
                ctx.fill(Path(CGRect(x: 0, y: y, width: size.width, height: 1)), with: .color(theme.accent.opacity(0.035)))
                y += 3
            }
        }
    }
}

@MainActor
enum ThemeArt {
    private static var cache: [String: NSImage] = [:]

    static func image(_ name: String) -> NSImage? {
        if let hit = cache[name] { return hit }
        guard let url = Bundle.main.url(forResource: name, withExtension: "jpg"), let img = NSImage(contentsOf: url) else { return nil }
        cache[name] = img
        return img
    }

    /// 128×128 monochrome noise tile for film grain.
    static let noise: NSImage? = {
        let size = 128
        guard let rep = NSBitmapImageRep(bitmapDataPlanes: nil, pixelsWide: size, pixelsHigh: size, bitsPerSample: 8,
                                         samplesPerPixel: 1, hasAlpha: false, isPlanar: false, colorSpaceName: .deviceWhite,
                                         bytesPerRow: size, bitsPerPixel: 8), let data = rep.bitmapData else { return nil }
        var seed: UInt32 = 0x9E3779B9
        for i in 0..<(size * size) {
            seed ^= seed << 13; seed ^= seed >> 17; seed ^= seed << 5
            data[i] = UInt8(truncatingIfNeeded: seed)
        }
        let img = NSImage(size: NSSize(width: size, height: size))
        img.addRepresentation(rep)
        return img
    }()
}

// MARK: - Surfaces

struct ThemedSurface: ViewModifier {
    @Environment(\.theme) private var theme
    var radius: CGFloat?
    var fill: Color?
    var elevated = false

    func body(content: Content) -> some View {
        let r = radius ?? theme.cardRadius
        let shape = RoundedRectangle(cornerRadius: r, style: .continuous)
        content
            .background {
                ZStack {
                    if theme.glass {
                        shape.fill(.ultraThinMaterial)
                        shape.fill((fill ?? (elevated ? theme.elevated : theme.surface)).opacity(0.75))
                        // 1px inner highlight on the top edge
                        shape.stroke(LinearGradient(colors: [.white.opacity(0.10), .clear], startPoint: .top, endPoint: .center), lineWidth: 1)
                    } else {
                        shape.fill(fill ?? (elevated ? theme.elevated : theme.surface))
                    }
                }
                .modifier(ThemedShadow())
            }
            .overlay(shape.stroke(theme.border, lineWidth: theme.borderWidth))
            .clipShape(shape)
            .padding(.trailing, theme.shadow == .hard ? 0 : 0)
    }
}

struct ThemedShadow: ViewModifier {
    @Environment(\.theme) private var theme
    func body(content: Content) -> some View {
        switch theme.shadow {
        case .none: content
        case .soft: content.shadow(color: .black.opacity(theme.isDark ? 0.35 : 0.10), radius: 16, y: 6)
        case .hard: content.background(Rectangle().fill(theme.border).offset(x: 4, y: 4))
        }
    }
}

extension View {
    func themedSurface(radius: CGFloat? = nil, fill: Color? = nil, elevated: Bool = false) -> some View {
        modifier(ThemedSurface(radius: radius, fill: fill, elevated: elevated))
    }
}

// MARK: - Rows

struct RowChrome: ViewModifier {
    @Environment(\.theme) private var theme
    let selected: Bool
    @State private var hover = false

    func body(content: Content) -> some View {
        let shape = RoundedRectangle(cornerRadius: theme.rowRadius, style: .continuous)
        content
            .padding(.horizontal, theme.rowBordered ? 10 : 8)
            .padding(.vertical, theme.rowPadding)
            .background {
                if theme.rowBordered {
                    // Opaque surface under the translucent selection, so the hard shadow doesn't show through the row.
                    shape.fill(selected ? theme.selection : (hover ? theme.surfaceHover : theme.surface))
                        .background(shape.fill(theme.surface))
                        .background(selected ? Rectangle().fill(theme.border).offset(x: 3, y: 3) : nil)
                } else {
                    shape.fill(selected ? theme.selection : (hover ? theme.surfaceHover.opacity(0.6) : .clear))
                        .shadow(color: selected && theme.selectionGlow ? theme.accent.opacity(0.45) : .clear, radius: 10)
                }
            }
            .overlay {
                if theme.rowBordered { shape.stroke(theme.border, lineWidth: theme.borderWidth) }
            }
            .overlay(alignment: .leading) {
                if theme.id == .phosphor && selected { Rectangle().fill(theme.accent).frame(width: 2) }
            }
            .overlay(alignment: .bottom) {
                if theme.rowDividers && !selected {
                    Rectangle().fill(theme.border.opacity(theme.isDark ? 1 : 0.8)).frame(height: 0.5).padding(.leading, 12)
                }
            }
            .overlay(alignment: .trailing) {
                if theme.blinkingCursor && selected { BlinkingCursor().padding(.trailing, 6) }
            }
            .contentShape(Rectangle())
            .onHover { hover = $0 }
    }
}

extension View {
    func rowChrome(selected: Bool) -> some View { modifier(RowChrome(selected: selected)) }
}

struct BlinkingCursor: View {
    @Environment(\.theme) private var theme
    @State private var on = true
    var body: some View {
        Text("▍").font(.system(size: 13, design: .monospaced)).foregroundStyle(theme.accent)
            .opacity(on ? 1 : 0)
            .onAppear { withAnimation(.easeInOut(duration: 0.55).repeatForever()) { on = false } }
    }
}

// MARK: - Icons

/// An SF Symbol drawn in the theme's container style (circle / square tile / squircle / bare).
struct IconTile: View {
    let symbol: String
    var size: CGFloat = 28
    var tint: Color? = nil
    var fillOverride: Color? = nil
    @Environment(\.theme) private var theme

    var body: some View {
        let color = tint ?? theme.accent
        let glyph = Image(systemName: symbol).font(.system(size: size * 0.44, weight: theme.id == .riso ? .heavy : .medium))
        switch theme.iconContainer {
        case .none:
            glyph.foregroundStyle(tint ?? theme.textSecondary).frame(width: size, height: size)
        case .circle:
            glyph.foregroundStyle(color).frame(width: size, height: size)
                .background(Circle().fill(fillOverride ?? color.opacity(0.18)))
        case .squircle:
            glyph.foregroundStyle(color).frame(width: size, height: size)
                .background(RoundedRectangle(cornerRadius: size * 0.26, style: .continuous).fill(fillOverride ?? color.opacity(0.16)))
        case .square:
            glyph.foregroundStyle(fillOverride == nil ? theme.text : Self.ink(on: fillOverride!))
                .frame(width: size, height: size)
                .background(Rectangle().fill(fillOverride ?? theme.surface))
                .overlay(Rectangle().stroke(theme.border, lineWidth: 2))
        }
    }

    static func ink(on c: Color) -> Color {
        let ns = NSColor(c).usingColorSpace(.sRGB) ?? .white
        let l = 0.2126 * ns.redComponent + 0.7152 * ns.greenComponent + 0.0722 * ns.blueComponent
        return l > 0.6 ? Color(hex: 0x111111) : .white
    }
}

extension ClipKind {
    /// Riso Pop flat colour tags.
    var risoColor: Color {
        switch self {
        case .text: return Color(hex: 0x2B45FF)
        case .link: return Color(hex: 0xFF5CA8)
        case .image: return Color(hex: 0xFFE14D)
        case .file: return Color(hex: 0x00C27A)
        case .color: return Color(hex: 0xFF8A00)
        }
    }
}
