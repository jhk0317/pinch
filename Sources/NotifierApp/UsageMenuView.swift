import NotifierCore
import SwiftUI

/// Why the last `/usage` refresh didn't work (shown under the bars until one works).
enum UsageRefreshProblem: Equatable {
    case failed, notFound, stopped
}

/// What the usage section of the menu shows. The app updates it, so an open menu follows along
/// (a refresh takes a few seconds).
@MainActor @Observable
final class UsageMenuState {
    var reading: UsageReading?
    var refreshing = false
    var problem: UsageRefreshProblem?
    var sessionThresholds = UsageThresholds.defaults
    var weeklyThresholds = UsageThresholds.defaults
}

/// The top of the menu (spec §5.11, the mockup's option 1): one row per window with a bar, the
/// percentage and when it resets, then when Claude Code last confirmed the numbers and a refresh button.
struct UsageMenuView: View {
    let state: UsageMenuState
    let refresh: () -> Void

    static let width: CGFloat = 400

    var body: some View {
        TimelineView(.periodic(from: .now, by: 15)) { context in
            if let reading = state.reading {
                content(reading, now: context.date)
            }
        }
        .padding(.leading, 22)
        .padding(.trailing, 14)
        .padding(.vertical, 5)
        .frame(width: Self.width, alignment: .leading)
    }

    private func content(_ reading: UsageReading, now: Date) -> some View {
        VStack(alignment: .leading, spacing: 4) {
            row(.session, reading.session, thresholds: state.sessionThresholds, now: now)
            row(.weekly, reading.weekly, thresholds: state.weeklyThresholds, now: now)
            // One line, so the item's height never changes while the menu is open.
            HStack(spacing: 6) {
                Text(L10n.f("usage.from", Self.ago(reading.observedAt, now: now)))
                if let problem = state.problem, !state.refreshing {
                    Text(L10n.t(Self.key(problem)))
                        .foregroundStyle(Color(nsColor: .systemOrange))
                        .help(L10n.t(Self.key(problem) + ".help"))
                }
                Spacer(minLength: 8)
                if state.refreshing {
                    ProgressView().controlSize(.mini)
                    Text(L10n.t("usage.refreshing"))
                } else {
                    Button(action: refresh) {
                        Label(L10n.t("usage.refresh"), systemImage: "arrow.clockwise")
                    }
                    .buttonStyle(.borderless)
                    .help(L10n.t("usage.refreshHelp"))
                }
            }
            .font(.system(size: 11))
            .foregroundStyle(.secondary)
            .lineLimit(1)
            .frame(height: 16)
            .padding(.top, 1)
        }
    }

    static func key(_ problem: UsageRefreshProblem) -> String {
        switch problem {
        case .failed: "usage.problem.failed"
        case .notFound: "usage.problem.notFound"
        case .stopped: "usage.problem.stopped"
        }
    }

    @ViewBuilder
    private func row(_ kind: UsageWindowKind, _ window: UsageWindow?, thresholds: [Int], now: Date) -> some View {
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
            Text(resetText(kind, window, now: now))
                .font(.system(size: 11.5))
                .foregroundStyle(.secondary)
                .frame(width: 86, alignment: .trailing)
        }
        .frame(height: 20)
        .accessibilityElement(children: .ignore)
        .accessibilityLabel(L10n.t(kind == .session ? "usage.session" : "usage.weekly"))
        .accessibilityValue([current.map { "\(Int($0.usedPercentage.rounded(.down)))%" } ?? "—", resetText(kind, window, now: now)]
            .filter { !$0.isEmpty }.joined(separator: ", "))
    }

    private func resetText(_ kind: UsageWindowKind, _ window: UsageWindow?, now: Date) -> String {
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
