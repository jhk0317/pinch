import AppKit
import NotifierCore

/// Draws the mark at the left of a session row (spec §5.5, 2026-12-07). Every mark is the same size,
/// blank ones included, so the session names start at the same x. Colors resolve when the image is
/// drawn, so the mark follows the menu's light or dark appearance.
enum SessionMarkerImage {
    static let size = NSSize(width: 18, height: 12)

    /// Clawd orange, the skin's body color.
    private static let orange = NSColor(srgbRed: 217 / 255, green: 119 / 255, blue: 87 / 255, alpha: 1)
    private static let dotSize = 3.5
    private static let dotPitch = 6.0      // 3.5 pt dot + 2.5 pt gap
    private static let restingY = 3.0

    /// One 7 pt dot where the orange "waiting on you" dot goes: also the hook warning row's red dot
    /// (§5.5), so its text starts where session names start.
    static func dot(_ color: NSColor) -> NSImage {
        NSImage(size: size, flipped: false) { _ in
            color.setFill()
            NSBezierPath(ovalIn: NSRect(x: 2, y: (size.height - 7) / 2, width: 7, height: 7)).fill()
            return true
        }
    }

    /// `lifts`: how high each working dot is, left first (`TypingDots.lifts`).
    static func image(_ marker: SessionMarker, lifts: [Double]) -> NSImage {
        if marker == .waitingOnYou { return dot(orange) }
        return NSImage(size: size, flipped: false) { _ in
            switch marker {
            case .waitingOnYou:
                break
            case .working:
                NSColor.secondaryLabelColor.setFill()
                for (index, lift) in lifts.prefix(3).enumerated() {
                    let x = 1 + Double(index) * dotPitch
                    NSBezierPath(ovalIn: NSRect(x: x, y: restingY + lift, width: dotSize, height: dotSize)).fill()
                }
            case .none:
                break
            }
            return true
        }
    }
}
