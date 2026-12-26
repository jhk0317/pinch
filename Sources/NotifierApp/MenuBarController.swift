import AppKit
import NotifierCore

/// The menu-bar items: one, or one per tool (Settings › General › Menu bar characters). Every item opens the
/// same menu.
@MainActor
final class MenuBarController {
    private let skins: [Agent: Skin]
    private var items: [StatusItemController] = []
    private var out: Set<Agent> = []
    var populateMenu: ((NSMenu) -> Void)?
    var menuClosed: (() -> Void)?

    init(skins: [Agent: Skin]) {
        self.skins = skins
    }

    /// `plan`: the characters of each item (`MenuBarPlan`).
    func show(_ plan: [[Agent]]) {
        while items.count > plan.count { items.removeLast().remove() }
        for (index, agents) in plan.enumerated() {
            if index < items.count {
                items[index].show(agents)
            } else {
                let item = StatusItemController(skins: skins, agents: agents)
                item.populateMenu = { [weak self] in self?.populateMenu?($0) }
                item.menuClosed = { [weak self] in self?.menuClosed?() }
                items.append(item)
            }
        }
        applyHidden()
    }

    func update(_ agent: Agent, state: StatusItemController.State, usage: [UsageMenuBarItem]) {
        for item in items {
            item.update(agent, state)
            item.setUsage(agent, usage)
        }
    }

    func setAccessibilityLabel(_ label: (_ agents: [Agent]) -> String) {
        for item in items {
            item.setAccessibilityLabel([label(item.agents), item.usageDescription].compactMap { $0 }.joined(separator: ", "))
        }
    }

    func setHidden(_ hidden: Bool, for agent: Agent) {
        if hidden { out.insert(agent) } else { out.remove(agent) }
        applyHidden()
    }

    /// A character that shares its spot ("One at a time") leaves it empty too.
    private func applyHidden() {
        let homeless = out.contains { agent in !items.contains { $0.agents.contains(agent) } }
        for item in items {
            for agent in Agent.allCases { item.setHidden(out.contains(agent) || homeless, for: agent) }
        }
    }

    func setScreensAsleep(_ asleep: Bool) { items.forEach { $0.setScreensAsleep(asleep) } }

    func anchor(for agent: Agent) -> (rect: NSRect, screen: NSScreen)? {
        (items.first { $0.agents.contains(agent) } ?? items.first)?.anchor(for: agent)
    }
}
