// Writes Clawd's mood frames into Resources/Skins/clawd/skin.json (spec §5.9), following the rules of
// the approved mockup (.superpowers/brainstorm/27477-1795877716/content/clawd-moods.html): the idle
// body with its eyes, arms and legs changed, placed on a 20×16 stage with room above for "?", Zzz,
// hats and raised arms.
//   swift tools/skin/make-clawd-frames.swift
// The four hand-drawn body frames (idle, typeA, typeB, sleep) are kept as they are.
import Foundation

let root = URL(fileURLWithPath: CommandLine.arguments.count > 1 ? CommandLine.arguments[1] : FileManager.default.currentDirectoryPath)
let skinURL = root.appendingPathComponent("Resources/Skins/clawd/skin.json")
let existing = try JSONSerialization.jsonObject(with: Data(contentsOf: skinURL)) as! [String: Any]
let bodyFrames = existing["frames"] as! [String: [String]]
let base = bodyFrames["idle"]!.map { Array($0) }

typealias Grid = [[Character]]

// MARK: body edits (body coordinates, 16 × 10)

enum Eye { case open, closed, left, right, happy, worried }
enum Arm { case side, up, leftUp, rightUp, wave, wave2, none }
enum Leg { case stand, tapLeft, tapRight, none }

func eyes(_ g: inout Grid, _ kind: Eye) {
    for y in [2, 3] { for x in [4, 11] { g[y][x] = "o" } }
    switch kind {
    case .open: for x in [4, 11] { g[2][x] = "e"; g[3][x] = "e" }
    case .closed: for x in [4, 11] { g[3][x] = "e" }
    case .left: for x in [3, 10] { g[2][x] = "e"; g[3][x] = "e" }
    case .right: for x in [5, 12] { g[2][x] = "e"; g[3][x] = "e" }
    case .happy: for x in [4, 11] { g[3][x - 1] = "e"; g[2][x] = "e"; g[3][x + 1] = "e" }
    case .worried: for x in [4, 11] { g[2][x] = "e"; g[3][x] = "e"; g[1][x == 4 ? x + 1 : x - 1] = "e" }
    }
}

func arms(_ g: inout Grid, _ pose: Arm) {
    func fill(_ rows: [Int], _ cols: [Int]) { for y in rows { for x in cols { g[y][x] = "o" } } }
    for y in [4, 5] { for x in [0, 1, 14, 15] { g[y][x] = "." } }
    switch pose {
    case .side: fill([4, 5], [0, 1, 14, 15])
    case .up: fill([0, 1], [0, 1, 14, 15])
    case .leftUp: fill([0, 1], [0, 1]); fill([4, 5], [14, 15])
    case .rightUp: fill([0, 1], [14, 15]); fill([4, 5], [0, 1])
    case .wave: fill([2, 3], [14, 15]); fill([4, 5], [0, 1])
    case .wave2: fill([0, 1], [14, 15]); fill([4, 5], [0, 1])
    case .none: break
    }
}

func legs(_ g: inout Grid, _ pose: Leg) {
    for y in [8, 9] { for x in [3, 5, 10, 12] { g[y][x] = "." } }
    switch pose {
    case .stand: for y in [8, 9] { for x in [3, 5, 10, 12] { g[y][x] = "o" } }
    case .tapLeft: for x in [10, 12] { g[8][x] = "o"; g[9][x] = "o" }; for x in [3, 5] { g[8][x] = "o" }
    case .tapRight: for x in [3, 5] { g[8][x] = "o"; g[9][x] = "o" }; for x in [10, 12] { g[8][x] = "o" }
    case .none: break
    }
}

func body(eye: Eye = .open, arm: Arm = .side, leg: Leg = .stand) -> Grid {
    var g = base
    eyes(&g, eye)
    arms(&g, arm)
    legs(&g, leg)
    return g
}

// MARK: stage (20 × 16, body at x 2, y 6)

let stageSize = (width: 20, height: 16)
let bodyOrigin = (x: 2, y: 6)

struct Overlay {
    var x: Int, y: Int, rows: [String]
    /// White and pale glyphs get a dark drop shadow (one pixel down-right) so they show on a white
    /// window behind Clawd too; a full outline looked noisy at this size.
    var shadowed = false
}

let question = ["www", "..w", ".w.", "...", ".w."]
let zed = ["zz", ".z", "zz"]
let spark = ["y.", ".y"], spark2 = [".y.", "yyy", ".y."]
let heart = [".r.r.", "rrrrr", ".rrr.", "..r.."]
let bang = ["r", "r", "r", ".", "r"]
let hats: [(name: String, rows: [String])] = [
    ("nightcap", ["......bb", "....bbbbw", "..bbbbbb.", ".bbbbbbbb.", "wwwwwwwwww"]),
    ("santa", ["......rr", "....rrrrw", "..rrrrrr.", ".rrrrrrrr.", "wwwwwwwwww"]),
]

struct Point: Hashable { var x: Int, y: Int }

func pixels(of overlay: Overlay) -> [Point: Character] {
    var out: [Point: Character] = [:]
    for (j, row) in overlay.rows.enumerated() {
        for (i, c) in row.enumerated() where c != "." {
            let p = Point(x: overlay.x + i, y: overlay.y + j)
            if p.x >= 0, p.x < stageSize.width, p.y >= 0, p.y < stageSize.height { out[p] = c }
        }
    }
    return out
}

/// The stage frame, and the pixels its overlays cover (outline included), to test hats against.
func compose(_ sprite: Grid, _ overlays: [Overlay] = [], dy: Int = 0, hat: [String]? = nil) -> (rows: [String], covered: Set<Point>) {
    var g = Grid(repeating: Array(repeating: ".", count: stageSize.width), count: stageSize.height)
    for (y, row) in sprite.enumerated() {
        for (x, c) in row.enumerated() where c != "." {
            let gx = x + bodyOrigin.x, gy = y + bodyOrigin.y + dy
            if gy >= 0, gy < stageSize.height { g[gy][gx] = c }
        }
    }
    if let hat {
        for (p, c) in pixels(of: Overlay(x: 4, y: 1 + dy, rows: hat)) { g[p.y][p.x] = c }
    }
    var covered = Set<Point>()
    for overlay in overlays {
        let glyph = pixels(of: overlay)
        for (p, c) in glyph { g[p.y][p.x] = c; covered.insert(p) }
        guard overlay.shadowed else { continue }
        for p in glyph.keys {
            let n = Point(x: p.x + 1, y: p.y + 1)
            if n.x < stageSize.width, n.y < stageSize.height, g[n.y][n.x] == "." {
                g[n.y][n.x] = "k"
                covered.insert(n)
            }
        }
    }
    return (g.map { String($0) }, covered)
}

struct StageFrame {
    var name: String
    var sprite: Grid
    var overlays: [Overlay] = []
    var dy = 0
}

let q = { (y: Int) in Overlay(x: 8, y: y, rows: question, shadowed: true) }
let z = { (x: Int, y: Int) in Overlay(x: x, y: y, rows: zed, shadowed: true) }
let sit = body(eye: .closed, leg: .none)

let stageFrames: [StageFrame] = [
    StageFrame(name: "idle", sprite: body()),
    StageFrame(name: "blink", sprite: body(eye: .closed)),
    StageFrame(name: "lookLeft", sprite: body(eye: .left)),
    StageFrame(name: "lookRight", sprite: body(eye: .right)),
    StageFrame(name: "happy", sprite: body(eye: .happy)),
    StageFrame(name: "cheerUp", sprite: body(eye: .happy, arm: .up),
               overlays: [Overlay(x: 0, y: 3, rows: spark2), Overlay(x: 17, y: 2, rows: spark)], dy: -1),
    StageFrame(name: "cheerDown", sprite: body(eye: .happy),
               overlays: [Overlay(x: 1, y: 1, rows: spark), Overlay(x: 17, y: 4, rows: spark2)]),
    StageFrame(name: "waitA", sprite: body(leg: .tapRight), overlays: [q(0)]),
    StageFrame(name: "waitB", sprite: body(leg: .tapLeft), overlays: [q(0)]),
    StageFrame(name: "waitC", sprite: body(leg: .tapRight), overlays: [q(1)]),
    StageFrame(name: "waitD", sprite: body(leg: .tapLeft), overlays: [q(1)]),
    StageFrame(name: "waitLook", sprite: body(eye: .left), overlays: [q(0)]),
    StageFrame(name: "waveRightA", sprite: body(eye: .right, arm: .wave)),
    StageFrame(name: "waveRightB", sprite: body(eye: .right, arm: .wave2)),
    StageFrame(name: "waveLeftA", sprite: body(eye: .left, arm: .wave)),
    StageFrame(name: "waveLeftB", sprite: body(eye: .left, arm: .wave2)),
    StageFrame(name: "dozeA", sprite: sit, overlays: [z(15, 3)], dy: 2),
    StageFrame(name: "dozeB", sprite: sit, overlays: [z(15, 2), z(17, 0)], dy: 2),
    StageFrame(name: "startled", sprite: body(arm: .up), overlays: [Overlay(x: 9, y: 0, rows: bang)], dy: -1),
    StageFrame(name: "danceA", sprite: body(eye: .happy, arm: .leftUp, leg: .tapLeft)),
    StageFrame(name: "danceB", sprite: body(eye: .happy, arm: .rightUp, leg: .tapRight)),
    StageFrame(name: "danceHeart1", sprite: body(eye: .happy, arm: .leftUp, leg: .tapLeft), overlays: [Overlay(x: 8, y: 6, rows: heart)]),
    StageFrame(name: "danceHeart2", sprite: body(eye: .happy, arm: .rightUp, leg: .tapRight), overlays: [Overlay(x: 8, y: 4, rows: heart)]),
    StageFrame(name: "danceHeart3", sprite: body(eye: .happy, arm: .leftUp, leg: .tapLeft), overlays: [Overlay(x: 8, y: 2, rows: heart)]),
    StageFrame(name: "danceEnd", sprite: body(eye: .happy), overlays: [Overlay(x: 8, y: 0, rows: heart)]),
]

var stageOut: [(String, [String])] = []
for frame in stageFrames { stageOut.append((frame.name, compose(frame.sprite, frame.overlays, dy: frame.dy).rows)) }
for hat in hats {
    for frame in stageFrames {
        // Only where nothing on the head would be hidden under the hat.
        let hatPixels = Set(pixels(of: Overlay(x: 4, y: 1 + frame.dy, rows: hat.rows)).keys)
        let plain = compose(frame.sprite, frame.overlays, dy: frame.dy)
        guard hatPixels.isDisjoint(with: plain.covered) else { continue }
        stageOut.append(("\(frame.name)@\(hat.name)", compose(frame.sprite, frame.overlays, dy: frame.dy, hat: hat.rows).rows))
    }
}

let bodyOut: [(String, [String])] = ["idle", "typeA", "typeB", "sleep"].map { ($0, bodyFrames[$0]!) } + [
    ("blink", body(eye: .closed)), ("lookLeft", body(eye: .left)), ("lookRight", body(eye: .right)), ("worried", body(eye: .worried)),
].map { ($0.0, $0.1.map { String($0) }) }

let palette: [(String, String)] = [
    ("o", "#D97757"), ("e", "#1A1A1A"), ("w", "#FFFFFF"), ("k", "#2B2622"),
    ("y", "#FFD84D"), ("r", "#E5484D"), ("b", "#5B7FD6"), ("z", "#E8EEF8"),
]

// Readable JSON: one pixel row per line.
func frameBlock(_ frames: [(String, [String])], indent: String) -> String {
    frames.map { name, rows in
        "\(indent)\"\(name)\": [\n" + rows.map { "\(indent)  \"\($0)\"" }.joined(separator: ",\n") + "\n\(indent)]"
    }.joined(separator: ",\n")
}

let json = """
{
  "name": "clawd",
  "size": [16, 10],
  "palette": {
\(palette.map { "    \"\($0.0)\": \"\($0.1)\"" }.joined(separator: ",\n"))
  },
  "frames": {
\(frameBlock(bodyOut, indent: "    "))
  },
  "stage": {
    "size": [\(stageSize.width), \(stageSize.height)],
    "body": [\(bodyOrigin.x), \(bodyOrigin.y)],
    "frames": {
\(frameBlock(stageOut, indent: "      "))
    }
  }
}

"""
try json.write(to: skinURL, atomically: true, encoding: .utf8)
print("wrote \(skinURL.path): \(bodyOut.count) body frames, \(stageOut.count) stage frames")
