import CoreGraphics
import Testing
@testable import NotifierCore

private let screen = CGRect(x: 0, y: 0, width: 2560, height: 1440)
private let visible = CGRect(x: 0, y: 0, width: 2560, height: 1410)
private let anchor = CGRect(x: 1900, y: 1415, width: 30, height: 24)

private func geometry(anchor: CGRect? = anchor) -> OverlayGeometry {
    OverlayGeometry.compute(screenFrame: screen, visibleFrame: visible, statusBarThickness: 24, anchor: anchor)
}

@Test func landsBelowTheMenuBarNextToTheStatusItem() {
    let g = geometry()
    #expect(g.panel.maxY == screen.maxY)
    #expect(g.panel.origin.x + g.start.x == anchor.midX)
    #expect(g.panel.origin.y + g.start.y == anchor.midY - 7.5)
    #expect(g.panel.origin.y + g.landing.y == CGFloat(1410 - 90))
    #expect(g.panel.origin.x + g.landing.x == anchor.midX - CGFloat(40))
    #expect(g.spriteRect.size == OverlayGeometry.landedSize)
}

@Test func tallestBubbleFitsInsideThePanel() {
    // Final review I1: 5 lines + "+N" used to fall below the panel.
    let g = geometry()
    let bubble = CGSize(width: 320, height: OverlayGeometry.maxBubbleHeight)
    let origin = g.bubbleOrigin(size: bubble)
    #expect(origin.y >= 0)
    #expect(origin.y + bubble.height <= g.panel.height)
    #expect(origin.x >= 0 && origin.x + bubble.width <= g.spriteRect.minX)
}

@Test func bubbleMovesRightWhenThereIsNoRoomOnTheLeft() {
    let g = OverlayGeometry.compute(screenFrame: screen, visibleFrame: visible, statusBarThickness: 24,
                                    anchor: CGRect(x: 90, y: 1415, width: 30, height: 24))
    let origin = g.bubbleOrigin(size: CGSize(width: 300, height: 40))
    #expect(origin.x >= g.spriteRect.maxX)
    #expect(origin.x + 300 <= g.panel.width)   // 1.0.2 had 80 pt of panel there: the bubble was cut off
}

private let laptop = CGRect(x: 0, y: 0, width: 1512, height: 982)
private let laptopVisible = CGRect(x: 0, y: 0, width: 1512, height: 945)

private func onLaptop(anchorX: CGFloat) -> OverlayGeometry {
    OverlayGeometry.compute(screenFrame: laptop, visibleFrame: laptopVisible, statusBarThickness: 37,
                            anchor: CGRect(x: anchorX, y: 945, width: 30, height: 37))
}

@Test func aLongNameStaysLeftOfClawdOnALaptop() {
    // 1.0.2: "71-ml-ads · " and 45 Korean characters made a 620 pt bubble, more than the 474 pt left of
    // Clawd, so it moved to the right where only 78 pt of it showed.
    let g = onLaptop(anchorX: 1300)
    let size = CGSize(width: 620, height: 60)
    let origin = g.bubbleOrigin(size: size)
    #expect(origin.x >= 0 && origin.x + size.width <= g.spriteRect.minX)
    #expect(g.maxBubbleWidth >= 700)
}

@Test func theWidestBubbleFitsInsideThePanelBesideClawd() {
    for anchorX: CGFloat in [20, 90, 700, 1300, 1480] {
        let g = onLaptop(anchorX: anchorX)
        let size = CGSize(width: g.maxBubbleWidth, height: 60)
        let origin = g.bubbleOrigin(size: size)
        #expect(origin.x >= 0 && origin.x + size.width <= g.panel.width, "anchor \(anchorX)")
        #expect(origin.x + size.width <= g.spriteRect.minX || origin.x >= g.spriteRect.maxX, "anchor \(anchorX)")
    }
}

@Test func withoutAnAnchorStartsNearTheTopRight() {
    let g = geometry(anchor: nil)
    #expect(g.panel.origin.x + g.start.x == screen.maxX - CGFloat(120))
}

@Test func theJumpStartsFromClawdNotTheMiddleOfTheItem() {
    // Review of the usage figure choice: with "45% · 주 85%" beside Clawd the item is about 90 pt wide, and the jump
    // started from its middle, about 40 pt right of Clawd.
    let button = CGRect(x: 0, y: 0, width: 96, height: 24)
    let image = CGRect(x: 4, y: 4, width: 28, height: 16)   // Clawd's slot plus the gap before the numbers
    let slot = OverlayGeometry.clawdSlot(inButton: button, imageRect: image, spriteWidth: 24)
    #expect(slot.midX == CGFloat(4 + 12))
    #expect(slot.midY == button.midY)
}
