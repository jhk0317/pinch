import AppKit
import NotifierCore

/// Draws the colored dot at the start of a bubble line (spec §5.3, 2026-12-07) and gives the color
/// for the menu's hook warning row (§5.5). Fixed sRGB colors: the bubble is always white.
enum StatusDotImage {
    static let diameter: CGFloat = 7

    static func color(_ dot: StatusDot) -> NSColor {
        switch dot {
        case .good: NSColor(srgbRed: 0x16 / 255, green: 0xA3 / 255, blue: 0x4A / 255, alpha: 1)
        case .waiting: NSColor(srgbRed: 0xD9 / 255, green: 0x77 / 255, blue: 0x06 / 255, alpha: 1)
        case .warning: NSColor(srgbRed: 0xE5 / 255, green: 0x48 / 255, blue: 0x4D / 255, alpha: 1)
        }
    }

    /// The dot, centered on the middle of `font`'s capital letters, then a space in `font`.
    static func prefix(_ dot: StatusDot, font: NSFont) -> NSAttributedString {
        let fill = color(dot)
        let image = NSImage(size: NSSize(width: diameter, height: diameter), flipped: false) { rect in
            fill.setFill()
            NSBezierPath(ovalIn: rect).fill()
            return true
        }
        let mark = NSTextAttachment()
        mark.image = image
        mark.bounds = NSRect(x: 0, y: (font.capHeight - diameter) / 2, width: diameter, height: diameter)
        let text = NSMutableAttributedString(attachment: mark)
        text.append(NSAttributedString(string: " ", attributes: [.font: font]))
        return text
    }
}
