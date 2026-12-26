// Writes Codex's character, a blue cloud-headed robot with a terminal for a face, into
// Resources/Skins/codex/skin.json (docs/superpowers/specs/2026-12-27-codex-support-design.md).
//   swift tools/skin/make-codex-frames.swift
import Foundation

let root = URL(fileURLWithPath: CommandLine.arguments.count > 1 ? CommandLine.arguments[1] : FileManager.default.currentDirectoryPath)
typealias Grid = [[Character]]

// MARK: body (16 × 16). b body, h light from above, s shade, d screen, c screen text, w belly text

let base: Grid = [
    "....hhhh.hhh....",
    "...hhhhhhhhhh...",
    ".hhhbbbbbbbbhhh.",
    "hhbbbbbbbbbbbbhh",
    "hbbddddddddddbbb",
    "bbbddddddddddbbb",
    "bbbddddddddddbbb",
    "sbbddddddddddbbs",
    ".bbddddddddddbb.",
    ".bbbbbbbbbbbbbb.",
    "..ssssssssssss..",
    ".bb.bbwbbbbb.bb.",
    ".bb.bbbwbwwb.bb.",
    ".ss.bbwbbbbb.ss.",
    "....sbb..bbs....",
    ".....ss..ss.....",
].map { Array($0) }

/// What the face's terminal says.
enum Face { case prompt, closed, left, right, happy, surprised, distressed, typing1, typing2 }
enum Hands { case side, typeLeft, typeRight }
enum Leg { case stand, tapLeft, tapRight, none }

func body(_ face: Face = .prompt, hands: Hands = .side, leg: Leg = .stand) -> Grid {
    var g = base
    func put(_ points: [(x: Int, y: Int)], dx: Int = 0) { for p in points { g[p.y][p.x + dx] = "c" } }
    let angle = [(x: 4, y: 5), (x: 5, y: 6), (x: 4, y: 7)]
    let cursor = [(x: 8, y: 7), (x: 9, y: 7), (x: 10, y: 7)]
    switch face {
    case .prompt: put(angle); put(cursor)
    case .left: put(angle, dx: -1); put(cursor, dx: -1)
    case .right: put(angle, dx: 1); put(cursor, dx: 1)
    case .closed: put([(4, 7), (5, 7)]); put(cursor)
    case .happy: put([(4, 6), (5, 5), (6, 6), (9, 6), (10, 5), (11, 6)])
    case .surprised: for x in [4, 5, 10, 11] { put([(x, 5), (x, 6)]) }
    case .distressed: put(angle); put([(11, 5), (10, 6), (11, 7)])
    case .typing1: put(angle); put([(7, 7), (8, 7)])
    case .typing2: put(angle); put([(7, 6), (8, 6), (10, 7), (11, 7)])
    }
    // A hand on the keys sits a pixel higher.
    let lifted: [Int] = switch hands { case .side: []; case .typeLeft: [1, 2]; case .typeRight: [13, 14] }
    for x in lifted { g[13][x] = "."; g[12][x] = "s" }
    if leg != .stand {
        for x in 0 ..< 16 where leg == .none || (leg == .tapLeft) == (x < 8) { g[15][x] = "." }
    }
    if leg == .none { g[14] = Array(repeating: ".", count: 16) }
    return g
}

// MARK: stage (20 × 22, body at x 2, y 6), as Clawd's (make-clawd-frames.swift)

let stageSize = (width: 20, height: 22)
let bodyOrigin = (x: 2, y: 6)

struct Overlay {
    var x: Int, y: Int, rows: [String]
    /// White and pale glyphs get a dark drop shadow, so they show on a white window too.
    var shadowed = false
}

let question = ["www", "..w", ".w.", "...", ".w."]
let zed = ["zz", ".z", "zz"]
let spark = ["y.", ".y"], spark2 = [".y.", "yyy", ".y."]
let heart = [".r.r.", "rrrrr", ".rrr.", "..r.."]
let bang = ["r", "r", "r", ".", "r"]
/// Pulled down over the round top of the head. The nightcap is lilac: Clawd's blue one would melt into the head.
let hatOrigin = (x: 5, y: 2)
let hats: [(name: String, rows: [String])] = [
    ("nightcap", ["......nn", "....nnnnw", "..nnnnnn.", ".nnnnnnnn.", "wwwwwwwwww"]),
    ("santa", ["......rr", "....rrrrw", "..rrrrrr.", ".rrrrrrrr.", "wwwwwwwwww"]),
]

/// A raised arm goes around the outside of the head, which is as wide as the body with its arms.
enum Arm { case side, up, out }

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

struct StageFrame {
    var name: String
    var sprite: Grid
    var left = Arm.side, right = Arm.side
    var overlays: [Overlay] = []
    var dy = 0

    /// The frame, and the pixels its overlays cover, to test hats against.
    func compose(hat: [String]? = nil) -> (rows: [String], covered: Set<Point>) {
        var g = Grid(repeating: Array(repeating: ".", count: stageSize.width), count: stageSize.height)
        func set(_ x: Int, _ y: Int, _ c: Character) {
            let gx = x + bodyOrigin.x, gy = y + bodyOrigin.y + dy
            if gx >= 0, gx < stageSize.width, gy >= 0, gy < stageSize.height { g[gy][gx] = c }
        }
        for (y, row) in sprite.enumerated() { for (x, c) in row.enumerated() where c != "." { set(x, y, c) } }
        for (arm, x) in [(left, { (i: Int) in i }), (right, { (i: Int) in 15 - i })] where arm != .side {
            for y in 11 ... 13 { for i in [1, 2] { set(x(i), y, ".") } }
            let shape: [(Int, Int, Character)] = arm == .up
                ? [(1, 11, "s"), (2, 11, "b"), (0, 10, "b"), (1, 10, "b"), (-1, 9, "b"), (0, 9, "b"), (-2, 8, "b"), (-1, 8, "b"), (-2, 7, "h"), (-2, 6, "h")]
                : [(1, 12, "s"), (2, 12, "s"), (1, 11, "b"), (2, 11, "b"), (0, 11, "b"), (0, 12, "s"), (-1, 11, "b"), (-1, 10, "h"), (-2, 10, "h")]
            for (i, y, c) in shape { set(x(i), y, c) }
        }
        if let hat {
            for (p, c) in pixels(of: Overlay(x: hatOrigin.x, y: hatOrigin.y + dy, rows: hat)) { g[p.y][p.x] = c }
        }
        var covered = Set<Point>()
        for overlay in overlays {
            let glyph = pixels(of: overlay)
            for (p, c) in glyph { g[p.y][p.x] = c; covered.insert(p) }
            guard overlay.shadowed else { continue }
            for p in glyph.keys {
                let n = Point(x: p.x + 1, y: p.y + 1)
                if n.x < stageSize.width, n.y < stageSize.height, g[n.y][n.x] == "." { g[n.y][n.x] = "k"; covered.insert(n) }
            }
        }
        return (g.map { String($0) }, covered)
    }
}

let q = { (y: Int) in Overlay(x: 8, y: y, rows: question, shadowed: true) }
let z = { (x: Int, y: Int) in Overlay(x: x, y: y, rows: zed, shadowed: true) }
let love = { (y: Int) in Overlay(x: 8, y: y, rows: heart) }
let sit = body(.closed, leg: .none)
let danceA = body(.happy, leg: .tapLeft), danceB = body(.happy, leg: .tapRight)

let stageFrames: [StageFrame] = [
    StageFrame(name: "idle", sprite: body()),
    StageFrame(name: "blink", sprite: body(.closed)),
    StageFrame(name: "lookLeft", sprite: body(.left)),
    StageFrame(name: "lookRight", sprite: body(.right)),
    StageFrame(name: "happy", sprite: body(.happy)),
    StageFrame(name: "cheerUp", sprite: body(.happy), left: .up, right: .up,
               overlays: [Overlay(x: 0, y: 3, rows: spark2), Overlay(x: 17, y: 2, rows: spark)], dy: -1),
    StageFrame(name: "cheerDown", sprite: body(.happy),
               overlays: [Overlay(x: 1, y: 1, rows: spark), Overlay(x: 17, y: 4, rows: spark2)]),
    StageFrame(name: "waitA", sprite: body(leg: .tapRight), overlays: [q(0)]),
    StageFrame(name: "waitB", sprite: body(leg: .tapLeft), overlays: [q(0)]),
    StageFrame(name: "waitC", sprite: body(leg: .tapRight), overlays: [q(1)]),
    StageFrame(name: "waitD", sprite: body(leg: .tapLeft), overlays: [q(1)]),
    StageFrame(name: "waitLook", sprite: body(.left), overlays: [q(0)]),
    StageFrame(name: "waveRightA", sprite: body(.right), right: .out),
    StageFrame(name: "waveRightB", sprite: body(.right), right: .up),
    StageFrame(name: "waveLeftA", sprite: body(.left), right: .out),
    StageFrame(name: "waveLeftB", sprite: body(.left), right: .up),
    StageFrame(name: "dozeA", sprite: sit, overlays: [z(15, 3)], dy: 2),
    StageFrame(name: "dozeB", sprite: sit, overlays: [z(15, 2), z(17, 0)], dy: 2),
    StageFrame(name: "startled", sprite: body(.surprised), left: .up, right: .up, overlays: [Overlay(x: 9, y: 0, rows: bang)], dy: -1),
    StageFrame(name: "danceA", sprite: danceA, left: .up),
    StageFrame(name: "danceB", sprite: danceB, right: .up),
    StageFrame(name: "danceHeart1", sprite: danceA, left: .up, overlays: [love(6)]),
    StageFrame(name: "danceHeart2", sprite: danceB, right: .up, overlays: [love(4)]),
    StageFrame(name: "danceHeart3", sprite: danceA, left: .up, overlays: [love(2)]),
    StageFrame(name: "danceEnd", sprite: body(.happy), overlays: [love(0)]),
]

var stageOut: [(String, [String])] = stageFrames.map { ($0.name, $0.compose().rows) }
for hat in hats {
    for frame in stageFrames {
        // Only where nothing on the head would be hidden under the hat.
        let hatPixels = Set(pixels(of: Overlay(x: hatOrigin.x, y: hatOrigin.y + frame.dy, rows: hat.rows)).keys)
        guard hatPixels.isDisjoint(with: frame.compose().covered) else { continue }
        stageOut.append(("\(frame.name)@\(hat.name)", frame.compose(hat: hat.rows).rows))
    }
}

let bodyOut: [(String, [String])] = [
    ("idle", body()), ("typeA", body(.typing1, hands: .typeLeft)), ("typeB", body(.typing2, hands: .typeRight)),
    ("sleep", body(.closed)), ("blink", body(.closed)), ("lookLeft", body(.left)), ("lookRight", body(.right)),
    ("worried", body(.distressed)),
].map { ($0.0, $0.1.map { String($0) }) }

let palette: [(String, String)] = [
    ("b", "#5B74EE"), ("h", "#7C97F7"), ("s", "#4356C8"), ("d", "#232A5E"), ("c", "#8FE9F5"), ("w", "#FFFFFF"),
    ("k", "#2B2622"), ("y", "#FFD84D"), ("r", "#E5484D"), ("n", "#B79CF2"), ("z", "#E8EEF8"),
]

// Readable JSON: one pixel row per line.
func frameBlock(_ frames: [(String, [String])], indent: String) -> String {
    frames.map { name, rows in
        "\(indent)\"\(name)\": [\n" + rows.map { "\(indent)  \"\($0)\"" }.joined(separator: ",\n") + "\n\(indent)]"
    }.joined(separator: ",\n")
}

let json = """
{
  "name": "codex",
  "size": [16, 16],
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
try json.write(to: root.appendingPathComponent("Resources/Skins/codex/skin.json"), atomically: true, encoding: .utf8)
print("wrote \(bodyOut.count) body frames, \(stageOut.count) stage frames")
