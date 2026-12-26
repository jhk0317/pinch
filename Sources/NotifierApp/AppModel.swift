import AppKit
import NotifierCore
import os

/// Debug log, readable with: log show --predicate 'subsystem == "notifier"' --last 5m
let debugLog = Logger(subsystem: "notifier", category: "app")

/// Shows presentation commands. The overlay implements it from Task 9; until then commands are logged.
@MainActor
protocol Presenter: AnyObject {
    func perform(_ commands: [PresentationCommand])
}

@MainActor
final class LoggingPresenter: Presenter {
    func perform(_ commands: [PresentationCommand]) {
        for command in commands { debugLog.info("present: \(String(describing: command), privacy: .public)") }
    }
}

/// Owns the session store and attention policy, feeds them spool events and timer ticks,
/// and drives the status item and presenter.
@MainActor
final class AppModel {
    static let testSessionID = "__test__"
    static let pruneInterval: TimeInterval = 30
    static let interruptStaleness: TimeInterval = 15
    static let transcriptTailBytes = 16 * 1024
    /// Claude Code writes a session's title again after each turn; a large tool result can push it further back.
    static let titleTailBytes = 64 * 1024
    /// After these a session's title is looked up: it starts, gets a prompt, or may alert.
    static let titleEvents: Set<String> = ["SessionStart", "UserPromptSubmit", "Stop", "PermissionRequest", "Notification"]

    let appName: String
    let paths: AppPaths
    let resources: URL
    let preferencesStore = PreferencesStore()
    private(set) var store = SessionStore()
    /// Each tool's alerts: its own badge, bounces and return.
    private(set) var attention: [Agent: AttentionCenter] = [.claude: AttentionCenter(), .codex: AttentionCenter()]
    /// Commands for each tool's character.
    typealias Commands = [Agent: [PresentationCommand]]
    /// What the user is looking at, refreshed at most once per drain or tick.
    private var focus = FocusSnapshot(frontmostBundleID: nil, itermCurrentSessionUUID: nil, terminalSelectedTTY: nil, userIdleSeconds: 0)
    private let focusReader = FocusReader()
    /// The screen is shared, recorded or mirrored (checked every tick).
    private(set) var sharing = false

    private var menuBar: MenuBarController?
    private var overlays: [Agent: OverlayController] = [:]
    private let desk = BubbleDesk()
    private(set) var soundPlayer: SoundPlayer?
    /// The characters' art, small, for the menu's rows.
    private(set) var faces: [Agent: NSImage] = [:]
    /// Created in `start()`, so a second copy that quits right away never checks for updates.
    private(set) var updater: Updater?
    private let windows = WindowPresenter()
    private lazy var settingsModel = SettingsViewModel(preferences: preferencesStore, health: health, app: self)
    let health = HealthMonitor()
    let codexHealth = HealthMonitor()
    let codex = CodexLink()
    private let hotKey = GlobalHotKey()
    private var registeredHotKey: HotKeyChoice?
    /// False when macOS refused the chosen shortcut (shown in Settings).
    private(set) var hotKeyAvailable = true
    private var lastHealthCheck = Date.distantPast
    static let healthCheckInterval: TimeInterval = 60
    private let menu = MenuBuilder()
    private var watcher: SpoolWatcher?
    private var tickTimer: Timer?
    private var lastPrune = Date.distantPast
    private var saveScheduled = false
    private var lastSaved: Snapshot?
    private(set) var screensAsleep = false
    /// Set while "Uninstall" removes the data folder, so nothing writes it back.
    private var isUninstalling = false
    /// The usage shown (spec §5.11): the newest of what the status line saved after a reply and
    /// what `/usage` saved in Claude Code's state file (run by the refresh, or typed by the user).
    private(set) var usage: UsageReading?
    private var statusLineUsage: UsageReading?
    private var usageFileDate: Date?
    private var commandUsage: UsageReading?
    private var claudeStateDate: Date?
    private var lastClaudeStateCheck = Date.distantPast
    static let claudeStateCheckInterval: TimeInterval = 2
    private var usageRefresh = UsageRefreshPolicy()
    private var usageProblem: UsageRefreshProblem?
    /// When the last refresh failed; newer numbers from a reply clear a failure note.
    private var usageProblemAt: Date?
    private var claudeLocation: ClaudeLocator.Found?
    /// Starting the next session as soon as one resets (Settings › Usage › Start the next session right away).
    private var kickoff = SessionKickoffPolicy()
    /// When to run `/usage` after a send, to learn when the session it started ends.
    private var kickoffRefreshAt: Date?
    /// What the menu's usage section shows; it follows along while the menu is open.
    let usageMenu = UsageMenuState()
    /// Which usage thresholds already alerted; saved with the state.
    private var usageMonitor = UsageMonitor()
    /// Pinch's status line is in Claude Code's settings (checked with the hooks' health).
    private(set) var usageInstalled = false

    var preferences: AppPreferences { preferencesStore.value }

    init() {
        appName = Bundle.main.object(forInfoDictionaryKey: "CFBundleName") as? String ?? "Pinch"
        paths = AppPaths.default(appName: appName, environment: ProcessInfo.processInfo.environment)
        resources = Bundle.main.resourceURL ?? URL(fileURLWithPath: FileManager.default.currentDirectoryPath)
        try? FileManager.default.createDirectory(at: paths.events, withIntermediateDirectories: true)
        if let snapshot = Snapshot.load(from: paths.stateFile) {
            store = snapshot.store
            attention = [.claude: snapshot.attention, .codex: snapshot.codexAttention]
            codexHealth.lastEventAt = snapshot.codexLastEventAt
            codex.monitor = snapshot.codexUsage
            health.lastEventAt = snapshot.lastEventAt
            usageMonitor = snapshot.usage
        }
    }

    func start() {
        if !preferences.onboardingDone {   // the first character is of a tool the person has
            let found = Agent.allCases.filter { hooks(for: $0).toolFound }
            if !found.isEmpty { preferencesStore.update { $0.agents = found } }
        }
        var skins: [Agent: Skin] = [:]
        for agent in Agent.allCases {
            let look = CharacterLook(agent), url = resources.appendingPathComponent("Skins/\(look.skinFolder)/skin.json")
            guard let skin = try? Skin.load(from: url) else {
                debugLog.error("could not load skin at \(url.path, privacy: .public)")
                continue
            }
            skins[agent] = skin
            faces[agent] = SpriteRenderer.image(skin: skin, frame: "idle", size: NSSize(width: look.menuSize.width * 12 / look.menuSize.height, height: 12))
        }
        let sounds = SoundPlayer(soundsDirectory: resources.appendingPathComponent("Sounds"))
        soundPlayer = sounds
        if !skins.isEmpty {
            let menuBar = MenuBarController(skins: skins)
            menuBar.populateMenu = { [weak self] in self?.menu.populate($0) }
            menuBar.menuClosed = { [weak self] in self?.menu.stopAnimating() }
            self.menuBar = menuBar
            menuBar.show(menuBarPlan)
        }
        for (agent, skin) in skins {
            let overlay = OverlayController(model: self, agent: agent, skin: skin, sounds: sounds, desk: desk)
            overlay.onSelect = { [weak self] id in self?.activate(sessionID: id) }
            overlays[agent] = overlay
            desk.add(overlay)
        }
        codex.onChange = { [weak self] in self?.checkHealth() }
        menu.model = self
        preferencesStore.onChange = { [weak self] in
            self?.applyHotKey()
            self?.updateStatusLineConfig()
            self?.refreshUI()
            self?.refreshBubble()
        }
        hotKey.onPress = { [weak self] in self?.jumpToNewest() }
        applyHotKey()
        updater = Updater.makeIfConfigured()
        updater?.onCycleFinished = { [weak self] in self?.settingsModel.refreshUpdateState() }
        do { try hooks.refreshHelper() } catch {
            debugLog.error("could not install the hook helper: \(error.localizedDescription, privacy: .public)")
        }
        do {
            if let backup = try hooks.upgradeIfNeeded() {
                debugLog.info("rewrote the hooks in the current command form; backup \(backup.path, privacy: .public)")
            }
        } catch {
            debugLog.error("could not upgrade the hooks: \(error.localizedDescription, privacy: .public)")
        }
        if !preferences.onboardingDone { showOnboarding() }
        // Dev aid: NOTIFIER_OPEN=settings, or settings:<tab index> to open on a given tab.
        if let open = ProcessInfo.processInfo.environment["NOTIFIER_OPEN"], open.hasPrefix("settings") {
            openSettings(tab: Int(open.dropFirst("settings:".count)))
        }

        // Catch up on events from while the app was not running without a jump storm. After a relaunch
        // for an update, those few seconds' events alert as usual, and alerts the user hadn't checked
        // come back out (spec §5.10); otherwise Clawd starts in the menu bar with the badge.
        sharing = ScreenShareDetector.isActive
        let afterUpdate = Updater.takeRelaunchMark()
        drain(quiet: !afterUpdate)
        // Background waits that went quiet while the app was off become done like the drained events:
        // with the badge only, unless this is the relaunch after an update.
        present(handle(store.settleBackgroundWaits(now: Date(), isAlive: Self.isAlive), now: Date(), quiet: !afterUpdate))
        if afterUpdate {
            present(eachAttention { $0.resume(prefs: preferences, now: Date(), sharing: sharing) })
        }
        watcher = SpoolWatcher(directory: paths.events) { [weak self] in self?.drain(quiet: false) }
        let timer = Timer(timeInterval: 1, repeats: true) { [weak self] _ in
            MainActor.assumeIsolated { self?.tick() }
        }
        timer.tolerance = 0.3
        RunLoop.main.add(timer, forMode: .common)
        tickTimer = timer
        let workspace = NSWorkspace.shared.notificationCenter
        workspace.addObserver(forName: NSWorkspace.screensDidSleepNotification, object: nil, queue: .main) { [weak self] _ in
            MainActor.assumeIsolated { self?.setScreensAsleep(true) }
        }
        workspace.addObserver(forName: NSWorkspace.screensDidWakeNotification, object: nil, queue: .main) { [weak self] _ in
            MainActor.assumeIsolated { self?.setScreensAsleep(false) }
        }
        refreshUI()
    }

    // MARK: event flow

    /// Runs one step on every tool's alerts and collects what each character should do.
    private func eachAttention(_ step: (inout AttentionCenter) -> [PresentationCommand]) -> Commands {
        var commands: Commands = [:]
        for agent in Agent.allCases {
            var center = attention[agent] ?? AttentionCenter()
            commands[agent] = step(&center)
            attention[agent] = center
        }
        return commands
    }

    /// Sends each effect to its session's tool. A retract goes to both: the session may be gone already, and
    /// dropping an alert that isn't there does nothing.
    private func handle(_ effects: [StoreEffect], now: Date, quiet: Bool = false, isLookingAt: ((String) -> Bool)? = nil) -> Commands {
        var commands: Commands = [:]
        for agent in Agent.allCases {
            let own = effects.filter { effect in
                guard case let .raise(id, _, _) = effect else { return true }
                return (store.sessions[id]?.agent ?? .claude) == agent
            }
            commands[agent] = attention[agent]?.handle(own, prefs: preferences, now: now, quiet: quiet, sharing: sharing, isLookingAt: isLookingAt ?? lookingAt)
        }
        return commands
    }

    private var hasPendingWork: Bool { attention.values.contains(where: \.hasPendingWork) }
    /// Sessions waiting for the user, over both tools.
    var badgeCount: Int { attention.values.map(\.badgeCount).reduce(0, +) }
    var newestLine: AttentionLine? { attention.values.compactMap(\.newestLine).max { $0.raisedAt < $1.raisedAt } }

    func drain(quiet: Bool) {
        guard var events = try? EventSpool(directory: paths.events).drain(), !events.isEmpty else { return }
        for agent in Agent.allCases { health(for: agent).record(events.filter { ($0.agent ?? .claude) == agent }, now: Date()) }
        events.removeAll { $0.agent == .codex && $0.sessionID == HealthMonitor.selfTestSessionID }
        if events.contains(where: { $0.agent == .codex }), codex.heard() { checkHealth() }
        let alerting: Set<String> = ["Stop", "PermissionRequest", "Notification"]
        focus = focusReader.read(needTerminalState: !quiet && (hasPendingWork || events.contains { alerting.contains($0.event) }))
        var commands: Commands = [:]
        var terminals: [TerminalProcess]?
        for var event in events {
            if event.agent == .codex, event.origin.viaServer == true {
                let running = terminals ?? ProcessInspector.codexTerminals()
                terminals = running
                event.origin = findTerminal(event, among: running)
            }
            let effects = store.apply(event, waitingGrace: preferences.waitingGrace)
            commands.merge(handle(effects, now: Date(), quiet: quiet), uniquingKeysWith: +)
        }
        refreshTitles(events.filter { Self.titleEvents.contains($0.event) }.map(\.sessionID))
        commands.merge(settleAcknowledged(now: Date()), uniquingKeysWith: +)
        let rows = store.orderedForMenu.map { "\($0.state.rawValue) \(menuName(for: $0.id))" }
        debugLog.debug("drained \(events.count) events; menu: \(rows, privacy: .public)")
        present(commands)
    }

    /// Codex's shared server ran this hook: the session's own terminal, not the server's (`CodexTerminal`).
    private func findTerminal(_ event: HookEvent, among terminals: [TerminalProcess]) -> Origin {
        let claimed = store.sessions.values.filter { $0.agent == .codex && $0.id != event.sessionID && $0.origin.tty != nil }
            .compactMap(\.origin.claudePID)
        return CodexTerminal.resolve(event.origin, cwd: event.cwd ?? "", terminals: terminals, claimed: Set(claimed),
                                     known: store.sessions[event.sessionID]?.origin)
    }

    private func tick() {
        let now = Date()
        var commands: Commands = [:]
        sharing = ScreenShareDetector.isActive
        focus = focusReader.read(needTerminalState: hasPendingWork)
        if now.timeIntervalSince(lastHealthCheck) >= Self.healthCheckInterval { checkHealth() }
        let fullPass = now.timeIntervalSince(lastPrune) >= Self.pruneInterval
        if fullPass {
            lastPrune = now
            commands.merge(handle(store.prune(now: now, isAlive: Self.isAlive) + dropContinued(), now: now), uniquingKeysWith: +)
            refreshTitles(store.sessions.keys)   // a rename between turns
        }
        commands.merge(handle(detectInterrupts(now: now, fullPass: fullPass), now: now), uniquingKeysWith: +)
        // A background wait quiet for 2 minutes is a finished turn (a dev server never wakes Claude up).
        commands.merge(handle(store.settleBackgroundWaits(now: now, isAlive: Self.isAlive), now: now), uniquingKeysWith: +)
        commands.merge(eachAttention { $0.tick(prefs: preferences, now: now, sharing: sharing, isLookingAt: lookingAt) }, uniquingKeysWith: +)
        commands.merge(settleAcknowledged(now: now), uniquingKeysWith: +)
        commands.merge([.claude: pollUsage(now: now), .codex: pollCodex(now: now)], uniquingKeysWith: +)
        if let until = preferences.snoozeUntil, now >= until {
            preferencesStore.update { $0.snoozeMode = nil; $0.snoozeUntil = nil }
        }
        present(commands)
        updater?.installIfQuiet(userIdleSeconds: focus.userIdleSeconds, hasPendingWork: hasPendingWork,
                                blocked: isUninstalling, now: now)
    }

    private func pollCodex(now: Date) -> [PresentationCommand] {
        guard preferences.onboardingDone, uses(.codex) else { return [] }
        let notices = codex.tick(now: now, hooks: hooks(for: .codex), preferences: preferences, userIdle: focus.userIdleSeconds,
                                 locked: screensAsleep || Self.screenLocked)
        return UsageMonitor.commands(for: notices, prefs: preferences, now: now, sharing: sharing)
    }

    /// Esc and permission denials send no hook event; the transcript shows them (docs/verification.md).
    /// Waiting sessions are checked every tick (a denial must beat the grace alert); working ones on the prune pass.
    private func detectInterrupts(now: Date, fullPass: Bool) -> [StoreEffect] {
        var effects: [StoreEffect] = []
        for session in store.sessions.values where session.agent == .claude {   // Codex reports Esc
            let quietFor = now.timeIntervalSince(session.lastEventAt)
            let due = (session.state == .waiting && quietFor >= 1)
                || (fullPass && session.state == .working && quietFor >= Self.interruptStaleness)
            guard due, let path = session.transcriptPath, let tail = Self.tail(of: path) else { continue }
            if TranscriptProbe.wasInterrupted(tail: tail) { effects += store.markInterrupted(session.id, now: now) }
        }
        return effects
    }

    /// Sessions whose conversation Claude Code moved into another session (their transcript ends in
    /// `continued-in`). Their process stays alive to show it, so `prune` keeps them.
    private func dropContinued() -> [StoreEffect] {
        var effects: [StoreEffect] = []
        for session in store.sessions.values where session.agent == .claude {
            guard let path = session.transcriptPath, let tail = Self.tail(of: path, bytes: 4096),
                  TranscriptProbe.continuedIn(tail: tail) != nil else { continue }
            effects += store.markContinued(session.id)
        }
        return effects
    }

    /// A session's titles (the Desktop app's name for it or `/rename`, and Claude Code's own) are in its
    /// transcript, not in a hook event.
    private func refreshTitles(_ ids: some Sequence<String>) {
        var renamed = false
        var index: String?
        for id in Set(ids) {
            if store.sessions[id]?.agent == .codex {
                let file = hooks(for: .codex).settingsURL.deletingLastPathComponent().appendingPathComponent("session_index.jsonl")
                let names = index ?? Self.tail(of: file.path, bytes: Self.titleTailBytes) ?? ""
                index = names
                if let title = CodexIndex.title(for: id, in: names), store.setAITitle(title, for: id) { renamed = true }
                continue
            }
            guard let path = store.sessions[id]?.transcriptPath,
                  let tail = Self.tail(of: path, bytes: Self.titleTailBytes) else { continue }
            if let title = TranscriptProbe.customTitle(tail: tail), store.setTitle(title, for: id) { renamed = true }
            if let aiTitle = TranscriptProbe.aiTitle(tail: tail), store.setAITitle(aiTitle, for: id) { renamed = true }
        }
        if renamed { refreshBubble() }
    }

    private func refreshBubble() { overlays.values.forEach { $0.refreshBubble() } }

    private func present(_ commands: Commands) {
        for agent in Agent.allCases {
            if let own = commands[agent], !own.isEmpty {
                let presenter: Presenter = overlays[agent] ?? LoggingPresenter()
                presenter.perform(own)
            }
            overlays[agent]?.setRestingMood(ClawdMood.resting(lines: attention[agent]?.lines ?? [], now: Date()))
        }
        refreshUI()
        scheduleSave()
    }

    private var lookingAt: (String) -> Bool {
        { [store, focus] id in store.sessions[id].map { focus.isLookingAt($0.origin, cwd: $0.cwd) } ?? false }
    }

    /// Sessions the user checked (clicked, or looked at) become idle in the store (spec §5.1).
    private func settleAcknowledged(now: Date) -> Commands {
        var commands: Commands = [:]
        for agent in Agent.allCases {
            for id in attention[agent]?.takeAcknowledged() ?? [] {
                commands.merge(handle(store.acknowledge(id, now: now), now: now), uniquingKeysWith: +)
            }
        }
        return commands
    }

    private func acknowledge(_ sessionID: String) -> Commands {
        let holder = Agent.allCases.first { attention[$0]?.lines.contains { $0.sessionID == sessionID } ?? false }
            ?? store.sessions[sessionID]?.agent ?? .claude
        return [holder: attention[holder]?.acknowledge(sessionID: sessionID, prefs: preferences, now: Date(), sharing: sharing) ?? []]
    }

    // MARK: actions

    func activate(sessionID: String) {
        debugLog.info("activate \(sessionID, privacy: .public)")
        if let session = store.sessions[sessionID], sessionID != Self.testSessionID {
            SessionNavigator.reveal(session)
        }
        if sessionID == Self.testSessionID {
            _ = store.apply(HookEvent(ts: Date().timeIntervalSince1970, event: "SessionEnd", sessionID: sessionID), waitingGrace: 0)
        }
        var commands = acknowledge(sessionID)
        commands.merge(settleAcknowledged(now: Date()), uniquingKeysWith: +)
        present(commands)
    }

    /// A fake finished session, used by onboarding and settings to show what an alert looks like.
    func injectTestAlert(name: String) {
        let event = HookEvent(ts: Date().timeIntervalSince1970, event: "Stop", sessionID: Self.testSessionID,
                              cwd: "/" + name, backgroundTaskCount: 0, sessionCronCount: 0,
                              agent: preferences.agents.first, origin: Origin(entrypoint: "cli"))
        present(handle(store.apply(event, waitingGrace: 0), now: Date(), isLookingAt: { _ in false }))
    }

    func snooze(_ mode: SnoozeMode, until: Date) {
        preferencesStore.update { $0.snoozeMode = mode; $0.snoozeUntil = until }
        present(eachAttention { $0.tick(prefs: preferences, now: Date(), sharing: sharing, isLookingAt: lookingAt) })
    }

    func endSnooze() {
        preferencesStore.update { $0.snoozeMode = nil; $0.snoozeUntil = nil }
        present(eachAttention { $0.tick(prefs: preferences, now: Date(), sharing: sharing, isLookingAt: lookingAt) })
    }

    func openSettings(tab: Int? = nil) {
        settingsModel.refreshInstalled()
        settingsModel.refreshUpdateState()
        settingsModel.refreshUsageState()
        windows.showController("settings", title: L10n.t("settings.title")) { SettingsTabController(model: settingsModel) }
        if let tab, let tabs = windows.controller("settings") as? SettingsTabController, tabs.tabViewItems.indices.contains(tab) {
            tabs.selectedTabViewItemIndex = tab
        }
    }

    // MARK: Uninstall

    /// Asks first, then removes the hooks (stopping if that fails), the login item, Automation access,
    /// preferences, the data folder and the app, and quits.
    func confirmUninstall() {
        // Codex's file only when Pinch's hooks are in it: a Claude Code user needn't read about it.
        let files = hooks.uninstallFiles + hooks(for: .codex).uninstallFiles.filter { Self.holdsHooks($0, marker: hooks.helperMarker) }
        let alert = NSAlert()
        alert.alertStyle = .warning
        alert.messageText = L10n.f("uninstall.title", appName)
        alert.informativeText = L10n.f("uninstall.body", files.map(Self.tilde).joined(separator: "\n"))
        alert.addButton(withTitle: L10n.t("uninstall.confirm")).hasDestructiveAction = true
        alert.addButton(withTitle: L10n.t("uninstall.cancel"))
        NSApp.bringPinchForward()
        guard alert.runModal() == .alertFirstButtonReturn else { return }
        uninstall(settingsFiles: files)
    }

    private static func holdsHooks(_ url: URL, marker: String) -> Bool {
        guard let data = try? SettingsFile(url: url).read() else { return false }
        return (try? HookInstaller.uninstall(from: data, marker: marker)) != data
    }

    private func uninstall(settingsFiles files: [URL]) {
        let marker = hooks.helperMarker
        let statusLineMarker = statusLine.marker
        let bundleID = Bundle.main.bundleIdentifier ?? ""
        let paths = paths
        isUninstalling = true
        let steps = UninstallSteps(
            // The status line too, putting back the one the user had (spec §5.11).
            removeHooks: { file in
                let hooksBackup = try HookSetup.removeHooks(from: file, marker: marker)
                let lineBackup = try StatusLineSetup.remove(from: file, marker: statusLineMarker)
                return hooksBackup ?? lineBackup
            },
            disableLoginItem: { try LoginItem.disable() },
            resetAutomation: { try Self.resetAutomation(bundleID: bundleID) },
            deletePreferences: { UserDefaults.standard.removePersistentDomain(forName: bundleID) },
            deleteData: {
                try paths.removeOwnedItems()
                // Sparkle's downloads live in the app's own caches folder.
                let caches = FileManager.default.urls(for: .cachesDirectory, in: .userDomainMask)[0]
                if !bundleID.isEmpty { try? FileManager.default.removeItem(at: caches.appendingPathComponent(bundleID, isDirectory: true)) }
            },
            moveAppToTrash: { try FileManager.default.trashItem(at: Bundle.main.bundleURL, resultingItemURL: nil) })
        let report = Uninstaller.run(settingsFiles: files, steps: steps, describe: HookSetup.message(for:))
        let result = NSAlert()
        if let failure = report.hookFailure {
            isUninstalling = false
            result.alertStyle = .critical
            result.messageText = L10n.t("uninstall.failed.title")
            result.informativeText = L10n.f("uninstall.failed.body", Self.tilde(failure.file), failure.message)
            result.runModal()
            return
        }
        result.messageText = L10n.f("uninstall.done.title", appName)
        var lines: [String] = []
        if !report.backups.isEmpty {
            lines.append(L10n.f("uninstall.done.backup", report.backups.map(Self.tilde).joined(separator: "\n")))
        }
        if !report.problems.isEmpty {
            lines.append(L10n.t("uninstall.done.problems") + "\n"
                + report.problems.map { "• " + L10n.t("uninstall.problem.\($0.rawValue)") }.joined(separator: "\n"))
        }
        result.informativeText = lines.joined(separator: "\n\n")
        result.runModal()
        NSApp.terminate(nil)
    }

    private static func resetAutomation(bundleID: String) throws {
        let process = Process()
        process.executableURL = URL(fileURLWithPath: "/usr/bin/tccutil")
        process.arguments = ["reset", "AppleEvents", bundleID]
        process.standardOutput = FileHandle.nullDevice
        process.standardError = FileHandle.nullDevice
        try process.run()
        process.waitUntilExit()
        guard process.terminationStatus == 0 else { throw CocoaError(.executableLoad) }
    }

    private static func tilde(_ url: URL) -> String { (url.path as NSString).abbreviatingWithTildeInPath }

    func showOnboarding() {
        windows.show("onboarding", title: appName) {
            OnboardingView(model: settingsModel) { [weak self] in self?.windows.close("onboarding") }
        }
    }

    // MARK: UI and persistence

    /// The person uses this tool with Pinch.
    func uses(_ agent: Agent) -> Bool { preferences.agents.contains(agent) }

    private var menuBarPlan: [[Agent]] {
        let newest = newestLine.flatMap { store.sessions[$0.sessionID]?.agent }
        return MenuBarPlan.items(layout: preferences.menuBarLayout, agents: preferences.agents,
                                 latest: MenuBarPlan.latest(newestAlert: newest, sessions: store.sessions.values))
    }

    func refreshUI() {
        let now = Date(), plan = menuBarPlan
        menuBar?.show(plan)
        // One character for both tools speaks for both: their sessions, their work, a problem with either.
        let shared = plan == [[plan[0][0]]] && preferences.agents.count > 1
        for agent in Agent.allCases {
            let working = store.sessions.values.contains { (shared || $0.agent == agent) && $0.hasActivity && $0.state == .working }
            let state = StatusItemController.State(
                working: working, badge: shared ? badgeCount : attention[agent]?.badgeCount ?? 0,
                sleeping: preferences.stopsJump(at: now, sharing: sharing),
                warning: preferences.onboardingDone && (shared ? preferences.agents : [agent]).contains { uses($0) && !health(for: $0).isHealthy })
            let reading = agent == .claude ? (usageInstalled ? usage : nil) : codex.usage
            menuBar?.update(agent, state: state, usage: UsageDisplay.menuBarItems(
                reading, mode: preferences.usageMenuBar, figure: preferences.usageMenuBarFigure, now: now))
        }
        let broken = preferences.agents.first { !health(for: $0).isHealthy }
        menuBar?.setAccessibilityLabel { agents in
            let waiting = shared ? badgeCount : agents.map { attention[$0]?.badgeCount ?? 0 }.reduce(0, +)
            if waiting > 0 { return L10n.f("a11y.statusPending", appName, waiting) }
            return broken.map { L10n.f(L10n.key("a11y.statusBroken", $0), appName) } ?? L10n.f("a11y.statusIdle", appName)
        }
        updateUsageMenu()
    }

    func statusItemAnchor(for agent: Agent) -> (rect: NSRect, screen: NSScreen)? { menuBar?.anchor(for: agent) }

    /// Any session still at work: when none is, checking the last alert earns a dance (spec §5.9).
    var isAnySessionWorking: Bool { store.sessions.values.contains { $0.hasActivity && $0.state == .working } }

    /// The bubble's name, as long as Settings › Session name length allows.
    func displayName(for id: String) -> String { store.displayName(for: id, maxLength: preferences.nameLength.characters) }
    /// The menu's name, short whatever that setting is (SessionStore.menuNameLength).
    func menuName(for id: String) -> String { store.displayName(for: id) }

    /// The hook setup for the settings file Claude Code actually reads.
    var hooks: HookSetup { HookSetup(paths: paths, customSettingsPath: preferences.claudeSettingsPath) }

    func hooks(for agent: Agent) -> HookSetup {
        agent == .codex ? HookSetup(paths: paths, codexHome: preferences.codexHome) : hooks
    }

    func health(for agent: Agent) -> HealthMonitor { agent == .codex ? codexHealth : health }

    /// The person connected or removed a tool.
    func toolChanged(_ agent: Agent, installed: Bool) {
        preferencesStore.update { $0.setAgent(agent, used: installed) }
        if agent == .codex { if installed { codex.connected(now: Date()) } else { codex.forget() } }
        if !uses(agent) { dismiss(attention[agent]?.lines ?? []) }   // its character has no place to stay out from
        checkHealth()
    }

    func refreshCodexUsage() { codex.refresh(hooks: hooks(for: .codex), wantsUsage: preferences.codexUsage) }

    /// The menu's "Connect Codex…": asks first, since it changes Codex's hooks.json.
    func offerCodex() {
        Task {
            await settingsModel.detectCodexHome()   // the file the question names must be the one Codex reads
            askToConnectCodex()
        }
    }

    private func askToConnectCodex() {
        let alert = NSAlert()
        alert.messageText = L10n.t("codex.offer.title")
        alert.informativeText = L10n.f("codex.offer.body", Self.tilde(hooks(for: .codex).settingsURL))
        alert.addButton(withTitle: L10n.t("codex.offer.connect"))
        alert.addButton(withTitle: L10n.t("usage.offer.notNow"))
        NSApp.bringPinchForward()
        guard alert.runModal() == .alertFirstButtonReturn else { return preferencesStore.update { $0.codexOfferDismissed = true } }
        let result = NSAlert()
        if settingsModel.installHooks(for: .codex) {
            result.messageText = L10n.t("codex.trust.title")
            result.informativeText = TrustSteps.text
            result.addButton(withTitle: L10n.t("codex.trust.copy"))
            result.addButton(withTitle: L10n.t("codex.trust.later")).keyEquivalent = "\u{1b}"
            if result.runModal() == .alertFirstButtonReturn { TrustSteps.copyCommand() }
            return
        } else {
            result.alertStyle = .warning
            result.messageText = settingsModel.messages[.codex] ?? ""
        }
        result.runModal()
    }

    /// Worth offering: Codex is here, Pinch isn't connected to it, and the person hasn't said "Not Now".
    var offersCodex: Bool { !uses(.codex) && !preferences.codexOfferDismissed && hooks(for: .codex).toolFound }

    func checkHealth() {
        lastHealthCheck = Date()
        health.check(hooks)
        codexHealth.check(hooks(for: .codex), trust: codex.trust)
        usageInstalled = statusLine.isInstalled
        updateStatusLineConfig()   // e.g. labels in a new language
        refreshUI()
    }

    // MARK: usage (spec §5.11)

    /// Pinch's status line, in the same settings file as the hooks.
    var statusLine: StatusLineSetup { StatusLineSetup(hooks: hooks) }

    /// Reads the status line's latest usage when the file changed, alerts the thresholds it crossed,
    /// and notices a reset limit on time.
    private func pollUsage(now: Date) -> [PresentationCommand] {
        var notices: [UsageNotice] = []
        var changed = false
        let modified = Self.modificationDate(paths.usageFile)
        if modified != usageFileDate {
            usageFileDate = modified
            statusLineUsage = (try? Data(contentsOf: paths.usageFile)).flatMap { try? JSONDecoder().decode(UsageReading.self, from: $0) }
            changed = true
        }
        if usageInstalled, now.timeIntervalSince(lastClaudeStateCheck) >= Self.claudeStateCheckInterval {
            lastClaudeStateCheck = now
            changed = readClaudeState() || changed
        }
        if changed {
            usage = UsageReading.newest(statusLineUsage, commandUsage)
            if usageProblem != .stopped, let at = usageProblemAt, let usage, usage.observedAt > at {
                usageProblem = nil
                usageProblemAt = nil
            }
            if usageInstalled, let usage {
                notices += usageMonitor.observe(usage.current(now: now), session: preferences.sessionThresholds,
                                                weekly: preferences.weeklyThresholds)
            }
        }
        if usageInstalled { notices += usageMonitor.tick(now: now, limitBack: preferences.usageLimitBack) }
        if usageInstalled, usageRefresh.isDue(now: now, newest: usage?.observedAt, interval: preferences.usageRefreshInterval,
                                              userIdle: focus.userIdleSeconds, locked: screensAsleep), !Self.screenLocked {
            refreshUsage()
        }
        // Not paused while idle or locked: the next session starts whenever the last one ends.
        if let at = kickoffRefreshAt, now >= at, !usageRefresh.running {
            kickoffRefreshAt = nil
            refreshUsage()
        }
        if kickoff.isDue(now: now, reading: usage, enabled: preferences.startNextSession && usageInstalled && !usageRefresh.stopped) {
            startNextSession()
        }
        return UsageMonitor.commands(for: notices, prefs: preferences, now: now, sharing: sharing)
    }

    /// What `/usage` last saved, read when Claude Code's state file changes (also after the user types
    /// `/usage` themselves). True when it holds new numbers.
    private func readClaudeState() -> Bool {
        let url = claudeStateURL
        let modified = Self.modificationDate(url)
        guard modified != claudeStateDate else { return false }
        claudeStateDate = modified
        guard let reading = (try? Data(contentsOf: url)).flatMap(UsageReading.parse(claudeState:)), reading != commandUsage else { return false }
        commandUsage = reading
        return true
    }

    private var claudeStateURL: URL {
        URL(fileURLWithPath: ClaudeConfig.statePath(settingsPath: statusLine.settingsURL.path,
                                                    home: FileManager.default.homeDirectoryForCurrentUser.path,
                                                    fileExists: FileManager.default.fileExists(atPath:)))
    }

    private static func modificationDate(_ url: URL) -> Date? {
        (try? FileManager.default.attributesOfItem(atPath: url.path))?[.modificationDate] as? Date
    }

    /// The login window or screen saver is up.
    private static var screenLocked: Bool {
        (CGSessionCopyCurrentDictionary() as? [String: Any])?["CGSSessionScreenIsLocked"] as? Bool ?? false
    }

    /// Runs `claude -p /usage` (the menu's refresh button, or `pollUsage` when the numbers are old).
    /// It takes a few seconds; the next tick reads what it saved.
    func refreshUsage() {
        guard usageInstalled, usageRefresh.begin(now: Date()) else { return }
        updateUsageMenu()
        let known = claudeLocation, statePath = claudeStateURL, directory = paths.root
        let environment = UsageCommand.environment(settingsPath: statusLine.settingsURL.path,
                                                   home: FileManager.default.homeDirectoryForCurrentUser.path,
                                                   fileExists: FileManager.default.fileExists(atPath:))
        Task.detached(priority: .utility) { [weak self] in
            let found = known.flatMap { FileManager.default.isExecutableFile(atPath: $0.executable) ? $0 : nil } ?? ClaudeFinder.find()
            var outcome = UsageRefreshOutcome.failed
            if let found {
                let started = Date()
                let result = await UsageCommandRunner.run(executable: URL(fileURLWithPath: found.executable), path: found.path,
                                                          directory: directory, timeout: UsageCommand.timeout, extra: environment)
                var saved = (try? Data(contentsOf: statePath)).flatMap(UsageReading.parse(claudeState:))
                if saved == nil {   // caught mid-write: once more
                    try? await Task.sleep(for: .milliseconds(300))
                    saved = (try? Data(contentsOf: statePath)).flatMap(UsageReading.parse(claudeState:))
                }
                outcome = UsageCommand.outcome(exitCode: result.exitCode, output: result.output, saved: saved, startedAt: started)
                if outcome != .refreshed {
                    debugLog.info("usage refresh \(outcome.rawValue, privacy: .public): exit \(result.exitCode) \(String(result.output.prefix(200)), privacy: .private)")
                }
            }
            await self?.finishUsageRefresh(outcome, found: found)
        }
    }

    /// Sends Haiku the one-word message that starts the next 5-hour session (`SessionKickoffCommand`), found
    /// and run like `/usage` in `refreshUsage`.
    private func startNextSession() {
        guard kickoff.begin(now: Date()) else { return }
        let known = claudeLocation, directory = paths.root
        let environment = SessionKickoffCommand.environment(settingsPath: statusLine.settingsURL.path,
                                                            home: FileManager.default.homeDirectoryForCurrentUser.path,
                                                            fileExists: FileManager.default.fileExists(atPath:))
        Task.detached(priority: .utility) { [weak self] in
            let found = known.flatMap { FileManager.default.isExecutableFile(atPath: $0.executable) ? $0 : nil } ?? ClaudeFinder.find()
            var sent = false
            if let found {
                let result = await UsageCommandRunner.run(executable: URL(fileURLWithPath: found.executable), arguments: SessionKickoffCommand.arguments,
                                                          path: found.path, directory: directory, timeout: SessionKickoffCommand.timeout,
                                                          extra: environment)
                sent = result.exitCode == 0
                if !sent {
                    debugLog.info("next session start failed: exit \(result.exitCode) \(String(result.output.prefix(200)), privacy: .private)")
                }
            }
            await self?.finishKickoff(sent: sent, found: found)
        }
    }

    /// After a send, `/usage` once Claude Code saves new numbers again, so the next reset is known.
    private func finishKickoff(sent: Bool, found: ClaudeLocator.Found?) {
        let now = Date()
        kickoff.finish(sent: sent, now: now)
        if found != nil { claudeLocation = found }
        if sent { kickoffRefreshAt = now.addingTimeInterval(UsageCommand.claudeSaveInterval + 5) }
    }

    private func finishUsageRefresh(_ outcome: UsageRefreshOutcome, found: ClaudeLocator.Found?) {
        usageRefresh.finish(outcome, now: Date())
        claudeLocation = found   // kept while the file is there (asking the login shell again runs the user's rc files)
        usageProblemAt = outcome == .refreshed ? nil : Date()
        usageProblem = switch outcome {
        case .refreshed: nil
        case .unrecognized: .stopped
        case .failed: found == nil ? .notFound : .failed
        }
        claudeStateDate = nil
        lastClaudeStateCheck = .distantPast
        present([.claude: pollUsage(now: Date())])
    }

    private func updateUsageMenu() {
        usageMenu.reading = usageInstalled ? usage : nil
        usageMenu.refreshing = usageRefresh.running
        usageMenu.problem = usageProblem
    }

    private func updateStatusLineConfig() {
        if usageInstalled { statusLine.update(preferences: preferences) }
    }

    /// Adds Pinch's status line. Returns an error message, or nil once it is in.
    @discardableResult
    func turnOnUsage() -> String? {
        do {
            try statusLine.install(preferences: preferences, hooks: hooks)
            usageInstalled = statusLine.isInstalled
            refreshUI()
            return nil
        } catch {
            return HookSetup.message(for: error)
        }
    }

    @discardableResult
    func turnOffUsage() -> String? {
        do {
            try statusLine.uninstall()
            usageInstalled = statusLine.isInstalled
            usage = nil
            statusLineUsage = nil
            usageFileDate = nil
            refreshUI()
            return nil
        } catch {
            return HookSetup.message(for: error)
        }
    }

    /// The menu's "Turn on usage…": asks first, since it changes Claude Code's settings.
    func offerUsage() {
        let alert = NSAlert()
        alert.messageText = L10n.t("usage.offer.title")
        alert.informativeText = L10n.f("usage.offer.body", (statusLine.settingsURL.path as NSString).abbreviatingWithTildeInPath)
        alert.addButton(withTitle: L10n.t("usage.offer.turnOn"))
        alert.addButton(withTitle: L10n.t("usage.offer.notNow"))
        NSApp.bringPinchForward()
        if alert.runModal() == .alertFirstButtonReturn {
            if let message = turnOnUsage() {
                let failed = NSAlert()
                failed.alertStyle = .warning
                failed.messageText = message
                failed.runModal()
            }
        } else {
            preferencesStore.update { $0.usageOfferDismissed = true }
        }
    }

    static let usagePageURL = URL(string: "https://claude.ai/settings/usage")!

    static let codexUsagePageURL = URL(string: "https://chatgpt.com/codex/settings/usage")!

    func openUsagePage(_ agent: Agent = .claude) {
        NSWorkspace.shared.open(agent == .codex ? Self.codexUsagePageURL : Self.usagePageURL)
    }

    private func applyHotKey() {
        guard registeredHotKey != preferences.hotKey else { return }
        registeredHotKey = preferences.hotKey
        hotKeyAvailable = hotKey.register(preferences.hotKey)
        debugLog.info("hotkey \(self.preferences.hotKey.rawValue, privacy: .public) registered=\(self.hotKeyAvailable, privacy: .public)")
    }

    /// The shortcut: go to the newest session waiting for you. It is acknowledged on arrival, so
    /// pressing again goes to the next one.
    func jumpToNewest() {
        guard let line = newestLine else { return }
        activate(sessionID: line.sessionID)
    }

    /// "Dismiss all": acknowledge every waiting line at once.
    func acknowledgeAll() {
        dismiss(attention.values.flatMap(\.lines))
    }

    private func dismiss(_ lines: [AttentionLine]) {
        var commands: Commands = [:]
        for line in lines { commands.merge(acknowledge(line.sessionID), uniquingKeysWith: +) }
        commands.merge(settleAcknowledged(now: Date()), uniquingKeysWith: +)
        present(commands)
    }

    /// Shown in the menu so the quiet isn't a mystery.
    var isQuietForSharing: Bool { sharing && preferences.quietWhileSharing }

    func setStatusItemHidden(_ hidden: Bool, for agent: Agent) { menuBar?.setHidden(hidden, for: agent) }

    private func setScreensAsleep(_ asleep: Bool) {
        screensAsleep = asleep
        menuBar?.setScreensAsleep(asleep)
        overlays.values.forEach { $0.setScreensAsleep(asleep) }
    }

    private var currentSnapshot: Snapshot {
        Snapshot(store: store, attention: attention[.claude] ?? AttentionCenter(), lastEventAt: health.lastEventAt, usage: usageMonitor,
                 codexAttention: attention[.codex] ?? AttentionCenter(), codexLastEventAt: codexHealth.lastEventAt, codexUsage: codex.monitor)
    }

    /// Writes state.json only when it would change (it used to be rewritten every second).
    private func scheduleSave() {
        guard !saveScheduled, currentSnapshot != lastSaved else { return }
        saveScheduled = true
        DispatchQueue.main.asyncAfter(deadline: .now() + 1) { [weak self] in
            MainActor.assumeIsolated {
                self?.saveScheduled = false
                self?.saveNow()
            }
        }
    }

    func saveNow() {
        guard !isUninstalling else { return }   // the data folder is being deleted
        let snapshot = currentSnapshot
        guard snapshot != lastSaved else { return }
        if (try? snapshot.save(to: paths.stateFile)) != nil { lastSaved = snapshot }
    }

    static func isAlive(_ pid: Int32) -> Bool {
        kill(pid, 0) == 0 || errno == EPERM
    }

    static func tail(of path: String, bytes: Int = transcriptTailBytes) -> String? {
        guard let handle = FileHandle(forReadingAtPath: path) else { return nil }
        defer { try? handle.close() }
        guard let size = try? handle.seekToEnd() else { return nil }
        try? handle.seek(toOffset: size > UInt64(bytes) ? size - UInt64(bytes) : 0)
        guard let data = try? handle.readToEnd() else { return nil }
        return String(decoding: data, as: UTF8.self)
    }
}
