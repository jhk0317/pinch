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

// MARK: stage frames (spec §5.9)

/// Every on-screen frame the moods use.
private let moodStageFrames = [
    "idle", "blink", "lookLeft", "lookRight", "happy", "cheerUp", "cheerDown",
    "waitA", "waitB", "waitC", "waitD", "waitLook", "waveRightA", "waveRightB", "waveLeftA", "waveLeftB",
    "dozeA", "dozeB", "startled", "danceA", "danceB", "danceHeart1", "danceHeart2", "danceHeart3", "danceEnd",
]

@Test func repoSkinHasEveryMoodFrame() throws {
    let s = try Skin.load(from: skinURL)
    #expect(s.stageWidth == 20 && s.stageHeight == 16)
    #expect(s.bodyOrigin.x == 2 && s.bodyOrigin.y == 6)
    for name in moodStageFrames { #expect(s.hasStageFrame(name), "missing stage frame \(name)") }
    for name in ["blink", "lookLeft", "lookRight", "worried"] { #expect(s.frames[name] != nil, "missing body frame \(name)") }
}

@Test func stageIdleIsTheBodyIdleAtTheBodyOrigin() throws {
    let s = try Skin.load(from: skinURL)
    let stage = s.stageRows("idle")
    for (y, row) in s.frames["idle"]!.enumerated() {
        #expect(Array(stage[y + 6])[2 ..< 18] == ArraySlice(Array(row)))
    }
    #expect(stage[0 ..< 6].allSatisfy { $0.allSatisfy { $0 == "." } })
}

private func pixel(_ rows: [String], _ x: Int, _ y: Int) -> Character { Array(rows[y])[x] }

@Test func moodFramesFollowTheMockup() throws {
    let s = try Skin.load(from: skinURL)
    // Happy eyes (^ ^): a caret over each eye column (body x 4 and 11, rows 2-3).
    let happy = s.stageRows("happy")
    #expect(pixel(happy, 2 + 4, 6 + 2) == "e" && pixel(happy, 2 + 3, 6 + 3) == "e" && pixel(happy, 2 + 5, 6 + 3) == "e")
    // Waiting: a white "?" over the head, with a dark drop shadow so it shows on a white window too.
    let wait = s.stageRows("waitA")
    #expect(pixel(wait, 8, 0) == "w" && pixel(wait, 10, 1) == "w" && pixel(wait, 9, 4) == "w")
    #expect(pixel(wait, 11, 1) == "k" && pixel(wait, 10, 5) == "k")
    #expect(pixel(wait, 7, 0) == ".")
    // Dozing sits lower (legs gone, body 2 rows down) with a Z beside it.
    let doze = s.stageRows("dozeA")
    #expect(pixel(doze, 4, 8) == "o")      // body row 0 now at stage row 8
    #expect(pixel(doze, 15, 3) == "z")
    // Arms up while cheering (body rows 0-1, one row higher than usual).
    #expect(pixel(s.stageRows("cheerUp"), 2, 5) == "o")
}

@Test func hatsAreAddedOnlyWhereNothingSitsOnTheHead() throws {
    let s = try Skin.load(from: skinURL)
    for hat in ["nightcap", "santa"] {
        for name in ["idle", "blink", "lookLeft", "lookRight", "happy", "cheerUp", "cheerDown", "dozeA", "dozeB", "danceA", "danceB"] {
            #expect(s.hasStageFrame("\(name)@\(hat)"), "\(name)@\(hat) missing")
        }
        for name in ["waitA", "waitLook", "startled", "danceHeart2", "danceEnd"] {
            #expect(!s.hasStageFrame("\(name)@\(hat)"), "\(name)@\(hat) should not exist: it collides")
        }
    }
    #expect(pixel(s.stageRows("idle@nightcap"), 10, 1) == "b")
    #expect(pixel(s.stageRows("idle@santa"), 10, 1) == "r")
}

@Test func aSkinWithoutStageFramesStillDrawsOnScreen() throws {
    // A future user skin may only have the four body frames.
    let plain = try skin(##"{"size":[2,1],"palette":{"o":"#FFFFFF"},"frames":{"idle":["o."],"typeA":["oo"],"typeB":["oo"],"sleep":[".o"]}}"##)
    #expect(plain.stageWidth == 2 && plain.stageHeight == 1)
    #expect(plain.stageRows("sleep") == [".o"])
    #expect(plain.stageRows("cheerUp") == ["o."])       // unknown on-screen frame → idle
    #expect(!plain.hasStageFrame("cheerUp"))
}

@Test func stageFramesAreValidated() throws {
    let bad = try skin(##"{"size":[1,1],"palette":{"o":"#FFFFFF"},"frames":{"idle":["o"],"typeA":["o"],"typeB":["o"],"sleep":["o"]},"stage":{"size":[2,2],"body":[1,1],"frames":{"happy":["ooo","oo"]}}}"##)
    #expect(throws: SkinError.badFrame("stage.happy")) { try bad.validate() }
    let outside = try skin(##"{"size":[2,2],"palette":{"o":"#FFFFFF"},"frames":{"idle":["oo","oo"],"typeA":["oo","oo"],"typeB":["oo","oo"],"sleep":["oo","oo"]},"stage":{"size":[2,2],"body":[1,1],"frames":{}}}"##)
    #expect(throws: SkinError.badSize) { try outside.validate() }
}
