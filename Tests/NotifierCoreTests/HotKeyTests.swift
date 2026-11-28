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
