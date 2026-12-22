// Turns the Gemini-made artwork (assets/icon-source.png, a full-bleed square) into every icon Copia needs:
//  • App/Resources/Assets.xcassets/AppIcon.appiconset   macOS sizes on Apple's icon grid
//  • Windows/src/Copia/Assets/copia.{png,ico}, Windows/installer/copia.ico
//  • ChromeExtension/icons/icon{16,32,48,128}.png
//  • assets/icon-512.png                                for the README
// Usage: swift scripts/make-icons.swift   (run from the Copia folder)
import AppKit

let root = URL(fileURLWithPath: FileManager.default.currentDirectoryPath)
let art = NSImage(contentsOf: root.appendingPathComponent("assets/icon-source.png"))!
    .cgImage(forProposedRect: nil, context: nil, hints: nil)!
let W = CGFloat(art.width)
let srgb = CGColorSpace(name: CGColorSpace.sRGB)!

/// Part of the artwork to show, as fractions from the top left. Tiny icons move in on the head so it stays readable.
func crop(for shown: CGFloat) -> CGRect {
    shown <= 34 ? CGRect(x: 0.10, y: 0.06, width: 0.88, height: 0.88) : CGRect(x: 0, y: 0, width: 1, height: 1)
}

/// `fill` is how much of the canvas the rounded square covers.
func render(_ size: Int, fill: CGFloat, shadow: Bool = false) -> Data {
    let s = CGFloat(size)
    let ctx = CGContext(data: nil, width: size, height: size, bitsPerComponent: 8, bytesPerRow: 0, space: srgb,
                        bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue)!
    ctx.interpolationQuality = .high
    let side = (s * fill).rounded(), o = ((s - side) / 2).rounded(.down)
    let rect = CGRect(x: o, y: o, width: side, height: side)
    let shape = CGPath(roundedRect: rect, cornerWidth: side * 0.225, cornerHeight: side * 0.225, transform: nil)
    if shadow {
        ctx.saveGState()
        ctx.setShadow(offset: CGSize(width: 0, height: -s * 0.008), blur: s * 0.02, color: CGColor(gray: 0, alpha: 0.28))
        ctx.addPath(shape); ctx.setFillColor(CGColor(srgbRed: 0.08, green: 0.36, blue: 0.5, alpha: 1)); ctx.fillPath()
        ctx.restoreGState()
    }
    ctx.addPath(shape); ctx.clip()
    let c = crop(for: side)
    let part = art.cropping(to: CGRect(x: c.minX * W, y: c.minY * W, width: c.width * W, height: c.height * W))!
    // Halve step by step: one big jump down to 16 px would skip pixels and look jagged.
    var img = part
    while CGFloat(img.width) > side * 2 {
        let n = img.width / 2
        let half = CGContext(data: nil, width: n, height: n, bitsPerComponent: 8, bytesPerRow: 0, space: srgb,
                             bitmapInfo: CGImageAlphaInfo.noneSkipLast.rawValue)!
        half.interpolationQuality = .high
        half.draw(img, in: CGRect(x: 0, y: 0, width: n, height: n)); img = half.makeImage()!
    }
    ctx.draw(img, in: rect)
    return NSBitmapImageRep(cgImage: ctx.makeImage()!).representation(using: .png, properties: [:])!
}
func write(_ data: Data, _ path: String) { try! data.write(to: root.appendingPathComponent(path)) }

// macOS: 824/1024 content with a soft shadow, like system icons
let grid: CGFloat = 824.0 / 1024.0
let set = "App/Resources/Assets.xcassets/AppIcon.appiconset"
var images: [[String: String]] = []
for base in [16, 32, 128, 256, 512] {
    for scale in [1, 2] {
        let name = "icon_\(base)x\(base)\(scale == 2 ? "@2x" : "").png"
        write(render(base * scale, fill: grid, shadow: true), "\(set)/\(name)")
        images.append(["idiom": "mac", "size": "\(base)x\(base)", "scale": "\(scale)x", "filename": name])
    }
}
write(try! JSONSerialization.data(withJSONObject: ["images": images, "info": ["version": 1, "author": "copia"]] as [String: Any],
                                  options: [.prettyPrinted, .sortedKeys]), "\(set)/Contents.json")
write(render(512, fill: grid, shadow: true), "assets/icon-512.png")

// Browser extension
for size in [16, 32, 48, 128] { write(render(size, fill: size <= 48 ? 1 : 0.94), "ChromeExtension/icons/icon\(size).png") }

// Windows: icons fill their square; .ico holds PNGs for each size
write(render(512, fill: 0.94), "Windows/src/Copia/Assets/copia.png")
let sizes = [16, 20, 24, 32, 40, 48, 64, 128, 256]
let pngs = sizes.map { render($0, fill: $0 <= 48 ? 1 : 0.94) }
func le16(_ v: Int) -> [UInt8] { [UInt8(v & 255), UInt8(v >> 8 & 255)] }
func le32(_ v: Int) -> [UInt8] { le16(v & 0xFFFF) + le16(v >> 16) }
var ico = Data(le16(0) + le16(1) + le16(sizes.count)), offset = 6 + 16 * sizes.count
for (s, p) in zip(sizes, pngs) {
    ico.append(contentsOf: [UInt8(s & 255), UInt8(s & 255), 0, 0] + le16(1) + le16(32) + le32(p.count) + le32(offset)); offset += p.count
}
pngs.forEach { ico.append($0) }
write(ico, "Windows/src/Copia/Assets/copia.ico"); write(ico, "Windows/installer/copia.ico")
print("Icons written.")
