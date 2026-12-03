import Foundation

/// What the app tells the helper's status line mode, in `<root>/statusline.json` (spec §5.11): the
/// helper can't read the app's preferences, and the labels come in the user's language.
public struct StatusLineConfig: Codable, Equatable, Sendable {
    public var showInTerminal = true
    /// With someone else's status line chained: also print Pinch's line under theirs.
    public var appendToPrevious = false
    public var sessionLabel = "Session"
    public var weeklyLabel = "Weekly"
    /// The lowest threshold of each window, where its number turns orange (nil: never).
    public var sessionWarnAt: Int? = 80
    public var weeklyWarnAt: Int? = 80
    /// The status line Pinch replaced (serialized JSON object), run first and restored on removal.
    public var previous: String?

    public init(previous: String? = nil) {
        self.previous = previous
    }

    public init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        let d = StatusLineConfig()
        showInTerminal = try c.decodeIfPresent(Bool.self, forKey: .showInTerminal) ?? d.showInTerminal
        appendToPrevious = try c.decodeIfPresent(Bool.self, forKey: .appendToPrevious) ?? d.appendToPrevious
        sessionLabel = try c.decodeIfPresent(String.self, forKey: .sessionLabel) ?? d.sessionLabel
        weeklyLabel = try c.decodeIfPresent(String.self, forKey: .weeklyLabel) ?? d.weeklyLabel
        sessionWarnAt = c.contains(.sessionWarnAt) ? try c.decodeIfPresent(Int.self, forKey: .sessionWarnAt) : d.sessionWarnAt
        weeklyWarnAt = c.contains(.weeklyWarnAt) ? try c.decodeIfPresent(Int.self, forKey: .weeklyWarnAt) : d.weeklyWarnAt
        previous = try c.decodeIfPresent(String.self, forKey: .previous)
    }

    /// The shell command of the status line Pinch replaced.
    public var previousCommand: String? {
        guard let previous, let json = try? OrderedJSON.parse(Data(previous.utf8)),
              case let .string(command)? = json["command"], !command.isEmpty
        else { return nil }
        return command
    }

    public static func load(from url: URL) -> StatusLineConfig? {
        guard let data = try? Data(contentsOf: url) else { return nil }
        return try? JSONDecoder().decode(StatusLineConfig.self, from: data)
    }
}

public enum StatusLineText {
    static let dim = "\u{1B}[2m", reset = "\u{1B}[0m", orange = "\u{1B}[33m", red = "\u{1B}[31m"

    /// "Session 42% · Weekly 18%" in dim text, each number past its threshold in color. nil when
    /// no window is current.
    public static func render(_ reading: UsageReading, config: StatusLineConfig, now: Date) -> String? {
        let current = reading.current(now: now)
        var parts: [String] = []
        for (label, window, warnAt) in [(config.sessionLabel, current.session, config.sessionWarnAt),
                                        (config.weeklyLabel, current.weekly, config.weeklyWarnAt)] {
            guard let window else { continue }
            let percent = "\(Int(window.usedPercentage.rounded(.down)))%"
            switch UsageLevel.level(window.usedPercentage, thresholds: warnAt.map { [$0] } ?? []) {
            case .normal: parts.append("\(dim)\(label) \(percent)\(reset)")
            case .warning: parts.append("\(dim)\(label) \(reset)\(orange)\(percent)\(reset)")
            case .critical: parts.append("\(dim)\(label) \(reset)\(red)\(percent)\(reset)")
            }
        }
        return parts.isEmpty ? nil : parts.joined(separator: "\(dim) · \(reset)")
    }

    /// The chained status line's output first; Pinch's line alone, or under it when asked to.
    public static func compose(previous: String?, ours: String?, append: Bool) -> String {
        let theirs = previous.map { $0.hasSuffix("\n") ? String($0.dropLast()) : $0 } ?? ""
        guard let ours else { return theirs }
        if previous == nil || theirs.isEmpty { return ours }
        return append ? theirs + "\n" + ours : theirs
    }
}
