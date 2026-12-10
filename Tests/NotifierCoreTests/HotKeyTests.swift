import Foundation
import Testing
@testable import NotifierCore

@Test func hotKeyChoicesMapToCarbonCodes() {
    // Carbon: space = 49, J = 38; controlKey 0x1000, optionKey 0x0800, cmdKey 0x0100, shiftKey 0x0200.
    #expect(HotKeyChoice.controlOptionSpace.keyCode == 49 && HotKeyChoice.controlOptionSpace.modifiers == 0x1000 | 0x0800)
    #expect(HotKeyChoice.controlOptionJ.keyCode == 38 && HotKeyChoice.controlOptionJ.modifiers == 0x1000 | 0x0800)
    #expect(HotKeyChoice.commandShiftJ.keyCode == 38 && HotKeyChoice.commandShiftJ.modifiers == 0x0100 | 0x0200)
    #expect(HotKeyChoice.off.keyCode == nil)
    #expect(HotKeyChoice.controlOptionSpace.label == "⌃⌥Space")
    #expect(HotKeyChoice.commandShiftJ.label == "⇧⌘J")
}

@Test func hotKeyDefaultsToControlOptionJ() throws {
    // ⌃⌥Space is macOS's default "next input source" shortcut (enabled on the author's Mac), so it can't be the default.
    #expect(AppPreferences().hotKey == .controlOptionJ)
    let p = try JSONDecoder().decode(AppPreferences.self, from: Data(#"{"hotKey":"off"}"#.utf8))
    #expect(p.hotKey == .off)
}

@Test func bubbleFormatSplitsAroundTheName() {
    #expect(BubbleText.parts(format: "%@ 끝났어요!") == ("", " 끝났어요!"))
    #expect(BubbleText.parts(format: "Fertig: %@") == ("Fertig: ", ""))
    #expect(BubbleText.parts(format: "no placeholder") == ("", " no placeholder"))
}

/// A name too wide for the room beside Clawd loses its end ("…"), so the rest of the row ("끝났어요!") still shows.
@Test func aNameTooWideForTheBubbleIsCutToFit() {
    let row: (String) -> CGFloat = { CGFloat(($0.count + 6) * 10) }   // the name plus a 6-character suffix
    #expect(BubbleText.fitted("71-ml-ads · 지금", maxWidth: 400, rowWidth: row) == "71-ml-ads · 지금")
    #expect(BubbleText.fitted("abcdefghij", maxWidth: 120, rowWidth: row) == "abcde…")
    #expect(BubbleText.fitted("abcde fghij", maxWidth: 130, rowWidth: row) == "abcde…")
    #expect(BubbleText.fitted("abcdefghij", maxWidth: 10, rowWidth: row) == "a…")
}
