import Foundation

/// One rate-limit window as Claude Code reports it to its status line (spec §5.11).
public struct UsageWindow: Codable, Equatable, Sendable {
    public var usedPercentage: Double
    public var resetsAt: Date

    public init(usedPercentage: Double, resetsAt: Date) {
        self.usedPercentage = usedPercentage
        self.resetsAt = resetsAt
    }
}

/// The 5-hour ("session") and 7-day ("weekly") windows from Claude Code's status line input, and
/// when they were seen. Claude Code sends them only to Pro, Max and Ultra subscribers, and only after
/// a session's first response, so either may be missing.
public struct UsageReading: Codable, Equatable, Sendable {
    public var session: UsageWindow?
    public var weekly: UsageWindow?
    public var observedAt: Date

    public init(session: UsageWindow?, weekly: UsageWindow?, observedAt: Date) {
        self.session = session
        self.weekly = weekly
        self.observedAt = observedAt
    }

    /// nil when the input carries no usable window (no subscription, no response yet, other JSON).
    public static func parse(statusLineInput: Data, now: Date) -> UsageReading? {
        guard let root = try? JSONSerialization.jsonObject(with: statusLineInput) as? [String: Any],
              let limits = root["rate_limits"] as? [String: Any]
        else { return nil }
        let session = window(limits["five_hour"]), weekly = window(limits["seven_day"])
        guard session != nil || weekly != nil else { return nil }
        return UsageReading(session: session, weekly: weekly, observedAt: now)
    }

    private static func window(_ value: Any?) -> UsageWindow? {
        guard let object = value as? [String: Any],
              let used = (object["used_percentage"] as? NSNumber)?.doubleValue, used.isFinite,
              let resets = (object["resets_at"] as? NSNumber)?.doubleValue, resets.isFinite
        else { return nil }
        // Clamped, so a strange value can never trap a conversion to Int.
        return UsageWindow(usedPercentage: min(max(used, 0), 1000), resetsAt: Date(timeIntervalSince1970: resets))
    }

    /// This reading (from one session's status line) folded into the saved one; nil when nothing
    /// changed, so the file and its time stay. Several sessions report: within one window usage only
    /// grows, so a session repeating an older number can't lower it; a window this session doesn't
    /// report is kept until it resets.
    public func merged(into saved: UsageReading?, now: Date) -> UsageReading? {
        func merge(_ fresh: UsageWindow?, _ old: UsageWindow?) -> UsageWindow? {
            let old = old.flatMap { $0.resetsAt > now ? $0 : nil }
            guard let fresh else { return old }
            guard let old, abs(fresh.resetsAt.timeIntervalSince(old.resetsAt)) <= UsageMonitor.samePeriodTolerance else { return fresh }
            return UsageWindow(usedPercentage: max(fresh.usedPercentage, old.usedPercentage), resetsAt: fresh.resetsAt)
        }
        let session = merge(self.session, saved?.session), weekly = merge(self.weekly, saved?.weekly)
        if let saved, session == saved.session, weekly == saved.weekly { return nil }
        return UsageReading(session: session, weekly: weekly, observedAt: now)
    }

    /// Without the windows that have reset since: their old numbers no longer mean anything.
    public func current(now: Date) -> UsageReading {
        UsageReading(session: session.flatMap { $0.resetsAt > now ? $0 : nil },
                     weekly: weekly.flatMap { $0.resetsAt > now ? $0 : nil },
                     observedAt: observedAt)
    }

    public func window(_ kind: UsageWindowKind) -> UsageWindow? {
        kind == .session ? session : weekly
    }
}

public enum UsageWindowKind: String, Codable, Sendable, CaseIterable {
    case session, weekly
}

/// How close a window is to its limit: orange from the lowest threshold the user set, red from 95%.
public enum UsageLevel: Int, Comparable, Sendable {
    case normal, warning, critical

    public static let criticalPercentage: Double = 95

    public static func level(_ percentage: Double, thresholds: [Int]) -> UsageLevel {
        if percentage >= criticalPercentage { return .critical }
        if let lowest = thresholds.min(), percentage >= Double(lowest) { return .warning }
        return .normal
    }

    public static func < (lhs: UsageLevel, rhs: UsageLevel) -> Bool { lhs.rawValue < rhs.rawValue }
}

/// What the menu bar shows next to Clawd (user's pick: always, the mockup's B).
public enum UsageMenuBarMode: String, Codable, Sendable, CaseIterable {
    case always, whenWarning, off
}

public enum UsageDisplay {
    /// The session percentage, or the week's ("W 85%") when the week is more urgent or the session
    /// window is missing. nil when there's nothing to show in this mode.
    public static func menuBar(_ reading: UsageReading?, sessionThresholds: [Int], weeklyThresholds: [Int],
                               mode: UsageMenuBarMode, now: Date) -> (weekly: Bool, percent: Int, level: UsageLevel)? {
        guard mode != .off, let reading = reading?.current(now: now) else { return nil }
        let session = reading.session.map { (weekly: false, pct: $0.usedPercentage, level: UsageLevel.level($0.usedPercentage, thresholds: sessionThresholds)) }
        let weekly = reading.weekly.map { (weekly: true, pct: $0.usedPercentage, level: UsageLevel.level($0.usedPercentage, thresholds: weeklyThresholds)) }
        let shown: (weekly: Bool, pct: Double, level: UsageLevel)?
        if let session, let weekly { shown = weekly.level > session.level ? weekly : session } else { shown = session ?? weekly }
        guard let shown, mode == .always || shown.level >= .warning else { return nil }
        return (shown.weekly, Int(shown.pct.rounded(.down)), shown.level)
    }
}

public enum UsageThresholds {
    public static let defaults = [80, 100]

    /// Whole percentages from 1 to 100, each once, in order.
    public static func normalized(_ values: [Int]) -> [Int] {
        Array(Set(values.filter { (1...100).contains($0) })).sorted()
    }
}
