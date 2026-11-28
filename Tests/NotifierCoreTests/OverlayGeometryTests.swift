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
}

@Test func withoutAnAnchorStartsNearTheTopRight() {
    let g = geometry(anchor: nil)
    #expect(g.panel.origin.x + g.start.x == screen.maxX - CGFloat(120))
}
