import AppKit

/// Full-size PNGs + small thumbnails on disk, with an in-memory cache for list rendering.
@MainActor
enum ImageStore {
    private static let cache: NSCache<NSString, NSImage> = {
        let c = NSCache<NSString, NSImage>()
        c.countLimit = 300
        return c
    }()

    static func url(_ name: String) -> URL { AppPaths.images.appendingPathComponent(name) }
    static func thumbURL(_ name: String) -> URL { AppPaths.images.appendingPathComponent("thumb_" + name) }

    /// Writes PNG + thumbnail. Returns (fileName, width, height, bytes).
    static func save(_ image: NSImage, pngData: Data?, id: UUID) -> (String, Int, Int, Int)? {
        guard let rep = bestRep(image) else { return nil }
        let png = pngData ?? rep.representation(using: .png, properties: [:])
        guard let png else { return nil }
        let name = id.uuidString + ".png"
        do {
            try JSONIO.writeData(png, to: url(name))
            if let thumb = thumbnail(image, maxSide: 220),
               let tdata = thumb.representation(using: .png, properties: [:]) {
                try? JSONIO.writeData(tdata, to: thumbURL(name))
            }
        } catch {
            return nil
        }
        return (name, rep.pixelsWide, rep.pixelsHigh, png.count)
    }

    static func image(_ name: String) -> NSImage? {
        let key = name as NSString
        if let img = cache.object(forKey: key) { return img }
        guard let img = NSImage(contentsOf: url(name)) else { return nil }
        cache.setObject(img, forKey: key)
        return img
    }

    static func thumbnail(_ name: String) -> NSImage? {
        let key = ("t_" + name) as NSString
        if let img = cache.object(forKey: key) { return img }
        let img = NSImage(contentsOf: thumbURL(name)) ?? NSImage(contentsOf: url(name))
        if let img { cache.setObject(img, forKey: key) }
        return img
    }

    static func data(_ name: String) -> Data? { try? Data(contentsOf: url(name)) }

    static func delete(_ name: String) {
        cache.removeObject(forKey: name as NSString)
        cache.removeObject(forKey: ("t_" + name) as NSString)
        try? FileManager.default.removeItem(at: url(name))
        try? FileManager.default.removeItem(at: thumbURL(name))
    }

    /// Removes files no item references (after crashes or imports).
    static func sweep(keeping names: Set<String>) {
        guard let files = try? FileManager.default.contentsOfDirectory(atPath: AppPaths.images.path) else { return }
        for f in files {
            let base = f.hasPrefix("thumb_") ? String(f.dropFirst(6)) : f
            if !names.contains(base) {
                try? FileManager.default.removeItem(at: AppPaths.images.appendingPathComponent(f))
            }
        }
    }

    private static func bestRep(_ image: NSImage) -> NSBitmapImageRep? {
        if let rep = image.representations.compactMap({ $0 as? NSBitmapImageRep }).first { return rep }
        guard let tiff = image.tiffRepresentation else { return nil }
        return NSBitmapImageRep(data: tiff)
    }

    private static func thumbnail(_ image: NSImage, maxSide: CGFloat) -> NSBitmapImageRep? {
        guard let rep = bestRep(image) else { return nil }
        let w = CGFloat(rep.pixelsWide), h = CGFloat(rep.pixelsHigh)
        guard w > 0, h > 0 else { return nil }
        let scale = min(1, maxSide / max(w, h))
        let tw = max(1, Int(w * scale)), th = max(1, Int(h * scale))
        guard let out = NSBitmapImageRep(bitmapDataPlanes: nil, pixelsWide: tw, pixelsHigh: th, bitsPerSample: 8,
                                         samplesPerPixel: 4, hasAlpha: true, isPlanar: false,
                                         colorSpaceName: .deviceRGB, bytesPerRow: 0, bitsPerPixel: 0) else { return nil }
        NSGraphicsContext.saveGraphicsState()
        NSGraphicsContext.current = NSGraphicsContext(bitmapImageRep: out)
        NSGraphicsContext.current?.imageInterpolation = .high
        rep.draw(in: NSRect(x: 0, y: 0, width: tw, height: th))
        NSGraphicsContext.restoreGraphicsState()
        return out
    }
}
