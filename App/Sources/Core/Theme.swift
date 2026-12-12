import SwiftUI
import AppKit
import Observation

/// Four complete visual directions (not just palettes). Research summary:
///  • Aurora Glass — Apple "Liquid Glass" era: translucent layers over a luminous backdrop, rounded type.
///  • Folio        — editorial / serif revival (Things 3 restraint, "modern retro serif"): paper, ink, rules.
///  • Phosphor     — dense, keyboard-first utility (Raycast/Linear lineage) with terminal character.
///  • Riso Pop     — Swiss grid + neubrutalism: hard borders, offset shadows, flat poster colour.
enum ThemeID: String, Codable, CaseIterable, Identifiable {
    case system, aurora, folio, phosphor, riso
    var id: String { rawValue }

    init(from decoder: Decoder) throws {
        let raw = try decoder.singleValueContainer().decode(String.self)
        switch raw {
        case "graphite": self = .phosphor          // migrate older theme names
        case "daylight", "sand": self = .folio
        default: self = ThemeID(rawValue: raw) ?? .system
        }
    }

    var label: String {
        switch self {
        case .system: return "Automatic"
        case .aurora: return "Aurora Glass"
        case .folio: return "Folio"
        case .phosphor: return "Phosphor"
        case .riso: return "Riso Pop"
        }
    }
    var blurb: String {
        switch self {
        case .system: return "Aurora at night, Folio by day"
        case .aurora: return "Frosted glass over a soft aurora"
        case .folio: return "Warm paper, serif ink, ruled lines"
        case .phosphor: return "Dense terminal green, keyboard-first"
        case .riso: return "Bold poster blocks, hard shadows"
        }
    }
}

enum FontSpec {
    case system(Font.Design)
    case custom(regular: String, medium: String, semibold: String, bold: String)

    func font(_ size: CGFloat, _ weight: Font.Weight) -> Font {
        switch self {
        case .system(let design):
            return .system(size: size, weight: weight, design: design)
        case .custom(let r, let m, let s, let b):
            let name: String
            switch weight {
            case .ultraLight, .thin, .light, .regular: name = r
            case .medium: name = m
            case .semibold: name = s
            default: name = b
            }
            return .custom(name, size: size)
        }
    }
}

enum ShadowKind { case none, soft, hard }
enum IconContainer { case none, circle, square, squircle }

enum Backdrop {
    case none
    case image(String, opacity: Double, tiled: Bool)
    case terminal          // scanlines + vignette drawn in code
}

struct Theme: Equatable {
    let id: ThemeID
    let isDark: Bool

    // Colour
    let background: Color
    let sidebar: Color
    let surface: Color
    let surfaceHover: Color
    let elevated: Color
    let border: Color
    let text: Color
    let textSecondary: Color
    let textTertiary: Color
    let accent: Color
    let accentText: Color
    let selection: Color
    let success: Color
    let warning: Color
    let danger: Color

    // Typography
    var displayFont: FontSpec = .system(.rounded)
    var bodyFont: FontSpec = .system(.default)
    var monoFont: FontSpec = .system(.monospaced)
    var textScale: CGFloat = 1
    var displayUppercase = false
    var labelTracking: CGFloat = 0.6
    var labelPrefix = ""
    var labelAccent = false
    var labelTag = false

    // Shape & density
    var cardRadius: CGFloat = 12
    var rowRadius: CGFloat = 8
    var buttonRadius: CGFloat = 8
    var pillRadius: CGFloat = 999
    var borderWidth: CGFloat = 1
    var shadow: ShadowKind = .soft
    var rowPadding: CGFloat = 6
    var rowSpacing: CGFloat = 2
    var rowDividers = false
    var rowBordered = false

    // Icons
    var iconFilled = false
    var iconRendering: SymbolRenderingMode = .monochrome
    var iconContainer: IconContainer = .squircle

    // Materials & signature details
    var backdrop: Backdrop = .none
    var glass = false
    var grain: Double = 0
    var selectionGlow = false
    var blinkingCursor = false
    var dropCapPinned = false
    var kindTags = false

    static func == (a: Theme, b: Theme) -> Bool { a.id == b.id && a.isDark == b.isDark }

    var accentSoft: Color { accent.opacity(isDark ? 0.2 : 0.13) }
    var colorScheme: ColorScheme { isDark ? .dark : .light }
    var nsAppearance: NSAppearance? { NSAppearance(named: isDark ? .darkAqua : .aqua) }
    var panelRadius: CGFloat { max(cardRadius, 0) }

    // MARK: Fonts — mirrors Font.system(size:weight:design:) so call sites read naturally

    func font(size: CGFloat, weight: Font.Weight = .regular, design: Font.Design = .default) -> Font {
        let s = size * textScale
        switch design {
        case .rounded: return displayFont.font(s * (id == .riso ? 1.06 : 1), weight)
        case .monospaced: return monoFont.font(s * (id == .phosphor ? 1 : 0.95), weight)
        default: return bodyFont.font(s, weight)
        }
    }

    func display(_ size: CGFloat, _ weight: Font.Weight = .bold) -> Font { font(size: size, weight: weight, design: .rounded) }

    static func resolve(_ id: ThemeID, systemDark: Bool) -> Theme {
        switch id {
        case .system: return systemDark ? .aurora : .folio
        case .aurora: return .aurora
        case .folio: return .folio
        case .phosphor: return .phosphor
        case .riso: return .riso
        }
    }

    // MARK: - The four themes

    static let aurora: Theme = {
        var t = Theme(
            id: .aurora, isDark: true,
            background: Color(hex: 0x0B0E1A), sidebar: Color(hex: 0x11152A, alpha: 0.7), surface: Color(hex: 0x161B30, alpha: 0.72),
            surfaceHover: Color(hex: 0x1E2440, alpha: 0.85), elevated: Color(hex: 0x232A4A), border: Color.white.opacity(0.12),
            text: Color(hex: 0xF2F4FF), textSecondary: Color(hex: 0xA9B0D0), textTertiary: Color(hex: 0x7A82A6),
            accent: Color(hex: 0x9D8CFF), accentText: Color(hex: 0x0B0E1A), selection: Color(hex: 0x9D8CFF, alpha: 0.22),
            success: Color(hex: 0x4ADE9B), warning: Color(hex: 0xFFC857), danger: Color(hex: 0xFF6B81))
        t.displayFont = .system(.rounded)
        t.cardRadius = 16; t.rowRadius = 10; t.buttonRadius = 10; t.pillRadius = 999
        t.borderWidth = 0.5; t.shadow = .soft
        t.rowPadding = 9; t.rowSpacing = 4
        t.iconFilled = true; t.iconRendering = .hierarchical; t.iconContainer = .circle
        t.backdrop = .image("aurora", opacity: 0.95, tiled: false)
        t.glass = true; t.grain = 0.03; t.selectionGlow = true
        return t
    }()

    static let folio: Theme = {
        var t = Theme(
            id: .folio, isDark: false,
            background: Color(hex: 0xF6F1E7), sidebar: Color(hex: 0xEDE4D3), surface: Color(hex: 0xFBF8F1),
            surfaceHover: Color(hex: 0xF1EADC), elevated: Color(hex: 0xFFFDF8), border: Color(hex: 0xDDD2BE),
            text: Color(hex: 0x2A231C), textSecondary: Color(hex: 0x65584A), textTertiary: Color(hex: 0x8C7E6D),
            accent: Color(hex: 0xB23E1C), accentText: .white, selection: Color(hex: 0xB23E1C, alpha: 0.12),
            success: Color(hex: 0x3F6B2E), warning: Color(hex: 0x8F5A0B), danger: Color(hex: 0xA42C27))
        t.displayFont = .system(.serif)
        t.bodyFont = .custom(regular: "Charter-Roman", medium: "Charter-Roman", semibold: "Charter-Bold", bold: "Charter-Bold")
        t.monoFont = .custom(regular: "Menlo-Regular", medium: "Menlo-Regular", semibold: "Menlo-Bold", bold: "Menlo-Bold")
        t.textScale = 1.06
        t.labelTracking = 1.2; t.labelAccent = true
        t.cardRadius = 6; t.rowRadius = 4; t.buttonRadius = 6; t.pillRadius = 4
        t.borderWidth = 1; t.shadow = .none
        t.rowPadding = 11; t.rowSpacing = 0; t.rowDividers = true
        t.iconFilled = false; t.iconRendering = .monochrome; t.iconContainer = .none
        t.backdrop = .image("paper", opacity: 0.85, tiled: true)
        t.dropCapPinned = true
        return t
    }()

    static let phosphor: Theme = {
        var t = Theme(
            id: .phosphor, isDark: true,
            background: Color(hex: 0x0A0C0A), sidebar: Color(hex: 0x0E120E), surface: Color(hex: 0x121712),
            surfaceHover: Color(hex: 0x172017), elevated: Color(hex: 0x1A1F1A), border: Color(hex: 0x243024),
            text: Color(hex: 0xC8F7C5), textSecondary: Color(hex: 0x86B583), textTertiary: Color(hex: 0x668F63),
            accent: Color(hex: 0x3DFF8A), accentText: Color(hex: 0x03140A), selection: Color(hex: 0x3DFF8A, alpha: 0.16),
            success: Color(hex: 0x7CFFB2), warning: Color(hex: 0xFFB000), danger: Color(hex: 0xFF5F56))
        t.displayFont = .system(.monospaced)
        t.bodyFont = .system(.monospaced)
        t.monoFont = .system(.monospaced)
        t.textScale = 0.94
        t.labelTracking = 1.0; t.labelPrefix = "// "
        t.cardRadius = 4; t.rowRadius = 2; t.buttonRadius = 3; t.pillRadius = 3
        t.borderWidth = 1; t.shadow = .none
        t.rowPadding = 4; t.rowSpacing = 0; t.rowDividers = true
        t.iconFilled = false; t.iconRendering = .monochrome; t.iconContainer = .none
        t.backdrop = .terminal
        t.blinkingCursor = true
        return t
    }()

    static let riso: Theme = {
        var t = Theme(
            id: .riso, isDark: false,
            background: Color(hex: 0xFAFAF5), sidebar: Color(hex: 0xFFE14D), surface: Color(hex: 0xFFFFFF),
            surfaceHover: Color(hex: 0xF0F0EA), elevated: Color(hex: 0xFFFFFF), border: Color(hex: 0x111111),
            text: Color(hex: 0x111111), textSecondary: Color(hex: 0x3A3A3A), textTertiary: Color(hex: 0x666666),
            accent: Color(hex: 0x2B45FF), accentText: .white, selection: Color(hex: 0xFF5CA8, alpha: 0.28),
            success: Color(hex: 0x00804F), warning: Color(hex: 0xB35C00), danger: Color(hex: 0xD91F26))
        t.displayFont = .custom(regular: "HelveticaNeue-CondensedBlack", medium: "HelveticaNeue-CondensedBlack",
                                semibold: "HelveticaNeue-CondensedBlack", bold: "HelveticaNeue-CondensedBlack")
        t.bodyFont = .custom(regular: "HelveticaNeue", medium: "HelveticaNeue-Medium", semibold: "HelveticaNeue-Bold", bold: "HelveticaNeue-Bold")
        t.monoFont = .custom(regular: "Menlo-Bold", medium: "Menlo-Bold", semibold: "Menlo-Bold", bold: "Menlo-Bold")
        t.displayUppercase = true
        t.labelTracking = 0.4; t.labelTag = true
        t.cardRadius = 0; t.rowRadius = 0; t.buttonRadius = 0; t.pillRadius = 0
        t.borderWidth = 2; t.shadow = .hard
        t.rowPadding = 9; t.rowSpacing = 8; t.rowBordered = true
        t.iconFilled = true; t.iconRendering = .monochrome; t.iconContainer = .square
        t.backdrop = .image("halftone", opacity: 0.09, tiled: true)
        t.kindTags = true
        return t
    }()
}

extension Color {
    init(hex: UInt32, alpha: Double = 1) {
        self.init(.sRGB,
                  red: Double((hex >> 16) & 0xFF) / 255,
                  green: Double((hex >> 8) & 0xFF) / 255,
                  blue: Double(hex & 0xFF) / 255,
                  opacity: alpha)
    }
}

/// Publishes the effective theme and keeps every window's appearance in sync.
@MainActor
@Observable
final class ThemeController {
    private(set) var theme: Theme = .folio
    @ObservationIgnored private var themeID: ThemeID = .system
    @ObservationIgnored private var observer: NSKeyValueObservation?

    init(id: ThemeID) {
        themeID = id
        observer = NSApp.observe(\.effectiveAppearance, options: [.new]) { [weak self] _, _ in
            DispatchQueue.main.async { self?.refresh() }
        }
        refresh()
    }

    func set(_ id: ThemeID) {
        themeID = id
        refresh()
    }

    private func refresh() {
        let dark = NSApp.effectiveAppearance.bestMatch(from: [.darkAqua, .aqua]) == .darkAqua
        let next = Theme.resolve(themeID, systemDark: dark)
        if next != theme { theme = next }
    }
}

private struct ThemeKey: EnvironmentKey {
    static let defaultValue: Theme = .folio
}

extension EnvironmentValues {
    var theme: Theme {
        get { self[ThemeKey.self] }
        set { self[ThemeKey.self] = newValue }
    }
}
