import AppKit
import ApplicationServices

/// Finds the text caret of the focused element in any app via the Accessibility API,
/// so suggestions appear right where the user is typing.
enum CaretLocator {
    /// Caret rect in Cocoa screen coordinates (origin bottom-left), or nil when the app doesn't expose it.
    static func caretRect() -> NSRect? {
        let system = AXUIElementCreateSystemWide()
        AXUIElementSetMessagingTimeout(system, 0.12)
        var focusedRef: CFTypeRef?
        guard AXUIElementCopyAttributeValue(system, kAXFocusedUIElementAttribute as CFString, &focusedRef) == .success,
              let focusedRef, CFGetTypeID(focusedRef) == AXUIElementGetTypeID() else { return nil }
        let focused = focusedRef as! AXUIElement
        AXUIElementSetMessagingTimeout(focused, 0.12)

        var rangeRef: CFTypeRef?
        guard AXUIElementCopyAttributeValue(focused, kAXSelectedTextRangeAttribute as CFString, &rangeRef) == .success,
              let rangeRef, CFGetTypeID(rangeRef) == AXValueGetTypeID() else {
            return elementFrame(focused)
        }
        var range = CFRange()
        AXValueGetValue(rangeRef as! AXValue, .cfRange, &range)
        // Ask for the bounds of the character just before the caret (more apps support a 1-char range).
        var probe = CFRange(location: max(0, range.location - 1), length: range.location > 0 ? 1 : 0)
        guard let probeValue = AXValueCreate(.cfRange, &probe) else { return elementFrame(focused) }

        var boundsRef: CFTypeRef?
        let status = AXUIElementCopyParameterizedAttributeValue(focused, kAXBoundsForRangeParameterizedAttribute as CFString,
                                                                probeValue, &boundsRef)
        guard status == .success, let boundsRef, CFGetTypeID(boundsRef) == AXValueGetTypeID() else {
            return elementFrame(focused)
        }
        var rect = CGRect.zero
        AXValueGetValue(boundsRef as! AXValue, .cgRect, &rect)
        guard rect.width >= 0, rect.height > 0, rect.origin.x > -10_000 else { return elementFrame(focused) }
        if range.location > 0 { rect.origin.x += rect.width; rect.size.width = 1 }
        return flip(rect)
    }

    private static func elementFrame(_ el: AXUIElement) -> NSRect? {
        var posRef: CFTypeRef?, sizeRef: CFTypeRef?
        guard AXUIElementCopyAttributeValue(el, kAXPositionAttribute as CFString, &posRef) == .success,
              AXUIElementCopyAttributeValue(el, kAXSizeAttribute as CFString, &sizeRef) == .success,
              let posRef, let sizeRef else { return nil }
        var p = CGPoint.zero, s = CGSize.zero
        AXValueGetValue(posRef as! AXValue, .cgPoint, &p)
        AXValueGetValue(sizeRef as! AXValue, .cgSize, &s)
        // Large web areas aren't useful anchors; let the caller fall back to the mouse.
        guard s.height < 200 else { return nil }
        return flip(CGRect(x: p.x + 8, y: p.y, width: 1, height: s.height))
    }

    /// AX uses top-left origin on the primary display; Cocoa uses bottom-left.
    private static func flip(_ r: CGRect) -> NSRect {
        let primaryHeight = NSScreen.screens.first?.frame.height ?? 0
        return NSRect(x: r.origin.x, y: primaryHeight - r.origin.y - r.height, width: r.width, height: r.height)
    }
}
