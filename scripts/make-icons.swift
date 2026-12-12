// Turns the Gemini-generated artwork (assets/icon-source.png) into:
//  • App/Resources/Assets.xcassets/AppIcon.appiconset (macOS sizes, Apple icon grid, transparent corners)
//  • ChromeExtension/icons/icon{16,32,48,128}.png
// Usage: swift scripts/make-icons.swift   (run from the Copia folder)
import AppKit
import CoreGraphics

let root = URL(fileURLWithPath: FileManager.default.currentDirectoryPath)
let source = root.appendingPathComponent("assets/icon-source.png")

guard let srcImage = NSImage(contentsOf: source),
      let cg = srcImage.cgImage(forProposedRect: nil, context: nil, hints: nil) else {
    fatalError("Cannot read \(source.path)")
}

// 1. Find the squircle: bounding box of pixels that differ from the flat background colour.
let w = cg.width, h = cg.height
let ctx = CGContext(data: nil, width: w, height: h, bitsPerComponent: 8, bytesPerRow: w * 4,
                    space: CGColorSpaceCreateDeviceRGB(), bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue)!
ctx.draw(cg, in: CGRect(x: 0, y: 0, width: w, height: h))
let px = ctx.data!.bindMemory(to: UInt8.self, capacity: w * h * 4)
func pixel(_ x: Int, _ y: Int) -> (Int, Int, Int) {
    let i = (y * w + x) * 4
    return (Int(px[i]), Int(px[i + 1]), Int(px[i + 2]))
}
let bg = pixel(4, 4)
func isBackground(_ x: Int, _ y: Int) -> Bool {
    let p = pixel(x, y)
    return abs(p.0 - bg.0) + abs(p.1 - bg.1) + abs(p.2 - bg.2) < 40
}
var minX = w, minY = h, maxX = 0, maxY = 0
for y in stride(from: 0, to: h, by: 2) {
    for x in stride(from: 0, to: w, by: 2) where !isBackground(x, y) {
        minX = min(minX, x); maxX = max(maxX, x); minY = min(minY, y); maxY = max(maxY, y)
    }
}
// shrink a hair so no anti-aliased grey halo survives
let inset = 3
let side = min(maxX - minX, maxY - minY) - inset * 2
let cropRect = CGRect(x: minX + inset, y: h - (minY + inset) - side, width: side, height: side) // CG origin bottom-left
// CGImage cropping uses top-left origin
let cropped = cg.cropping(to: CGRect(x: minX + inset, y: minY + inset, width: side, height: side))!
_ = cropRect

// 2. Render into a canvas with a continuous-corner mask.
func render(size: Int, contentFraction: CGFloat, radiusFraction: CGFloat) -> Data {
    let rep = NSBitmapImageRep(bitmapDataPlanes: nil, pixelsWide: size, pixelsHigh: size, bitsPerSample: 8,
                               samplesPerPixel: 4, hasAlpha: true, isPlanar: false, colorSpaceName: .deviceRGB,
                               bytesPerRow: 0, bitsPerPixel: 0)!
    NSGraphicsContext.saveGraphicsState()
    let g = NSGraphicsContext(bitmapImageRep: rep)!
    NSGraphicsContext.current = g
    g.imageInterpolation = .high
    let s = CGFloat(size)
    let content = s * contentFraction
    let origin = (s - content) / 2
    let rect = NSRect(x: origin, y: origin, width: content, height: content)
    // soft drop shadow like system icons (only on the app icon)
    if contentFraction < 0.95 {
        let shadow = NSShadow()
        shadow.shadowColor = NSColor.black.withAlphaComponent(0.28)
        shadow.shadowBlurRadius = s * 0.02
        shadow.shadowOffset = NSSize(width: 0, height: -s * 0.008)
        shadow.set()
        NSColor.black.setFill()
        NSBezierPath(roundedRect: rect, xRadius: content * radiusFraction, yRadius: content * radiusFraction).fill()
        NSShadow().set()
    }
    let path = NSBezierPath(roundedRect: rect, xRadius: content * radiusFraction, yRadius: content * radiusFraction)
    path.addClip()
    NSImage(cgImage: cropped, size: NSSize(width: side, height: side)).draw(in: rect)
    NSGraphicsContext.restoreGraphicsState()
    return rep.representation(using: .png, properties: [:])!
}

let iconset = root.appendingPathComponent("App/Resources/Assets.xcassets/AppIcon.appiconset")
try? FileManager.default.createDirectory(at: iconset, withIntermediateDirectories: true)
var images: [[String: String]] = []
for base in [16, 32, 128, 256, 512] {
    for scale in [1, 2] {
        let px = base * scale
        let name = "icon_\(base)x\(base)\(scale == 2 ? "@2x" : "").png"
        // Apple grid: 824/1024 content, ~22.5% corner radius
        try! render(size: px, contentFraction: 824.0 / 1024.0, radiusFraction: 0.225).write(to: iconset.appendingPathComponent(name))
        images.append(["idiom": "mac", "size": "\(base)x\(base)", "scale": "\(scale)x", "filename": name])
    }
}
let contents: [String: Any] = ["images": images, "info": ["version": 1, "author": "copia"]]
try! JSONSerialization.data(withJSONObject: contents, options: [.prettyPrinted, .sortedKeys])
    .write(to: iconset.appendingPathComponent("Contents.json"))
try! #"{"info":{"version":1,"author":"copia"}}"#.data(using: .utf8)!
    .write(to: iconset.deletingLastPathComponent().appendingPathComponent("Contents.json"))

let ext = root.appendingPathComponent("ChromeExtension/icons")
try? FileManager.default.createDirectory(at: ext, withIntermediateDirectories: true)
for size in [16, 32, 48, 128] {
    try! render(size: size, contentFraction: size <= 32 ? 1.0 : 0.94, radiusFraction: 0.225)
        .write(to: ext.appendingPathComponent("icon\(size).png"))
}
// Large preview for README
try! render(size: 512, contentFraction: 824.0 / 1024.0, radiusFraction: 0.225)
    .write(to: root.appendingPathComponent("assets/icon-512.png"))
print("Icons written. Squircle detected at x:\(minX)…\(maxX) y:\(minY)…\(maxY)")
