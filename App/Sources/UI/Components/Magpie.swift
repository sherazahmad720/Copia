import SwiftUI
import AppKit

/// Copia's magpie. It says at a glance what the app is doing, and is never needed to understand it.
struct Magpie: View {
    enum Pose: String, CaseIterable {
        case alert, sleep, carry, key, search, fly

        /// Where the eye is, as a fraction of the artwork, so it can blink. Asleep it is already shut.
        fileprivate var eye: UnitPoint? {
            switch self {
            case .alert, .carry: return UnitPoint(x: 0.665, y: 0.199)
            case .key: return UnitPoint(x: 0.654, y: 0.191)
            case .search: return UnitPoint(x: 0.810, y: 0.580)
            case .fly: return UnitPoint(x: 0.746, y: 0.577)
            case .sleep: return nil
            }
        }
    }

    let pose: Pose
    /// Height of the artwork. The feet stand on its bottom edge.
    var height: CGFloat = 90

    @Environment(\.theme) private var theme
    @Environment(\.accessibilityReduceMotion) private var reduceMotion
    @State private var blink = false
    @State private var hop: CGFloat = 0
    @State private var breath = false

    private static let ratio: CGFloat = 576.0 / 408.0
    private var width: CGFloat { height * Self.ratio }

    var body: some View {
        ZStack {
            if let img = Art.image("magpie-\(pose.rawValue)", "png") {
                Image(nsImage: img).resizable().interpolation(.high).id(pose).transition(.opacity)
            }
            if blink, let eye = pose.eye {
                Ellipse().fill(Color(hex: 0x1B2745)).frame(width: height * 0.066, height: height * 0.062)
                    .position(x: width * eye.x, y: height * eye.y)
            }
        }
        .frame(width: width, height: height)
        // Moonlight on the feathers, so the dark head stands out from the night sky.
        .shadow(color: theme.isDark ? Color(hex: 0xBFE3F2, alpha: 0.42) : .clear, radius: min(1.2, max(0.6, height * 0.012)))
        .scaleEffect(x: 1, y: breath ? 1.025 : 1, anchor: .bottom)
        .offset(y: height * 0.025 - hop)
        .animation(reduceMotion ? nil : .easeOut(duration: 0.14), value: pose)
        .contentShape(Rectangle())
        .onTapGesture { jump() }
        .onChange(of: pose) { _, _ in jump() }
        .task(id: pose) { await live() }
        .accessibilityHidden(true)
    }

    private func jump() {
        guard !reduceMotion else { return }
        withAnimation(.easeOut(duration: 0.11)) { hop = height * 0.09 }
        withAnimation(.spring(duration: 0.32, bounce: 0.45).delay(0.11)) { hop = 0 }
    }

    /// Short, occasional movements with nothing running in between, so the bird costs no battery.
    private func live() async {
        blink = false; breath = false
        guard !reduceMotion else { return }
        while !Task.isCancelled {
            try? await Task.sleep(for: .seconds(.random(in: 2.4...5.5)), tolerance: .seconds(0.5))
            if Task.isCancelled { return }
            if pose == .sleep {
                withAnimation(.easeInOut(duration: 1.3)) { breath = true }
                try? await Task.sleep(for: .seconds(1.3))
                withAnimation(.easeInOut(duration: 1.5)) { breath = false }
            } else {
                blink = true
                try? await Task.sleep(for: .milliseconds(130))
                blink = false
                if Int.random(in: 0..<6) == 0 { jump() }
            }
        }
    }
}

// MARK: - Scenery

/// Hills under a sun or moon. Fades into the sky colour at the top.
struct Hills: View {
    @Environment(\.theme) private var theme
    static let ratio: CGFloat = 640.0 / 716.0
    var body: some View {
        if let img = Art.image(theme.isDark ? "hills-night" : "hills-day", "jpg") {
            Image(nsImage: img).resizable()
                .mask(LinearGradient(stops: [.init(color: .clear, location: 0), .init(color: .black, location: 0.1)], startPoint: .top, endPoint: .bottom))
                .accessibilityHidden(true)
        }
    }
}

/// The wide landscape, cropped to whatever space it gets, always keeping the ground.
struct Landscape: View {
    /// Dissolves into the page above it.
    var faded = false
    @Environment(\.theme) private var theme
    var body: some View {
        Color.clear.overlay(alignment: .bottom) {
            if let img = Art.image(theme.isDark ? "scene-night" : "scene-day", "jpg") {
                Image(nsImage: img).resizable().aspectRatio(contentMode: .fill)
            }
        }
        .clipped()
        .mask(LinearGradient(stops: [.init(color: faded ? .clear : .black, location: 0), .init(color: .black, location: 0.4)], startPoint: .top, endPoint: .bottom))
        .accessibilityHidden(true)
    }
}

/// The sun, or at night the moon.
struct SkyLight: View {
    var size: CGFloat = 20
    @Environment(\.theme) private var theme
    var body: some View {
        Circle().fill(theme.gold.gradient).frame(width: size, height: size)
            .background(Circle().fill(RadialGradient(colors: [theme.gold.opacity(theme.isDark ? 0.28 : 0.4), theme.gold.opacity(0)],
                                                     center: .center, startRadius: size * 0.4, endRadius: size * 2)).frame(width: size * 4, height: size * 4))
            .accessibilityHidden(true)
    }
}

@MainActor
enum Art {
    private static var cache: [String: NSImage] = [:]
    static func image(_ name: String, _ ext: String) -> NSImage? {
        if let hit = cache[name] { return hit }
        guard let url = Bundle.main.url(forResource: name, withExtension: ext), let img = NSImage(contentsOf: url) else { return nil }
        cache[name] = img
        return img
    }
}
