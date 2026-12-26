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
}

/// A tool's name above its bars, with a link to its usage page (Settings › Usage has it for the keyboard).
struct UsageMenuHeader: View {
    let agent: Agent
    let details: (() -> Void)?

    var body: some View {
        HStack {
            Text(L10n.name(agent)).fontWeight(.semibold)
            Spacer()
            if let details {
                Button(action: details) { Label(L10n.t("usage.details"), systemImage: "arrow.up.forward") }
                    .buttonStyle(.borderless)
                    .help(L10n.t("menu.usageDetails", agent))
                    .accessibilityLabel(L10n.t("menu.usageDetails", agent))
            }
        }
        .font(.system(size: 11))
        .foregroundStyle(.secondary)
        .padding(.leading, 22)
        .padding(.trailing, 14)
        .padding(.top, 5)
        .frame(width: UsageMenuView.width)
    }
}

/// The top of the menu (spec §5.11, the mockup's option 1): one row per window with a bar, the
/// percentage and when it resets, then when Claude Code last confirmed the numbers and a refresh button.
struct UsageMenuView: View {
    let state: UsageMenuState
    var agent = Agent.claude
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
            row(.session, reading.session, now: now)
            row(.weekly, reading.weekly, now: now)
            // One line, so the item's height never changes while the menu is open.
            HStack(spacing: 6) {
                Text(L10n.f("usage.from", Self.ago(reading.observedAt, now: now)))
                if let problem = state.problem, !state.refreshing {
                    Text(L10n.t(Self.key(problem), agent))
                        .foregroundStyle(Color(nsColor: .systemOrange))
                        .help(L10n.t(Self.key(problem) + ".help", agent))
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
                    .help(L10n.t("usage.refreshHelp", agent))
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

    /// Name, a bar in the pace's color with a marker where the pace is now, the percentage, the reset.
    @ViewBuilder
    private func row(_ kind: UsageWindowKind, _ window: UsageWindow?, now: Date) -> some View {
        let current = window.flatMap { $0.resetsAt > now ? $0 : nil }
        let pace = current.flatMap { UsagePace.of($0, kind: kind, now: now) }
        let color = pace.map { Self.color($0.status) } ?? Color.secondary
        HStack(spacing: 10) {
            Text(L10n.t(kind == .session ? "usage.session" : "usage.weekly"))
                .frame(width: 62, alignment: .leading)
            GeometryReader { proxy in
                let width = proxy.size.width
                ZStack(alignment: .leading) {
                    Capsule().fill(Color.primary.opacity(0.13)).frame(height: 6)
                    Capsule().fill(color)
                        .frame(width: width * min(1, (current?.usedPercentage ?? 0) / 100), height: 6)
                    if let pace {
                        RoundedRectangle(cornerRadius: 1)
                            .fill(Color.primary.opacity(0.7))
                            .frame(width: 2, height: 12)
                            .offset(x: min(max(0, width * pace.allowance / 100 - 1), width - 2))
                    }
                }
                .frame(width: width, height: 12)
            }
            .frame(height: 12)
            .help(pace.map { L10n.f("usage.pace.help", Int($0.allowance.rounded()), UsageFormat.duration($0.elapsed * kind.duration)) } ?? "")
            Text(current.map { "\(Int($0.usedPercentage.rounded(.down)))%" } ?? "—")
                .font(.system(size: 13, weight: .semibold).monospacedDigit())
                .foregroundStyle(pace.map { Color(nsColor: Self.textNSColor($0.status)) } ?? Color.primary)
                .frame(width: 42, alignment: .trailing)
            Text(resetText(kind, window, now: now))
                .font(.system(size: 11.5))
                .foregroundStyle(.secondary)
                .frame(width: 86, alignment: .trailing)
        }
        .frame(height: 20)
        .accessibilityElement(children: .ignore)
        .accessibilityLabel(L10n.t(kind == .session ? "usage.session" : "usage.weekly"))
        .accessibilityValue([current.map { "\(Int($0.usedPercentage.rounded(.down)))%" } ?? "—",
                             pace.map { L10n.f("usage.pace.a11y", Int($0.allowance.rounded()), L10n.t(Self.key($0.status))) } ?? "",
                             resetText(kind, window, now: now)]
            .filter { !$0.isEmpty }.joined(separator: ", "))
    }

    private func resetText(_ kind: UsageWindowKind, _ window: UsageWindow?, now: Date) -> String {
        guard let window else { return "" }
        guard window.resetsAt > now else { return L10n.t("usage.wasReset") }
        return UsageFormat.reset(kind, at: window.resetsAt, now: now)
    }

    /// Green, yellow, red: the colors of the user's earlier usage app.
    static func color(_ status: UsagePaceStatus) -> Color { Color(nsColor: nsColor(status)) }

    static func nsColor(_ status: UsagePaceStatus) -> NSColor {
        switch status {
        case .comfortable: .systemGreen
        case .near: .systemYellow
        case .over: .systemRed
        }
    }

    /// For text: yellow letters on a light background are hard to read, so there they're a deeper gold.
    static func textNSColor(_ status: UsagePaceStatus) -> NSColor {
        guard status == .near else { return nsColor(status) }
        return NSColor(name: nil) { appearance in
            appearance.bestMatch(from: [.aqua, .darkAqua]) == .darkAqua ? .systemYellow : NSColor(srgbRed: 0.80, green: 0.58, blue: 0, alpha: 1)
        }
    }

    static func key(_ status: UsagePaceStatus) -> String {
        switch status {
        case .comfortable: "usage.pace.comfortable"
        case .near: "usage.pace.near"
        case .over: "usage.pace.over"
        }
    }

    static func ago(_ date: Date, now: Date) -> String {
        if now.timeIntervalSince(date) < 60 { return L10n.t("elapsed.now") }
        let formatter = RelativeDateTimeFormatter()
        formatter.unitsStyle = .short
        return formatter.localizedString(for: date, relativeTo: now)
    }
}
