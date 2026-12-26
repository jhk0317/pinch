import Foundation

/// Which characters each menu-bar item shows.
public enum MenuBarPlan {
    /// `latest`: the tool to show when only one fits (see `latest(newestAlert:sessions:)`).
    public static func items(layout: MenuBarLayout, agents: [Agent], latest: Agent?) -> [[Agent]] {
        let agents = agents.isEmpty ? [.claude] : agents.sorted()
        guard agents.count > 1 else { return [agents] }
        switch layout {
        case .sideBySide: return [agents]
        case .claudeOnly: return [[.claude]]
        case .codexOnly: return [[.codex]]
        case .separate: return agents.map { [$0] }
        case .latest: return [[latest.flatMap { agents.contains($0) ? $0 : nil } ?? agents[0]]]
        }
    }

    /// The tool of the newest pending alert, else of the session that did something last.
    public static func latest(newestAlert: Agent?, sessions: some Collection<Session>) -> Agent? {
        newestAlert ?? sessions.filter(\.hasActivity).max { $0.lastEventAt < $1.lastEventAt }?.agent
    }
}
