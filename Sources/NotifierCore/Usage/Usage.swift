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

    /// How often a status line repeating the saved numbers moves `observedAt` forward. The status line
    /// runs every few hundred ms while Claude answers; the file needn't be rewritten that often.
    public static let confirmInterval: TimeInterval = 15

    /// This reading (from one session's status line) folded into the saved one; nil when there's
    /// nothing to write. Several sessions report: within one window usage only grows, so a session
    /// repeating an older number can't lower it; a window this session doesn't report is kept until it
    /// resets. `observedAt` is when the numbers were last confirmed: the same numbers again move it
    /// forward (at most every `confirmInterval`), a smaller one from an older session doesn't.
    public func merged(into saved: UsageReading?, now: Date) -> UsageReading? {
        let session = Self.merge(self.session, saved?.session, now: now), weekly = Self.merge(self.weekly, saved?.weekly, now: now)
        if let saved, session == saved.session, weekly == saved.weekly {
            let agrees = [(self.session, saved.session), (self.weekly, saved.weekly)]
                .allSatisfy { fresh, old in fresh == nil || fresh?.usedPercentage == old?.usedPercentage }
            guard agrees, self.session != nil || self.weekly != nil,
                  now.timeIntervalSince(saved.observedAt) >= Self.confirmInterval else { return nil }
        }
        return UsageReading(session: session, weekly: weekly, observedAt: now)
    }

    /// One window: the fresh number, or the larger in the same period; the old one until it resets.
    static func merge(_ fresh: UsageWindow?, _ old: UsageWindow?, now: Date) -> UsageWindow? {
        let old = old.flatMap { $0.resetsAt > now ? $0 : nil }
        guard let fresh else { return old }
        guard let old, abs(fresh.resetsAt.timeIntervalSince(old.resetsAt)) <= UsageMonitor.samePeriodTolerance else { return fresh }
        return UsageWindow(usedPercentage: max(fresh.usedPercentage, old.usedPercentage), resetsAt: fresh.resetsAt)
    }

    /// The picture from Claude Code's two sources (the status line after each response, `/usage` on
    /// demand): the newer one folded over the older, timed by the newer.
    public static func newest(_ a: UsageReading?, _ b: UsageReading?) -> UsageReading? {
        guard let a, let b else { return a ?? b }
        let (older, newer) = a.observedAt <= b.observedAt ? (a, b) : (b, a)
        let now = newer.observedAt
        return UsageReading(session: merge(newer.session, older.session, now: now),
                            weekly: merge(newer.weekly, older.weekly, now: now), observedAt: now)
    }

    /// What `/usage` last fetched, from Claude Code's state file (`~/.claude.json`,
    /// `cachedUsageUtilization`). Not a documented format: nil when it isn't there or doesn't parse.
    /// `utilization` is the rounded number claude.ai shows; reset times are cut to whole seconds.
    public static func parse(claudeState: Data) -> UsageReading? {
        guard let root = try? JSONSerialization.jsonObject(with: claudeState) as? [String: Any],
              let cached = root["cachedUsageUtilization"] as? [String: Any],
              let fetchedMs = (cached["fetchedAtMs"] as? NSNumber)?.doubleValue, fetchedMs.isFinite,
              let windows = cached["utilization"] as? [String: Any]
        else { return nil }
        let session = cachedWindow(windows["five_hour"]), weekly = cachedWindow(windows["seven_day"])
        guard session != nil || weekly != nil else { return nil }
        return UsageReading(session: session, weekly: weekly, observedAt: Date(timeIntervalSince1970: fetchedMs / 1000))
    }

    private static func cachedWindow(_ value: Any?) -> UsageWindow? {
        guard let object = value as? [String: Any], let text = object["resets_at"] as? String,
              let resets = wholeSeconds(iso: text) else { return nil }
        let rounded = (object["utilization"] as? NSNumber)?.doubleValue
        let precise = (object["utilization_precise"] as? NSNumber)?.doubleValue.rounded()
        guard let used = rounded ?? precise, used.isFinite else { return nil }
        return UsageWindow(usedPercentage: min(max(used, 0), 1000), resetsAt: resets)
    }

    /// `2026-12-04T05:20:00.848836+00:00` → 05:20:00 (fraction dropped; any number of digits).
    static func wholeSeconds(iso text: String) -> Date? {
        let trimmed = text.replacingOccurrences(of: #"\.\d+"#, with: "", options: .regularExpression)
        return ISO8601DateFormatter().date(from: trimmed)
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

    /// How long the window lasts: five hours, seven days.
    public var duration: TimeInterval { self == .session ? 5 * 3600 : 7 * 86400 }
}

/// How a window's use compares with its pace (user request 2026-12-04, after Claude-Usage-Tracker):
/// green below 70% of the pace, yellow from 70%, red from the pace itself (the user's pick).
public enum UsagePaceStatus: Int, Comparable, Sendable, CaseIterable {
    case comfortable, near, over

    public static func < (lhs: UsagePaceStatus, rhs: UsagePaceStatus) -> Bool { lhs.rawValue < rhs.rawValue }
}

/// What a window allows by now: the share of it that has passed. Early in a window the numbers
/// jump, so for its first 15% the pace counts as 15%.
public struct UsagePace: Equatable, Sendable {
    public static let nearRatio = 0.70
    public static let earliest = 0.15

    /// How much may be used by now, 0–100 (where the menu's marker sits).
    public var allowance: Double
    /// The share of the window that has passed, 0–1.
    public var elapsed: Double
    public var status: UsagePaceStatus

    /// nil once the window has reset.
    public static func of(_ window: UsageWindow, kind: UsageWindowKind, now: Date) -> UsagePace? {
        let remaining = window.resetsAt.timeIntervalSince(now)
        guard remaining > 0 else { return nil }
        let elapsed = min(max(1 - remaining / kind.duration, 0), 1)
        let allowance = max(elapsed, earliest) * 100
        let ratio = window.usedPercentage / allowance
        let status: UsagePaceStatus = ratio >= 1 ? .over : ratio >= nearRatio ? .near : .comfortable
        return UsagePace(allowance: allowance, elapsed: elapsed, status: status)
    }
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

/// What the menu bar shows next to Clawd (user's pick: always, the mockup's B). `whenWarning`:
/// only while the shown window is yellow or red for its pace.
public enum UsageMenuBarMode: String, Codable, Sendable, CaseIterable {
    case always, whenWarning, off
}

/// Which figure shows next to Clawd (Settings › Usage shown; the maintainer's request, 2026-12-10). `worse` is the
/// rule from before the choice: the session, or the week when it is further along its pace.
public enum UsageMenuBarFigure: String, Codable, Sendable, CaseIterable {
    case session, weekly, worse, both
}

/// One figure next to Clawd: which window, its whole percentage, and its pace's color.
public typealias UsageMenuBarItem = (weekly: Bool, percent: Int, pace: UsagePaceStatus)

public enum UsageDisplay {
    /// The figures to show for the user's choice, the session first. With `whenWarning` only yellow or red figures
    /// show. A window with no reading, or past its reset, doesn't show; only `worse` falls back to the other window.
    public static func menuBarItems(_ reading: UsageReading?, mode: UsageMenuBarMode, figure: UsageMenuBarFigure, now: Date)
        -> [UsageMenuBarItem] {
        if figure == .worse { return menuBar(reading, mode: mode, now: now).map { [$0] } ?? [] }
        guard mode != .off, let reading = reading?.current(now: now) else { return [] }
        let kinds: [UsageWindowKind] = figure == .session ? [.session] : figure == .weekly ? [.weekly] : [.session, .weekly]
        return kinds.compactMap { kind in
            guard let window = reading.window(kind), let pace = UsagePace.of(window, kind: kind, now: now),
                  mode == .always || pace.status >= .near else { return nil }
            return (kind == .weekly, Int(window.usedPercentage.rounded(.down)), pace.status)
        }
    }

    /// The session percentage, or the week's ("W 85%") when the week is further along its pace or the
    /// session window is missing, with the pace's color. nil when there's nothing to show in this mode.
    public static func menuBar(_ reading: UsageReading?, mode: UsageMenuBarMode, now: Date) -> UsageMenuBarItem? {
        guard mode != .off, let reading = reading?.current(now: now) else { return nil }
        func entry(_ window: UsageWindow?, _ kind: UsageWindowKind) -> (weekly: Bool, pct: Double, pace: UsagePaceStatus)? {
            guard let window, let pace = UsagePace.of(window, kind: kind, now: now) else { return nil }
            return (kind == .weekly, window.usedPercentage, pace.status)
        }
        let session = entry(reading.session, .session), weekly = entry(reading.weekly, .weekly)
        let shown: (weekly: Bool, pct: Double, pace: UsagePaceStatus)?
        if let session, let weekly { shown = weekly.pace > session.pace ? weekly : session } else { shown = session ?? weekly }
        guard let shown, mode == .always || shown.pace >= .near else { return nil }
        return (shown.weekly, Int(shown.pct.rounded(.down)), shown.pace)
    }
}

public enum UsageThresholds {
    public static let defaults = [80, 100]

    /// Whole percentages from 1 to 100, each once, in order.
    public static func normalized(_ values: [Int]) -> [Int] {
        Array(Set(values.filter { (1...100).contains($0) })).sorted()
    }
}
