import Foundation
import Testing
@testable import NotifierCore

private let skinURL = URL(fileURLWithPath: #filePath)
    .deletingLastPathComponent().deletingLastPathComponent().deletingLastPathComponent()
    .appendingPathComponent("Resources/Skins/clawd/skin.json")

private func skin(_ json: String) throws -> Skin {
    try JSONDecoder().decode(Skin.self, from: Data(json.utf8))
}

@Test func repoSkinLoadsAndValidates() throws {
    let s = try Skin.load(from: skinURL)
    #expect(s.width == 16 && s.height == 10)
    for frame in Skin.requiredFrames { #expect(s.frames[frame] != nil) }
}

@Test func rgbaMapsPaletteAndTransparency() throws {
    let s = try Skin.load(from: skinURL)
    let px = try s.rgba(frame: "idle")
    #expect(px.count == 16 * 10 * 4)
    func at(_ x: Int, _ y: Int) -> [UInt8] { Array(px[(y * 16 + x) * 4 ..< (y * 16 + x) * 4 + 4]) }
    #expect(at(0, 0) == [0, 0, 0, 0])
    #expect(at(2, 0) == [0xD9, 0x77, 0x57, 0xFF])
    #expect(at(4, 2) == [0x1A, 0x1A, 0x1A, 0xFF])
    #expect(at(0, 4) == [0xD9, 0x77, 0x57, 0xFF])
}

@Test func rejectsWrongRowLength() throws {
    let bad = try skin(##"{"size":[2,1],"palette":{"o":"#FFFFFF"},"frames":{"idle":["ooo"],"typeA":["oo"],"typeB":["oo"],"sleep":["oo"]}}"##)
    #expect(throws: SkinError.badFrame("idle")) { try bad.validate() }
}

@Test func rejectsMissingFrameUnknownColourAndBadHex() throws {
    let missing = try skin(##"{"size":[1,1],"palette":{"o":"#FFFFFF"},"frames":{"idle":["o"]}}"##)
    #expect(throws: SkinError.missingFrame("typeA")) { try missing.validate() }
    let unknown = try skin(##"{"size":[1,1],"palette":{"o":"#FFFFFF"},"frames":{"idle":["x"],"typeA":["o"],"typeB":["o"],"sleep":["o"]}}"##)
    #expect(throws: SkinError.badFrame("idle")) { try unknown.validate() }
    let hex = try skin(##"{"size":[1,1],"palette":{"o":"white"},"frames":{"idle":["o"],"typeA":["o"],"typeB":["o"],"sleep":["o"]}}"##)
    #expect(throws: SkinError.badColour("o")) { try hex.validate() }
}
