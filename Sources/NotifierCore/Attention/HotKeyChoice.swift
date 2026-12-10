import CoreGraphics

/// The global shortcut that jumps to the newest session waiting for you (Carbon key codes and
/// modifier masks, so the app can register it without any permission).
public enum HotKeyChoice: String, Codable, Sendable, CaseIterable {
    case controlOptionSpace
    case controlOptionJ
    case commandShiftJ
    case off

    static let control: UInt32 = 0x1000, option: UInt32 = 0x0800, command: UInt32 = 0x0100, shift: UInt32 = 0x0200

    public var keyCode: UInt32? {
        switch self {
        case .controlOptionSpace: return 49
        case .controlOptionJ, .commandShiftJ: return 38
        case .off: return nil
        }
    }

    public var modifiers: UInt32 {
        switch self {
        case .controlOptionSpace, .controlOptionJ: return Self.control | Self.option
        case .commandShiftJ: return Self.command | Self.shift
        case .off: return 0
        }
    }

    public var label: String {
        switch self {
        case .controlOptionSpace: return "⌃⌥Space"
        case .controlOptionJ: return "⌃⌥J"
        case .commandShiftJ: return "⇧⌘J"
        case .off: return ""
        }
    }
}

/// Splits a localized bubble format like "%@ is done!" around the session name, so the name can be
/// styled while each language keeps its own word order.
public enum BubbleText {
    public static func parts(format: String) -> (prefix: String, suffix: String) {
        guard let range = format.range(of: "%@") else { return ("", " " + format) }
        return (String(format[..<range.lowerBound]), String(format[range.upperBound...]))
    }

    /// The name as long as its row still fits `maxWidth`, cut with "…" otherwise (never below one character), so a
    /// long name can't push the bubble past the room beside Clawd. `rowWidth` measures the whole row for a name.
    public static func fitted(_ name: String, maxWidth: CGFloat, rowWidth: (String) -> CGFloat) -> String {
        guard rowWidth(name) > maxWidth, name.count > 1 else { return name }
        var low = 1, high = name.count - 1   // the longest cut that fits is in low...high, or it is 1
        while low < high {
            let mid = (low + high + 1) / 2
            if rowWidth(PromptText.cut(name, to: mid)) <= maxWidth { low = mid } else { high = mid - 1 }
        }
        return PromptText.cut(name, to: low)
    }
}
