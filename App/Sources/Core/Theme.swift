import SwiftUI
import AppKit
import Observation

/// Copia has one look, Magpie, by day and by night. A magpie collects things and keeps them safe, so:
///  • ink, white and the teal-to-blue sheen of its feathers colour the interface;
///  • gold is kept for treasure: whatever you pinned, starred or unlocked;
///  • the bird itself lives in the app and reacts to what you do (see Magpie.swift).
enum ThemeID: String, Codable, CaseIterable, Identifiable {
    case system, day, night
    var id: String { rawValue }

    init(from decoder: Decoder) throws {
        let raw = try decoder.singleValueContainer().decode(String.self)
        switch raw {
        case "aurora", "phosphor", "graphite": self = .night          // looks from older versions
        case "folio", "riso", "daylight", "sand": self = .day
        default: self = ThemeID(rawValue: raw) ?? .system
        }
    }

    var label: String {
        switch self {
        case .system: return "Automatic"
        case .day: return "Day"
        case .night: return "Night"
        }
    }
    var blurb: String {
        switch self {
        case .system: return "Follows your Mac"
        case .day: return "Clear sky and dark ink"
        case .night: return "Moonlight, easy on the eyes"
        }
    }
}

struct Theme: Equatable {
    let isDark: Bool

    // Colour
    let background: Color
    /// The sky: sidebar, panel header and footer. Matches the top edge of the hills artwork.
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
    /// Pins, stars and keys. A fill colour; use `warning` for words.
    let gold: Color
    let success: Color
    let warning: Color
    let danger: Color
    /// The two ends of the feather sheen.
    let sheenColors: [Color]
    /// Feather hues that tell kinds of clips apart: text, link, image, file.
    let kinds: [Color]

    // Shape & density
    let cardRadius: CGFloat = 14
    let rowRadius: CGFloat = 9
    let buttonRadius: CGFloat = 8
    /// Small things inside controls: keyboard hints, keyword chips, menu rows.
    let chipRadius: CGFloat = 6
    let rowPadding: CGFloat = 8
    let rowSpacing: CGFloat = 2

    static func == (a: Theme, b: Theme) -> Bool { a.isDark == b.isDark }

    var accentSoft: Color { accent.opacity(isDark ? 0.18 : 0.11) }
    /// Marks what you searched for.
    var matchFill: Color { gold.opacity(isDark ? 0.34 : 0.42) }
    /// Gold for small symbols: deep enough to see on white.
    var treasure: Color { isDark ? gold : Color(hex: 0xB87A00) }
    var sheen: LinearGradient { LinearGradient(colors: sheenColors, startPoint: .topLeading, endPoint: .bottomTrailing) }
    var colorScheme: ColorScheme { isDark ? .dark : .light }
    var nsAppearance: NSAppearance? { NSAppearance(named: isDark ? .darkAqua : .aqua) }

    // MARK: Fonts — mirrors Font.system(size:weight:design:) so call sites read naturally

    func font(size: CGFloat, weight: Font.Weight = .regular, design: Font.Design = .default) -> Font {
        switch design {
        case .rounded: return display(size, weight)
        case .monospaced: return .system(size: size * 0.95, weight: weight, design: .monospaced)
        default: return .system(size: size, weight: weight)
        }
    }

    /// Titles. Avenir Next ships with every Mac and has the same cut-paper shapes as the artwork.
    func display(_ size: CGFloat, _ weight: Font.Weight = .bold) -> Font {
        let face: String
        switch weight {
        case .ultraLight, .thin, .light, .regular: face = "AvenirNext-Regular"
        case .medium: face = "AvenirNext-Medium"
        case .semibold: face = "AvenirNext-DemiBold"
        default: face = "AvenirNext-Bold"
        }
        return .custom(face, fixedSize: size)
    }

    /// Keyboard symbols (⌘ ⇧ ⌥ ↩ ⌫).
    func keyFont(_ size: CGFloat, weight: Font.Weight = .semibold) -> Font { .system(size: size, weight: weight, design: .rounded) }

    static func resolve(_ id: ThemeID, systemDark: Bool) -> Theme {
        switch id {
        case .system: return systemDark ? .night : .day
        case .day: return .day
        case .night: return .night
        }
    }

    // MARK: - Day and night

    static let day = Theme(
        isDark: false,
        background: Color(hex: 0xF7FAFB), sidebar: Color(hex: 0xE1EBEE), surface: Color(hex: 0xFFFFFF),
        surfaceHover: Color(hex: 0xEAF1F4), elevated: Color(hex: 0xFFFFFF), border: Color(hex: 0xCEDBE1),
        text: Color(hex: 0x10222C), textSecondary: Color(hex: 0x3E525C), textTertiary: Color(hex: 0x51656F),
        accent: Color(hex: 0x0B6478), accentText: .white, selection: Color(hex: 0x0B6478, alpha: 0.12),
        gold: Color(hex: 0xF2B632), success: Color(hex: 0x17724A), warning: Color(hex: 0x855800), danger: Color(hex: 0xB3262E),
        sheenColors: [Color(hex: 0x0D7480), Color(hex: 0x1C5796)],
        kinds: [Color(hex: 0x0B6478), Color(hex: 0x2A62B8), Color(hex: 0x6450BE), Color(hex: 0x1F7A5A)])

    static let night = Theme(
        isDark: true,
        background: Color(hex: 0x0F1A22), sidebar: Color(hex: 0x182633), surface: Color(hex: 0x172631),
        surfaceHover: Color(hex: 0x1F323F), elevated: Color(hex: 0x1C2E3A), border: Color(hex: 0x2B404D),
        text: Color(hex: 0xEAF3F6), textSecondary: Color(hex: 0xBACBD3), textTertiary: Color(hex: 0x9AAFB9),
        accent: Color(hex: 0x62CBDD), accentText: Color(hex: 0x06222A), selection: Color(hex: 0x62CBDD, alpha: 0.17),
        gold: Color(hex: 0xF6C95C), success: Color(hex: 0x63D49D), warning: Color(hex: 0xF6C95C), danger: Color(hex: 0xFF8585),
        sheenColors: [Color(hex: 0x6CD8CF), Color(hex: 0x79B6F5)],
        kinds: [Color(hex: 0x62CBDD), Color(hex: 0x85B4F8), Color(hex: 0xB3A4F5), Color(hex: 0x6FD3A8)])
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
    private(set) var theme: Theme = .day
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
    static let defaultValue: Theme = .day
}

extension EnvironmentValues {
    var theme: Theme {
        get { self[ThemeKey.self] }
        set { self[ThemeKey.self] = newValue }
    }
}
