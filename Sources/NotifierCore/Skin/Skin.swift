import Foundation

public enum SkinError: Error, Equatable {
    case missingFrame(String)
    case badFrame(String)
    case badColour(String)
    case badSize
}

/// A character skin: pixel frames as strings, one character per pixel, `.` transparent.
/// All character art lives in `Resources/Skins/<name>/skin.json`, so the character can be
/// replaced by swapping one folder (spec §5.8).
public struct Skin: Decodable, Equatable, Sendable {
    public static let requiredFrames = ["idle", "typeA", "typeB", "sleep"]

    public let size: [Int]
    public let palette: [String: String]
    /// Body frames (`size`): the menu bar draws these.
    public let frames: [String: [String]]
    /// The on-screen Clawd's frames, with room around the body for "?", Zzz, hats and raised arms.
    public let stage: Stage?

    public struct Stage: Decodable, Equatable, Sendable {
        public let size: [Int]
        /// Where the body frame's top-left corner sits in the stage (the body is bottom-centred).
        public let body: [Int]
        public let frames: [String: [String]]
    }

    public var width: Int { size.first ?? 0 }
    public var height: Int { size.count > 1 ? size[1] : 0 }
    public var stageWidth: Int { stage?.size.first ?? width }
    public var stageHeight: Int { stage.map { $0.size.count > 1 ? $0.size[1] : 0 } ?? height }
    public var bodyOrigin: (x: Int, y: Int) {
        guard let body = stage?.body, body.count == 2 else { return (0, 0) }
        return (body[0], body[1])
    }

    public func hasStageFrame(_ name: String) -> Bool { stage?.frames[name] != nil }

    /// An on-screen frame: the stage frame, else the body frame of that name (else `idle`) placed at
    /// the body origin. A skin without stage frames therefore still works on screen.
    public func stageRows(_ name: String) -> [String] {
        if let rows = stage?.frames[name] { return rows }
        let body = frames[name] ?? frames["idle"] ?? []
        let origin = bodyOrigin
        var grid = Array(repeating: Array(repeating: Character("."), count: stageWidth), count: stageHeight)
        for (y, row) in body.enumerated() {
            for (x, character) in row.enumerated() where character != "." {
                let gx = x + origin.x, gy = y + origin.y
                if gy < stageHeight && gx < stageWidth { grid[gy][gx] = character }
            }
        }
        return grid.map { String($0) }
    }

    public static func load(from url: URL) throws -> Skin {
        let skin = try JSONDecoder().decode(Skin.self, from: Data(contentsOf: url))
        try skin.validate()
        return skin
    }

    public func validate() throws {
        guard size.count == 2, width > 0, height > 0 else { throw SkinError.badSize }
        for (key, value) in palette.sorted(by: { $0.key < $1.key }) where Self.rgb(value) == nil || key.count != 1 {
            throw SkinError.badColour(key)
        }
        for name in Self.requiredFrames {
            guard let rows = frames[name] else { throw SkinError.missingFrame(name) }
            let valid = rows.count == height && rows.allSatisfy { row in
                row.count == width && row.allSatisfy { $0 == "." || palette[String($0)] != nil }
            }
            if !valid { throw SkinError.badFrame(name) }
        }
        guard let stage else { return }
        let origin = bodyOrigin
        guard stage.size.count == 2, stageWidth > 0, stageHeight > 0, stage.body.count == 2,
              origin.x >= 0, origin.y >= 0, origin.x + width <= stageWidth, origin.y + height <= stageHeight
        else { throw SkinError.badSize }
        for (name, rows) in stage.frames.sorted(by: { $0.key < $1.key }) {
            let valid = rows.count == stageHeight && rows.allSatisfy { row in
                row.count == stageWidth && row.allSatisfy { $0 == "." || palette[String($0)] != nil }
            }
            if !valid { throw SkinError.badFrame("stage.\(name)") }
        }
    }

    /// Row-major RGBA bytes (`width * height * 4`) for one body frame.
    public func rgba(frame name: String) throws -> [UInt8] {
        guard let rows = frames[name] else { throw SkinError.missingFrame(name) }
        return try rgba(rows: rows, name: name)
    }

    /// Row-major RGBA bytes (`stageWidth * stageHeight * 4`) for one on-screen frame.
    public func rgba(stageFrame name: String) throws -> [UInt8] {
        try rgba(rows: stageRows(name), name: "stage.\(name)")
    }

    private func rgba(rows: [String], name: String) throws -> [UInt8] {
        var bytes: [UInt8] = []
        bytes.reserveCapacity(rows.count * (rows.first?.count ?? 0) * 4)
        for row in rows {
            for character in row {
                if character == "." {
                    bytes += [0, 0, 0, 0]
                } else if let hex = palette[String(character)], let (r, g, b) = Self.rgb(hex) {
                    bytes += [r, g, b, 0xFF]
                } else {
                    throw SkinError.badFrame(name)
                }
            }
        }
        return bytes
    }

    static func rgb(_ hex: String) -> (UInt8, UInt8, UInt8)? {
        guard hex.count == 7, hex.first == "#", let value = UInt32(hex.dropFirst(), radix: 16) else { return nil }
        return (UInt8((value >> 16) & 0xFF), UInt8((value >> 8) & 0xFF), UInt8(value & 0xFF))
    }
}
