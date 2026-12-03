import NotifierCore
import SwiftUI

/// The top of the menu (spec §5.11, the mockup's option 1): one row per window with a bar, the
/// percentage and when it resets, then how old the numbers are.
struct UsageMenuView: View {
    let reading: UsageReading
    let sessionThresholds: [Int]
    let weeklyThresholds: [Int]
    let now: Date

    static let width: CGFloat = 400

    var body: some View {
        VStack(alignment: .leading, spacing: 4) {
            row(.session, reading.session, thresholds: sessionThresholds)
            row(.weekly, reading.weekly, thresholds: weeklyThresholds)
            Text(L10n.f("usage.from", Self.ago(reading.observedAt, now: now)))
                .font(.system(size: 11))
                .foregroundStyle(.secondary)
                .padding(.top, 1)
        }
        .padding(.leading, 22)
        .padding(.trailing, 14)
        .padding(.vertical, 5)
        .frame(width: Self.width, alignment: .leading)
    }

    @ViewBuilder
    private func row(_ kind: UsageWindowKind, _ window: UsageWindow?, thresholds: [Int]) -> some View {
        let current = window.flatMap { $0.resetsAt > now ? $0 : nil }
        let level = current.map { UsageLevel.level($0.usedPercentage, thresholds: thresholds) } ?? .normal
        HStack(spacing: 10) {
            Text(L10n.t(kind == .session ? "usage.session" : "usage.weekly"))
                .frame(width: 62, alignment: .leading)
            GeometryReader { proxy in
                ZStack(alignment: .leading) {
                    Capsule().fill(Color.primary.opacity(0.13))
                    Capsule().fill(Self.color(level))
                        .frame(width: proxy.size.width * min(1, (current?.usedPercentage ?? 0) / 100))
                }
            }
            .frame(height: 6)
            Text(current.map { "\(Int($0.usedPercentage.rounded(.down)))%" } ?? "—")
                .font(.system(size: 13, weight: .semibold).monospacedDigit())
                .foregroundStyle(level == .normal ? Color.primary : Self.color(level))
                .frame(width: 42, alignment: .trailing)
            Text(resetText(kind, window))
                .font(.system(size: 11.5))
                .foregroundStyle(.secondary)
                .frame(width: 86, alignment: .trailing)
        }
        .frame(height: 20)
        .accessibilityElement(children: .ignore)
        .accessibilityLabel(L10n.t(kind == .session ? "usage.session" : "usage.weekly"))
        .accessibilityValue([current.map { "\(Int($0.usedPercentage.rounded(.down)))%" } ?? "—", resetText(kind, window)]
            .filter { !$0.isEmpty }.joined(separator: ", "))
    }

    private func resetText(_ kind: UsageWindowKind, _ window: UsageWindow?) -> String {
        guard let window else { return "" }
        guard window.resetsAt > now else { return L10n.t("usage.wasReset") }
        return UsageFormat.reset(kind, at: window.resetsAt, now: now)
    }

    static func color(_ level: UsageLevel) -> Color {
        switch level {
        case .normal: Color(nsColor: .controlAccentColor)
        case .warning: Color(nsColor: .systemOrange)
        case .critical: Color(nsColor: .systemRed)
        }
    }

    static func ago(_ date: Date, now: Date) -> String {
        if now.timeIntervalSince(date) < 60 { return L10n.t("elapsed.now") }
        let formatter = RelativeDateTimeFormatter()
        formatter.unitsStyle = .short
        return formatter.localizedString(for: date, relativeTo: now)
    }
}
