import AppKit
import SwiftUI
import NotifierCore

/// Builds the status-item menu (spec §5.5, macOS menu style): sessions needing attention first,
/// then the snooze submenu, settings and quit.
@MainActor
final class MenuBuilder: NSObject {
    weak var model: AppModel?

    /// Working rows whose dots hop while the menu is open, and the timer that moves them.
    private var waveRows: [(item: NSMenuItem, session: Session, name: String, face: NSImage?)] = []
    private var wave: Timer?

    func populate(_ menu: NSMenu) {
        stopAnimating()
        guard let model else { return }
        let now = Date()
        model.checkHealth()
        if let version = model.updater?.readyVersion {
            menu.addItem(action(L10n.f("menu.restartToUpdate", model.appName, version), #selector(restartToUpdate)))
        } else if let update = model.updater?.waitingUpdate {
            menu.addItem(action(L10n.f("menu.updateAvailable", model.appName, update.displayVersionString), #selector(checkForUpdates)))
        }
        let usage = usageItems(model, now: now)
        if !usage.isEmpty {
            usage.forEach(menu.addItem)
            menu.addItem(.separator())
        }
        for agent in model.preferences.agents { if let item = healthItem(model, agent) { menu.addItem(item) } }
        if model.offersCodex { menu.addItem(action(L10n.t("menu.connectCodex"), #selector(connectCodex))) }
        if model.badgeCount > 0 {
            let shortcut = model.preferences.hotKey.label
            let title = L10n.t("menu.jumpNewest") + (shortcut.isEmpty ? "" : "   " + shortcut)
            menu.addItem(action(title, #selector(jumpNewest)))
        }
        if model.badgeCount > 1 {
            menu.addItem(action(L10n.t("menu.dismissAll"), #selector(dismissAll)))
        }
        menu.addItem(.separator())
        let sessions = model.store.orderedForMenu
        if sessions.isEmpty {
            let empty = NSMenuItem(title: L10n.t(model.preferences.agents == [.claude] ? "menu.empty" : model.preferences.agents == [.codex] ? "menu.empty.codex" : "menu.empty.both"), action: nil, keyEquivalent: "")
            empty.isEnabled = false
            menu.addItem(empty)
        }
        for session in sessions {
            let item = NSMenuItem(title: "", action: #selector(openSession(_:)), keyEquivalent: "")
            item.target = self
            item.representedObject = session.id
            let name = model.menuName(for: session.id)
            let face = model.preferences.agents.count > 1 ? model.faces[session.agent] : nil
            item.attributedTitle = Self.row(session, name: name, face: face, now: now, lifts: TypingDots.lifts(at: 0))
            if SessionMarker(session.state) == .working { waveRows.append((item, session, name, face)) }
            menu.addItem(item)
        }
        startAnimating(now: now)
        menu.addItem(.separator())
        if model.isQuietForSharing {
            let quiet = NSMenuItem(title: L10n.t("menu.sharingQuiet"), action: nil, keyEquivalent: "")
            quiet.isEnabled = false
            menu.addItem(quiet)
        }
        menu.addItem(snoozeItem(model.preferences, now: now))
        let settings = NSMenuItem(title: L10n.t("menu.settings"), action: #selector(openSettings), keyEquivalent: ",")
        settings.target = self
        menu.addItem(settings)
        if model.updater != nil { menu.addItem(action(L10n.t("menu.checkForUpdates"), #selector(checkForUpdates))) }
        menu.addItem(action(L10n.f("menu.uninstall", model.appName), #selector(uninstall)))
        let quit = NSMenuItem(title: L10n.t("menu.quit"), action: #selector(quit), keyEquivalent: "q")
        quit.target = self
        menu.addItem(quit)
    }

    // MARK: rows

    /// A session row: the drawn mark (spec §5.5), the name, and the state on the right. `lifts` places
    /// the working dots (`TypingDots`). `face`: the tool's character, with both connected. The name is cut to end before the state (`MenuRowText`).
    static func row(_ session: Session, name: String, face: NSImage?, now: Date, lifts: [Double]) -> NSAttributedString {
        var meta = [stateLabel(session.state)]
        if session.state != .idle { meta.append(elapsed(since: session.stateSince, now: now)) }
        meta.append(appLabel(session.origin))
        let state = meta.joined(separator: " · ")
        let nameFont: [NSAttributedString.Key: Any] = [.font: NSFont.menuFont(ofSize: 0)]
        let stateFont: [NSAttributedString.Key: Any] = [.font: NSFont.menuFont(ofSize: 12), .foregroundColor: NSColor.secondaryLabelColor]
        let fitted = MenuRowText.fittedName(
            name, leading: SessionMarkerImage.size.width + (face == nil ? 0 : faceWidth + 3), stateWidth: (state as NSString).size(withAttributes: stateFont).width,
            nameWidth: { (" " + $0 as NSString).size(withAttributes: nameFont).width })
        let style = NSMutableParagraphStyle()
        style.tabStops = [NSTextTab(textAlignment: .right, location: MenuRowText.stateTabStop)]
        let mark = NSTextAttachment()
        mark.image = SessionMarkerImage.image(SessionMarker(session.state), lifts: lifts)
        mark.bounds = NSRect(origin: NSPoint(x: 0, y: -1), size: SessionMarkerImage.size)
        let text = NSMutableAttributedString(attachment: mark)
        if let face {
            // Every face takes the same width, so the names line up.
            let picture = NSTextAttachment()
            picture.image = NSImage(size: NSSize(width: faceWidth + 3, height: 12), flipped: false) { _ in
                NSGraphicsContext.current?.imageInterpolation = .none
                face.draw(in: NSRect(x: 3 + (faceWidth - face.size.width) / 2, y: 0, width: face.size.width, height: face.size.height))
                return true
            }
            picture.bounds = NSRect(x: 0, y: -1.5, width: faceWidth + 3, height: 12)
            text.append(NSAttributedString(attachment: picture))
        }
        text.append(NSAttributedString(string: " \(fitted)", attributes: nameFont))
        text.append(NSAttributedString(string: "\t" + state, attributes: stateFont))
        text.addAttribute(.paragraphStyle, value: style, range: NSRange(location: 0, length: text.length))
        return text
    }

    static let faceWidth: CGFloat = 20

    // MARK: working dots

    /// While the menu is open the working rows' dots hop in turn: the open menu redraws a row when its
    /// title is replaced. Nothing runs while the menu is closed, or with Reduce Motion on.
    private func startAnimating(now: Date) {
        guard !waveRows.isEmpty, !NSWorkspace.shared.accessibilityDisplayShouldReduceMotion else { return }
        let start = Date()
        let timer = Timer(timeInterval: 1.0 / 30, repeats: true) { [weak self] _ in
            MainActor.assumeIsolated {
                guard let self else { return }
                let lifts = TypingDots.lifts(at: Date().timeIntervalSince(start))
                for row in self.waveRows {
                    row.item.attributedTitle = Self.row(row.session, name: row.name, face: row.face, now: now, lifts: lifts)
                }
            }
        }
        RunLoop.main.add(timer, forMode: .common)   // .common: menus track in their own run loop mode
        wave = timer
    }

    /// Called when the menu closes.
    func stopAnimating() {
        wave?.invalidate()
        wave = nil
        waveRows = []
    }

    static func stateLabel(_ state: SessionState) -> String {
        L10n.t("state.\(state.rawValue)")
    }

    static func elapsed(since: Date, now: Date) -> String {
        let seconds = max(0, now.timeIntervalSince(since))
        if seconds < 60 { return L10n.t("elapsed.now") }
        if seconds < 3600 { return L10n.f("elapsed.minutes", Int(seconds / 60)) }
        return L10n.f("elapsed.hours", Int(seconds / 3600))
    }

    static func appLabel(_ origin: Origin) -> String {
        KnownApp.label(for: origin)
    }

    // MARK: usage (spec §5.11)

    /// Bars for the session and the week with "Usage details on claude.ai…"; before the first reading
    /// a note; while off, the offer to turn it on (until "Not Now").
    private func usageItems(_ model: AppModel, now: Date) -> [NSMenuItem] {
        let both = model.preferences.agents.count > 1
        var items: [NSMenuItem] = []
        for agent in model.preferences.agents {
            let own = agent == .codex ? codexUsageItems(model) : claudeUsageItems(model, now: now)
            if both, !own.isEmpty { items.append(usageHeader(model, agent)) }
            items += own
        }
        return items
    }

    private func codexUsageItems(_ model: AppModel) -> [NSMenuItem] {
        guard model.preferences.codexUsage else { return [] }
        let details = model.preferences.agents.count > 1 ? [] : [action(L10n.t("menu.usageDetails", .codex), #selector(openCodexUsagePage))]
        guard model.codex.usage != nil else {
            let state = model.codex.menu
            let key = state.refreshing ? "usage.refreshing" : state.problem.map { L10n.key("menu." + UsageMenuView.key($0), .codex) } ?? "menu.usageWaiting.codex"
            let note = NSMenuItem(title: L10n.t(key), action: nil, keyEquivalent: "")
            note.isEnabled = false
            return [note] + (state.refreshing ? [] : [action(L10n.t("menu.usageRefresh"), #selector(refreshCodexUsage))]) + details
        }
        return [usageBars(UsageMenuView(state: model.codex.menu, agent: .codex, refresh: { [weak model] in model?.refreshCodexUsage() }))] + details
    }

    /// With both tools: the tool's name, and its usage page as a link instead of a row of its own.
    private func usageHeader(_ model: AppModel, _ agent: Agent) -> NSMenuItem {
        let item = NSMenuItem()
        let shows = agent == .codex || model.usageInstalled
        let view = NSHostingView(rootView: UsageMenuHeader(agent: agent, details: shows ? { [weak model, weak item] in
            item?.menu?.cancelTracking()
            model?.openUsagePage(agent)
        } : nil))
        view.frame = NSRect(origin: .zero, size: NSSize(width: UsageMenuView.width, height: view.fittingSize.height))
        item.view = view
        return item
    }

    private func usageBars(_ content: UsageMenuView) -> NSMenuItem {
        let view = NSHostingView(rootView: content)
        view.frame = NSRect(origin: .zero, size: NSSize(width: UsageMenuView.width, height: view.fittingSize.height))
        let bars = NSMenuItem()
        bars.view = view
        return bars
    }

    private func claudeUsageItems(_ model: AppModel, now: Date) -> [NSMenuItem] {
        guard model.usageInstalled else {
            return model.preferences.usageOfferDismissed ? [] : [action(L10n.t("menu.usageTurnOn"), #selector(turnOnUsage))]
        }
        let details = model.preferences.agents.count > 1 ? [] : [action(L10n.t("menu.usageDetails"), #selector(openUsagePage))]
        guard model.usage != nil else {
            let waiting = NSMenuItem(title: L10n.t("menu.usageWaiting"), action: nil, keyEquivalent: "")
            waiting.isEnabled = false
            var items = [waiting]
            if model.usageMenu.refreshing {
                let running = NSMenuItem(title: L10n.t("usage.refreshing"), action: nil, keyEquivalent: "")
                running.isEnabled = false
                items.append(running)
            } else {
                if let problem = model.usageMenu.problem {
                    let note = NSMenuItem(title: L10n.t("menu." + UsageMenuView.key(problem)), action: nil, keyEquivalent: "")
                    note.toolTip = L10n.t(UsageMenuView.key(problem) + ".help")
                    note.isEnabled = false
                    items.append(note)
                }
                items.append(action(L10n.t("menu.usageRefresh"), #selector(refreshUsage)))
            }
            return items + details
        }
        return [usageBars(UsageMenuView(state: model.usageMenu, refresh: { [weak model] in model?.refreshUsage() }))] + details
    }

    // MARK: health

    /// Nothing while the hooks work (Settings has the last signal): a problem, or that no signal has come yet.
    private func healthItem(_ model: AppModel, _ agent: Agent) -> NSMenuItem? {
        let key: String
        let health = model.health(for: agent)
        switch health.hookHealth {
        case .ok:
            guard health.lastEventAt == nil else { return nil }
            let item = NSMenuItem(title: L10n.t("health.noEventYet", agent), action: nil, keyEquivalent: "")
            item.isEnabled = false
            return item
        case .notInstalled: key = "health.notConnected"
        case .disabled: key = "health.disabled"
        case .unreadable: key = "health.unreadable"
        case .untrusted: key = "health.untrusted"
        }
        let text = L10n.t(key, agent)
        let item = action(text, #selector(openConnections))
        let mark = NSTextAttachment()
        mark.image = SessionMarkerImage.dot(StatusDotImage.color(.warning))
        mark.bounds = NSRect(origin: NSPoint(x: 0, y: -1), size: SessionMarkerImage.size)
        let title = NSMutableAttributedString(attachment: mark)
        title.append(NSAttributedString(string: " " + text, attributes: [.font: NSFont.menuFont(ofSize: 0)]))
        item.attributedTitle = title
        return item
    }

    // MARK: snooze

    private func snoozeItem(_ prefs: AppPreferences, now: Date) -> NSMenuItem {
        let root = NSMenuItem(title: L10n.t("menu.snooze"), action: nil, keyEquivalent: "")
        let menu = NSMenu()
        if prefs.isSnoozed(at: now), let until = prefs.snoozeUntil {
            let formatter = DateFormatter()
            formatter.timeStyle = .short
            let active = NSMenuItem(title: L10n.f("menu.snooze.active", formatter.string(from: until)), action: nil, keyEquivalent: "")
            active.isEnabled = false
            menu.addItem(active)
            menu.addItem(action(L10n.t("menu.snooze.end"), #selector(endSnooze)))
            menu.addItem(.separator())
        }
        menu.addItem(action(L10n.t("menu.snooze.soundOnly"), #selector(snoozeSoundOnly)))
        let jump = NSMenuItem(title: L10n.t("menu.snooze.soundAndJump"), action: nil, keyEquivalent: "")
        let jumpMenu = NSMenu()
        jumpMenu.addItem(action(L10n.t("menu.snooze.30m"), #selector(snoozeJump30)))
        jumpMenu.addItem(action(L10n.t("menu.snooze.1h"), #selector(snoozeJump60)))
        jumpMenu.addItem(action(L10n.t("menu.snooze.morning"), #selector(snoozeJumpMorning)))
        jump.submenu = jumpMenu
        menu.addItem(jump)
        root.submenu = menu
        return root
    }

    private func action(_ title: String, _ selector: Selector) -> NSMenuItem {
        let item = NSMenuItem(title: title, action: selector, keyEquivalent: "")
        item.target = self
        return item
    }

    /// The next 09:00 local time.
    static func nextMorning(after now: Date, calendar: Calendar = .current) -> Date {
        let today = calendar.date(bySettingHour: 9, minute: 0, second: 0, of: now) ?? now
        return today > now ? today : calendar.date(byAdding: .day, value: 1, to: today) ?? today
    }

    // MARK: actions

    @objc private func openSession(_ sender: NSMenuItem) {
        guard let id = sender.representedObject as? String else { return }
        model?.activate(sessionID: id)
    }

    @objc private func snoozeSoundOnly() { model?.snooze(.soundOnly, until: Date().addingTimeInterval(3600)) }
    @objc private func snoozeJump30() { model?.snooze(.soundAndJump, until: Date().addingTimeInterval(1800)) }
    @objc private func snoozeJump60() { model?.snooze(.soundAndJump, until: Date().addingTimeInterval(3600)) }
    @objc private func snoozeJumpMorning() { model?.snooze(.soundAndJump, until: Self.nextMorning(after: Date())) }
    @objc private func endSnooze() { model?.endSnooze() }
    @objc private func dismissAll() { model?.acknowledgeAll() }
    @objc private func jumpNewest() { model?.jumpToNewest() }
    @objc private func openConnections() { model?.openSettings(tab: 0) }
    @objc private func openSettings() { model?.openSettings() }
    @objc private func checkForUpdates() { model?.updater?.checkForUpdates() }
    @objc private func restartToUpdate() { model?.updater?.installNowFromMenu() }
    @objc private func turnOnUsage() { model?.offerUsage() }
    @objc private func openCodexUsagePage() { model?.openUsagePage(.codex) }
    @objc private func refreshCodexUsage() { model?.refreshCodexUsage() }
    @objc private func connectCodex() { model?.offerCodex() }
    @objc private func openUsagePage() { model?.openUsagePage() }
    @objc private func refreshUsage() { model?.refreshUsage() }
    @objc private func uninstall() { model?.confirmUninstall() }
    @objc private func quit() { NSApp.terminate(nil) }
}
