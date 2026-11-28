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
    public let frames: [String: [String]]

    public var width: Int { size.first ?? 0 }
    public var height: Int { size.count > 1 ? size[1] : 0 }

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
    }

    /// Row-major RGBA bytes (`width * height * 4`) for one frame.
    public func rgba(frame name: String) throws -> [UInt8] {
        guard let rows = frames[name] else { throw SkinError.missingFrame(name) }
        var bytes: [UInt8] = []
        bytes.reserveCapacity(width * height * 4)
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
