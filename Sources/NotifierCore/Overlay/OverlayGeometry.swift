import CoreGraphics

/// Where the overlay panel, the menu-bar start point, the landing spot and the bubble go
/// (spec §5.2). Screen coordinates are AppKit's (origin bottom-left); `start`, `landing` and
/// `spriteRect` are panel-local.
public struct OverlayGeometry: Equatable, Sendable {
    /// Landed sprite: 16×10 pixels at 4 pt per pixel.
    public static let landedSize = CGSize(width: 64, height: 40)
    /// From the status item's centre to the 15 pt menu-bar sprite's feet.
    public static let spriteHalfHeightInMenu: CGFloat = 7.5
    /// Landing spot relative to the status item: 40 pt left, feet 90 pt below the menu bar.
    public static let landingOffset = CGPoint(x: -40, y: -90)
    /// Room for five bubble lines plus "+N" (6 × 18 pt rows + padding), with headroom.
    public static let maxBubbleHeight: CGFloat = 160
    static let bubbleGap: CGFloat = 10
    /// Keeps the bubble off the panel's edge.
    static let bubbleMargin: CGFloat = 4
    /// Room for the bubble on each side of Clawd, within the screen. A long name (Settings › Session name length)
    /// needs about 620 pt; 1.0.2 had 520 pt on the left and 80 pt on the right, so a long bubble moved right and
    /// was cut off by the panel's edge.
    static let bubbleRoom: CGFloat = 800

    public let panel: CGRect
    public let start: CGPoint
    public let landing: CGPoint

    public var spriteRect: CGRect {
        CGRect(x: landing.x - Self.landedSize.width / 2, y: landing.y,
               width: Self.landedSize.width, height: Self.landedSize.height)
    }

    public static func compute(screenFrame: CGRect, visibleFrame: CGRect, statusBarThickness: CGFloat, anchor: CGRect?) -> OverlayGeometry {
        var start = CGPoint(x: screenFrame.maxX - 120, y: screenFrame.maxY - 12 - spriteHalfHeightInMenu)
        if let anchor { start = CGPoint(x: anchor.midX, y: anchor.midY - spriteHalfHeightInMenu) }
        let barHeight = max(statusBarThickness, screenFrame.maxY - visibleFrame.maxY)
        let landing = CGPoint(x: start.x + landingOffset.x, y: screenFrame.maxY - barHeight + landingOffset.y)
        // The bubble hangs down from Clawd's top, so the panel extends far enough below to hold the tallest one.
        let bubbleTop = landing.y + landedSize.height + 6
        let minY = min(landing.y - 16, bubbleTop - maxBubbleHeight - 4)
        let minX = max(screenFrame.minX, landing.x - bubbleRoom)
        let maxX = min(screenFrame.maxX, landing.x + bubbleRoom)
        let panel = CGRect(x: minX, y: minY, width: maxX - minX, height: screenFrame.maxY - minY)
        return OverlayGeometry(
            panel: panel,
            start: CGPoint(x: start.x - panel.minX, y: start.y - panel.minY),
            landing: CGPoint(x: landing.x - panel.minX, y: landing.y - panel.minY))
    }

    /// Where Clawd sits in the status item's button: the start of the image, as wide as the sprite, as tall as the
    /// button. The jump starts from here; the whole item would put it right of Clawd when usage shows beside it.
    public static func clawdSlot(inButton bounds: CGRect, imageRect: CGRect, spriteWidth: CGFloat) -> CGRect {
        CGRect(x: imageRect.minX, y: bounds.minY, width: spriteWidth, height: bounds.height)
    }

    /// The widest bubble that fits beside Clawd inside the panel, on whichever side has more room. The bubble cuts
    /// a name that would make it wider (BubbleText.fitted).
    public var maxBubbleWidth: CGFloat {
        let sprite = spriteRect
        let left = sprite.minX - Self.bubbleGap - Self.bubbleMargin
        let right = panel.width - Self.bubbleMargin - sprite.maxX - Self.bubbleGap
        return max(left, right)
    }

    /// Left of Clawd with its top just above Clawd's head; on the right when it only fits there (Clawd near the
    /// screen's left edge). A bubble wider than `maxBubbleWidth` goes on the side with more room.
    public func bubbleOrigin(size: CGSize) -> CGPoint {
        let sprite = spriteRect
        let left = sprite.minX - Self.bubbleGap - size.width
        let right = sprite.maxX + Self.bubbleGap
        let fitsLeft = left >= Self.bubbleMargin
        let fitsRight = right + size.width <= panel.width - Self.bubbleMargin
        let roomierLeft = sprite.minX >= panel.width - sprite.maxX
        let x = fitsLeft || (!fitsRight && roomierLeft) ? left : right
        let y = max(4, sprite.maxY + 6 - size.height)
        return CGPoint(x: x, y: y)
    }
}
