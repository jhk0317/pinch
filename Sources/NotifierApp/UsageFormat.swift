import Foundation
import NotifierCore

/// Words for usage (spec §5.11): reset times, notices, and the menu's rows.
@MainActor
enum UsageFormat {
    /// "1h 20m" until a reset (at least a minute).
    static func duration(until date: Date, now: Date) -> String {
        duration(date.timeIntervalSince(now))
    }

    /// "2d 4h", "1h 20m" (at least a minute).
    static func duration(_ seconds: TimeInterval) -> String {
        let formatter = DateComponentsFormatter()
        formatter.allowedUnits = [.day, .hour, .minute]
        formatter.unitsStyle = .abbreviated
        formatter.maximumUnitCount = 2
        return formatter.string(from: max(60, seconds)) ?? ""
    }

    /// "Mon 09:00" for the weekly reset.
    static func day(_ date: Date) -> String {
        let formatter = DateFormatter()
        formatter.setLocalizedDateFormatFromTemplate("EEEjmm")   // 12- or 24-hour, as the Mac is set
        return formatter.string(from: date)
    }

    /// When a window resets, the way the menu shows it: "in 1h 20m" for the session, "Mon 09:00" for the week.
    static func reset(_ kind: UsageWindowKind, at date: Date, now: Date) -> String {
        kind == .session ? L10n.f("usage.resetsIn", duration(until: date, now: now)) : day(date)
    }

    static func notice(_ notice: UsageNotice, now: Date) -> String {
        let session = notice.kind == .session
        switch notice.event {
        case .limitBack:
            return L10n.t(session ? "usage.notice.sessionBack" : "usage.notice.weeklyBack")
        case let .crossed(threshold, percent):
            let when = notice.resetsAt.map { session ? duration(until: $0, now: now) : day($0) } ?? "?"
            if threshold >= 100 || percent >= 100 {
                return L10n.f(session ? "usage.notice.sessionLimit" : "usage.notice.weeklyLimit", when)
            }
            return L10n.f(session ? "usage.notice.session" : "usage.notice.weekly", percent, when)
        }
    }
}
