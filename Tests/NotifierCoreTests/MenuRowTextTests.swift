import Foundation
import Testing
@testable import NotifierCore

private func tenPerCharacter(_ text: String) -> CGFloat { CGFloat(text.count * 10) }

// 380 tab stop − 12 gap − 18 mark − the state's width is the room for the name.

@Test func menuNameEndsBeforeTheStateColumn() {
    let name = "claude-notification · openscience 프롬프트 및 하…"
    // 250 pt: 25 characters at 10 pt each, the "…" included.
    #expect(MenuRowText.fittedName(name, leading: 18, stateWidth: 100, nameWidth: tenPerCharacter)
        == "claude-notification · op…")
}

@Test func aWiderStateLeavesLessRoomForTheName() {
    let name = "claude-notification · openscience 프롬프트 및 하…"
    #expect(MenuRowText.fittedName(name, leading: 18, stateWidth: 200, nameWidth: tenPerCharacter) == "claude-notific…")
}

@Test func aNameThatFitsIsKept() {
    #expect(MenuRowText.fittedName("jinho · Fix it", leading: 18, stateWidth: 100, nameWidth: tenPerCharacter)
        == "jinho · Fix it")
}
