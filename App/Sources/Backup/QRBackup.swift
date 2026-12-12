import AppKit
import CoreImage
import PDFKit
import Vision

/// Paper / image backup: a CopiaBackup compressed and split across numbered QR codes.
///
/// Payload format (one per QR):  COPIA1|<setID>|<index>|<total>|<base64 chunk>
///   • setID ties the codes of one backup together, so codes can be scanned in any order.
///   • The joined chunks are base64 of zlib-compressed JSON.
/// The vault inside stays encrypted with the master password; clipboard history is limited to pinned items.
enum QRBackup {
    static let prefix = "COPIA1"
    static let chunkSize = 800           // base64 chars per QR → ~version 22 at correction M; reads reliably from paper and photos
    static let perPage = 6

    struct Progress { let have: Int; let total: Int }

    enum Failure: LocalizedError {
        case tooLarge, incomplete, corrupt
        var errorDescription: String? {
            switch self {
            case .tooLarge: return "This backup is too large for QR codes."
            case .incomplete: return "Some QR codes are still missing."
            case .corrupt: return "These QR codes don't form a valid Copia backup."
            }
        }
    }

    /// The trimmed backup that goes into QR codes.
    static func paperCopy(of full: CopiaBackup) -> CopiaBackup {
        var b = full
        b.clipboard = full.clipboard?.filter { $0.isPinned && $0.kind != .image }
        b.images = nil
        return b
    }

    static func payloads(for backup: CopiaBackup) throws -> [String] {
        let json = try JSONIO.encoder().encode(paperCopy(of: backup))
        guard let packed = try? (json as NSData).compressed(using: .zlib) as Data else { throw Failure.corrupt }
        let b64 = packed.base64EncodedString()
        let chars = Array(b64)
        let total = max(1, Int(ceil(Double(chars.count) / Double(chunkSize))))
        guard total <= 400 else { throw Failure.tooLarge }
        let setID = String(UUID().uuidString.prefix(8))
        return (0..<total).map { i in
            let start = i * chunkSize
            let chunk = String(chars[start..<min(chars.count, start + chunkSize)])
            return "\(prefix)|\(setID)|\(i + 1)|\(total)|\(chunk)"
        }
    }

    // MARK: Rendering

    static func qrImage(_ payload: String, side: CGFloat) -> NSImage? {
        guard let filter = CIFilter(name: "CIQRCodeGenerator") else { return nil }
        filter.setValue(Data(payload.utf8), forKey: "inputMessage")
        filter.setValue("M", forKey: "inputCorrectionLevel")
        guard let output = filter.outputImage else { return nil }
        let scale = max(1, floor(side * 2 / output.extent.width))
        let scaled = output.transformed(by: CGAffineTransform(scaleX: scale, y: scale))
        let rep = NSCIImageRep(ciImage: scaled)
        let img = NSImage(size: NSSize(width: side, height: side))
        img.addRepresentation(rep)
        return img
    }

    /// Writes a printable PDF: 6 numbered codes per page.
    static func writePDF(_ payloads: [String], to url: URL, subtitle: String) throws {
        var box = CGRect(x: 0, y: 0, width: 612, height: 792)      // US Letter (prints fine on A4)
        guard let ctx = CGContext(url as CFURL, mediaBox: &box, nil) else { throw CocoaError(.fileWriteUnknown) }
        let pages = stride(from: 0, to: payloads.count, by: perPage).map { Array(payloads[$0..<min(payloads.count, $0 + perPage)]) }
        let side: CGFloat = 200
        for (p, page) in pages.enumerated() {
            ctx.beginPDFPage(nil)
            ctx.setFillColor(NSColor.white.cgColor)
            ctx.fill(box)
            NSGraphicsContext.saveGraphicsState()
            NSGraphicsContext.current = NSGraphicsContext(cgContext: ctx, flipped: false)
            ("Copia QR backup  ·  page \(p + 1) of \(pages.count)" as NSString)
                .draw(at: NSPoint(x: 72, y: 752), withAttributes: [.font: NSFont.boldSystemFont(ofSize: 14), .foregroundColor: NSColor.black])
            (subtitle as NSString).draw(at: NSPoint(x: 72, y: 736),
                                        withAttributes: [.font: NSFont.systemFont(ofSize: 9.5), .foregroundColor: NSColor.darkGray])
            for (i, payload) in page.enumerated() {
                let col = i % 2, row = i / 2
                let x: CGFloat = 72 + CGFloat(col) * (side + 68)
                let y: CGFloat = 520 - CGFloat(row) * (side + 24)
                if let img = qrImage(payload, side: side) {
                    img.draw(in: NSRect(x: x, y: y, width: side, height: side))
                }
                let parts = payload.split(separator: "|", maxSplits: 4)
                let label = parts.count >= 4 ? "Code \(parts[2]) of \(parts[3])" : ""
                (label as NSString).draw(at: NSPoint(x: x + 2, y: y - 14),
                                         withAttributes: [.font: NSFont.systemFont(ofSize: 8.5), .foregroundColor: NSColor.gray])
            }
            ("Restore: Copia → Settings → Backup → Restore from QR backup. Scan in any order. Keep this paper private."
             as NSString).draw(at: NSPoint(x: 72, y: 30), withAttributes: [.font: NSFont.systemFont(ofSize: 8.5), .foregroundColor: NSColor.gray])
            NSGraphicsContext.restoreGraphicsState()
            ctx.endPDFPage()
        }
        ctx.closePDF()
    }

    // MARK: Reading

    /// All QR payloads in a PDF (every page) or an image file.
    static func readPayloads(from url: URL) async -> [String] {
        var found = Set<String>()
        if url.pathExtension.lowercased() == "pdf", let doc = PDFDocument(url: url) {
            for i in 0..<doc.pageCount {
                guard let page = doc.page(at: i) else { continue }
                // Two render scales: a code missed at one size is usually caught at the other.
                for scale in [3.0, 4.5] as [CGFloat] {
                    if let cg = render(page, scale: scale) { found.formUnion(await detect(cg)) }
                }
            }
        } else if let img = NSImage(contentsOf: url), let cg = img.cgImage(forProposedRect: nil, context: nil, hints: nil) {
            found.formUnion(await detect(cg))
        }
        return Array(found)
    }

    private static func render(_ page: PDFPage, scale: CGFloat) -> CGImage? {
        let bounds = page.bounds(for: .mediaBox)
        let img = NSImage(size: NSSize(width: bounds.width * scale, height: bounds.height * scale), flipped: false) { rect in
            NSColor.white.setFill(); rect.fill()
            guard let ctx = NSGraphicsContext.current?.cgContext else { return false }
            ctx.interpolationQuality = .none
            ctx.scaleBy(x: scale, y: scale)
            page.draw(with: .mediaBox, to: ctx)
            return true
        }
        return img.cgImage(forProposedRect: nil, context: nil, hints: nil)
    }

    private static func detect(_ cg: CGImage) async -> [String] {
        await Task.detached(priority: .userInitiated) { () -> [String] in
            let request = VNDetectBarcodesRequest()
            request.symbologies = [.qr]
            try? VNImageRequestHandler(cgImage: cg).perform([request])
            return (request.results ?? []).compactMap(\.payloadStringValue)
        }.value
    }

    /// Collects scanned codes (any order, duplicates ignored) until the set is complete.
    final class Assembler {
        private(set) var setID: String?
        private(set) var total = 0
        private var chunks: [Int: String] = [:]

        var progress: Progress { Progress(have: chunks.count, total: total) }
        var isComplete: Bool { total > 0 && chunks.count == total }

        /// Returns false when the payload isn't a Copia QR code or belongs to a different backup.
        @discardableResult
        func add(_ payload: String) -> Bool {
            let parts = payload.split(separator: "|", maxSplits: 4, omittingEmptySubsequences: false).map(String.init)
            guard parts.count == 5, parts[0] == QRBackup.prefix, let idx = Int(parts[2]), let tot = Int(parts[3]),
                  tot > 0, (1...tot).contains(idx) else { return false }
            if let setID, setID != parts[1] { return false }
            setID = parts[1]
            total = tot
            chunks[idx] = parts[4]
            return true
        }

        func backup() throws -> CopiaBackup {
            guard isComplete else { throw Failure.incomplete }
            let b64 = (1...total).compactMap { chunks[$0] }.joined()
            guard let packed = Data(base64Encoded: b64),
                  let json = try? (packed as NSData).decompressed(using: .zlib) as Data,
                  let backup = try? JSONIO.decoder.decode(CopiaBackup.self, from: json) else { throw Failure.corrupt }
            return backup
        }
    }
}
