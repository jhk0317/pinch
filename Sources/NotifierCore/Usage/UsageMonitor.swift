import Foundation

/// Something about usage worth a short jump (spec §5.11): a threshold the user set was crossed,
/// or a window that had hit its limit has reset.
public struct UsageNotice: Equatable, Sendable {
    public enum Event: Equatable, Sendable {
        /// `threshold` is the highest one crossed; `percent` is the usage that crossed it.
        case crossed(threshold: Int, percent: Int)
        case limitBack
    }

    public var kind: UsageWindowKind
    public var event: Event
    public var resetsAt: Date?

    public init(kind: UsageWindowKind, event: Event, resetsAt: Date?) {
        self.kind = kind
        self.event = event
        self.resetsAt = resetsAt
    }
}

/// Decides when usage alerts: each threshold once per window period, only the highest when several
/// are crossed at once, and "the limit is back" once after a window that hit 100% resets. Saved with
/// the app's state, so a relaunch doesn't alert the same threshold again.
public struct UsageMonitor: Codable, Equatable, Sendable {
    /// A reset time within this of the known one is the same window (Claude Code's value can wobble
    /// by seconds); further off either way, it is a new window.
    public static let samePeriodTolerance: TimeInterval = 120
    /// "The limit is back" only makes sense soon after it happened (not when Pinch starts days later).
    public static let liftNoticeWindow: TimeInterval = 30 * 60

    struct Period: Codable, Equatable, Sendable {
        var endsAt: Date
        var notified: Int?
        var reachedLimit = false
    }

    var session: Period?
    var weekly: Period?

    public init() {}

    private subscript(kind: UsageWindowKind) -> Period? {
        get { kind == .session ? session : weekly }
        set { if kind == .session { session = newValue } else { weekly = newValue } }
    }

    public mutating func observe(_ reading: UsageReading, session sessionThresholds: [Int], weekly weeklyThresholds: [Int]) -> [UsageNotice] {
        var notices: [UsageNotice] = []
        for kind in UsageWindowKind.allCases {
            guard let window = reading.window(kind), window.resetsAt > reading.observedAt else { continue }
            var period = self[kind] ?? Period(endsAt: window.resetsAt)
            if abs(window.resetsAt.timeIntervalSince(period.endsAt)) > Self.samePeriodTolerance {
                period = Period(endsAt: window.resetsAt)
            }
            period.endsAt = window.resetsAt
            let thresholds = kind == .session ? sessionThresholds : weeklyThresholds
            if let crossed = thresholds.filter({ window.usedPercentage >= Double($0) }).max(), crossed > (period.notified ?? 0) {
                period.notified = crossed
                let percent = Int(window.usedPercentage.rounded(.down))
                notices.append(UsageNotice(kind: kind, event: .crossed(threshold: crossed, percent: percent), resetsAt: window.resetsAt))
            }
            if window.usedPercentage >= 100 { period.reachedLimit = true }
            self[kind] = period
        }
        return notices
    }

    /// Called every tick: a window that hit its limit has reset once its time passes, with no new reading.
    public mutating func tick(now: Date, limitBack: Bool) -> [UsageNotice] {
        var notices: [UsageNotice] = []
        for kind in UsageWindowKind.allCases {
            guard var period = self[kind], period.reachedLimit, period.endsAt <= now else { continue }
            period.reachedLimit = false
            self[kind] = period
            if limitBack, now.timeIntervalSince(period.endsAt) < Self.liftNoticeWindow {
                notices.append(UsageNotice(kind: kind, event: .limitBack, resetsAt: nil))
            }
        }
        return notices
    }

    /// Like session alerts: one jump for all of them with the waiting tone (the done tone when it is
    /// only good news), only the sound while jumps are held back, no sound while muted.
    public static func commands(for notices: [UsageNotice], prefs: AppPreferences, now: Date, sharing: Bool) -> [PresentationCommand] {
        guard !notices.isEmpty else { return [] }
        let tone: AlertKind = notices.allSatisfy { $0.event == .limitBack } ? .done : .waiting
        let sound = prefs.soundEnabled && !prefs.mutesSound(at: now, sharing: sharing) ? tone : nil
        if prefs.stopsJump(at: now, sharing: sharing) { return sound.map { [.sound($0)] } ?? [] }
        return [.notice(notices, sound: sound)]
    }
}
