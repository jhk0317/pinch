import CoreGraphics
import Testing
@testable import NotifierCore

// A 14" MacBook Pro at the default scale: 1512×982 points, menu bar 37.
private let visible = CGRect(x: 0, y: 0, width: 1512, height: 945)
private let chrome = CGSize(width: 0, height: 80)   // title bar + toolbar tabs

@Test func contentTallerThanTheScreenIsCappedSoTheWindowFits() {
    // The bug the person hit: every setting in one column ran past the bottom of the screen.
    let size = WindowFit.contentSize(content: CGSize(width: 480, height: 1300), chrome: chrome, visible: visible)
    #expect(size == CGSize(width: 480, height: visible.height - 2 * WindowFit.margin - chrome.height))
}

@Test func contentThatFitsKeepsItsNaturalSize() {
    let size = WindowFit.contentSize(content: CGSize(width: 480, height: 400), chrome: chrome, visible: visible)
    #expect(size == CGSize(width: 480, height: 400))
}

@Test func unboundedContentGetsTheWholeScreenHeight() {
    // SettingsPane asks with an unbounded height to learn its cap.
    let size = WindowFit.contentSize(content: CGSize(width: 480, height: CGFloat.greatestFiniteMagnitude), chrome: chrome, visible: visible)
    #expect(size.height == visible.height - 2 * WindowFit.margin - chrome.height)
}
