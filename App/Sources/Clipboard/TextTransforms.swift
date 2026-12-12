import Foundation
import Vision
import AppKit

/// Quick "paste as…" transforms available from the ⌘K action menu.
enum TextTransform: String, CaseIterable, Identifiable {
    case plain, trim, upper, lower, title, sentence, slug, camel, snake
    case jsonPretty, jsonMinify, urlEncode, urlDecode, base64Encode, base64Decode, removeLineBreaks, sortLines, dedupeLines

    var id: String { rawValue }

    var label: String {
        switch self {
        case .plain: return "Plain text"
        case .trim: return "Trim whitespace"
        case .upper: return "UPPERCASE"
        case .lower: return "lowercase"
        case .title: return "Title Case"
        case .sentence: return "Sentence case"
        case .slug: return "slug-case"
        case .camel: return "camelCase"
        case .snake: return "snake_case"
        case .jsonPretty: return "Format JSON"
        case .jsonMinify: return "Minify JSON"
        case .urlEncode: return "URL encode"
        case .urlDecode: return "URL decode"
        case .base64Encode: return "Base64 encode"
        case .base64Decode: return "Base64 decode"
        case .removeLineBreaks: return "Join lines"
        case .sortLines: return "Sort lines"
        case .dedupeLines: return "Remove duplicate lines"
        }
    }

    var symbol: String {
        switch self {
        case .plain: return "textformat"
        case .trim: return "scissors"
        case .upper, .lower, .title, .sentence: return "textformat.size"
        case .slug, .camel, .snake: return "character.cursor.ibeam"
        case .jsonPretty, .jsonMinify: return "curlybraces"
        case .urlEncode, .urlDecode: return "link"
        case .base64Encode, .base64Decode: return "number"
        case .removeLineBreaks: return "arrow.right.to.line"
        case .sortLines: return "arrow.up.arrow.down"
        case .dedupeLines: return "line.3.horizontal.decrease"
        }
    }

    func apply(_ s: String) -> String? {
        switch self {
        case .plain: return s
        case .trim: return s.trimmingCharacters(in: .whitespacesAndNewlines)
        case .upper: return s.uppercased()
        case .lower: return s.lowercased()
        case .title: return s.capitalized
        case .sentence:
            let lower = s.lowercased()
            return lower.prefix(1).uppercased() + lower.dropFirst()
        case .slug: return words(s).joined(separator: "-")
        case .snake: return words(s).joined(separator: "_")
        case .camel:
            let w = words(s)
            guard let first = w.first else { return "" }
            return first + w.dropFirst().map { $0.prefix(1).uppercased() + $0.dropFirst() }.joined()
        case .jsonPretty, .jsonMinify:
            guard let data = s.data(using: .utf8),
                  let obj = try? JSONSerialization.jsonObject(with: data, options: [.fragmentsAllowed]) else { return nil }
            let opts: JSONSerialization.WritingOptions = self == .jsonPretty
                ? [.prettyPrinted, .sortedKeys, .withoutEscapingSlashes, .fragmentsAllowed]
                : [.withoutEscapingSlashes, .fragmentsAllowed]
            guard let out = try? JSONSerialization.data(withJSONObject: obj, options: opts) else { return nil }
            return String(data: out, encoding: .utf8)
        case .urlEncode:
            return s.addingPercentEncoding(withAllowedCharacters: .urlQueryAllowed.subtracting(CharacterSet(charactersIn: "&=+?#")))
        case .urlDecode: return s.removingPercentEncoding
        case .base64Encode: return Data(s.utf8).base64EncodedString()
        case .base64Decode:
            let clean = s.trimmingCharacters(in: .whitespacesAndNewlines)
            guard let d = Data(base64Encoded: clean, options: .ignoreUnknownCharacters) else { return nil }
            return String(data: d, encoding: .utf8)
        case .removeLineBreaks:
            return s.components(separatedBy: .newlines).map { $0.trimmingCharacters(in: .whitespaces) }
                .filter { !$0.isEmpty }.joined(separator: " ")
        case .sortLines:
            return s.components(separatedBy: .newlines).sorted { $0.localizedCaseInsensitiveCompare($1) == .orderedAscending }
                .joined(separator: "\n")
        case .dedupeLines:
            var seen = Set<String>()
            return s.components(separatedBy: .newlines).filter { seen.insert($0).inserted }.joined(separator: "\n")
        }
    }

    private func words(_ s: String) -> [String] {
        // split camelCase boundaries too
        let spaced = s.replacingOccurrences(of: "([a-z0-9])([A-Z])", with: "$1 $2", options: .regularExpression)
        return spaced.lowercased().components(separatedBy: CharacterSet.alphanumerics.inverted).filter { !$0.isEmpty }
    }
}

/// On-device text recognition and QR decoding (Vision framework, nothing leaves the Mac).
enum VisionService {
    static func recognizeText(in image: NSImage) async -> String? {
        guard let cg = image.cgImage(forProposedRect: nil, context: nil, hints: nil) else { return nil }
        return await Task.detached(priority: .userInitiated) { () -> String? in
            let request = VNRecognizeTextRequest()
            request.recognitionLevel = .accurate
            request.usesLanguageCorrection = true
            guard (try? VNImageRequestHandler(cgImage: cg).perform([request])) != nil else { return nil }
            let lines = (request.results ?? []).compactMap { $0.topCandidates(1).first?.string }
            return lines.isEmpty ? nil : lines.joined(separator: "\n")
        }.value
    }

    static func decodeQR(in image: NSImage) async -> String? {
        guard let cg = image.cgImage(forProposedRect: nil, context: nil, hints: nil) else { return nil }
        return await Task.detached(priority: .userInitiated) { () -> String? in
            let request = VNDetectBarcodesRequest()
            request.symbologies = [.qr]
            guard (try? VNImageRequestHandler(cgImage: cg).perform([request])) != nil else { return nil }
            return (request.results ?? []).compactMap(\.payloadStringValue).first
        }.value
    }
}
