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
    private(set) var attention = AttentionCenter()
    var presenter: Presenter = LoggingPresenter()
    /// What the user is looking at, refreshed at most once per drain or tick.
    private var focus = FocusSnapshot(frontmostBundleID: nil, itermCurrentSessionUUID: nil, terminalSelectedTTY: nil, userIdleSeconds: 0)
    private let focusReader = FocusReader()
    /// The screen is shared, recorded or mirrored (checked every tick).
    private(set) var sharing = false

    private var statusItem: StatusItemController?
    private(set) var overlay: OverlayController?
    /// Created in `start()`, so a second copy that quits right away never checks for updates.
    private(set) var updater: Updater?
    private let windows = WindowPresenter()
    private lazy var settingsModel = SettingsViewModel(preferences: preferencesStore, health: health, app: self)
    let health = HealthMonitor()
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
            attention = snapshot.attention
            health.lastEventAt = snapshot.lastEventAt
            usageMonitor = snapshot.usage
        }
    }

    func start() {
        let skinURL = resources.appendingPathComponent("Skins/clawd/skin.json")
        if let skin = try? Skin.load(from: skinURL) {
            let statusItem = StatusItemController(skin: skin)
            statusItem.populateMenu = { [weak self] in self?.menu.populate($0) }
            statusItem.menuClosed = { [weak self] in self?.menu.stopAnimating() }
            self.statusItem = statusItem
            let overlay = OverlayController(model: self, skin: skin, soundsDirectory: resources.appendingPathComponent("Sounds"))
            overlay.onSelect = { [weak self] id in self?.activate(sessionID: id) }
            self.overlay = overlay
            presenter = overlay
        } else {
            debugLog.error("could not load skin at \(skinURL.path, privacy: .public)")
        }
        menu.model = self
        preferencesStore.onChange = { [weak self] in
            self?.applyHotKey()
            self?.updateStatusLineConfig()
            self?.refreshUI()
            self?.overlay?.refreshBubble()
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
        present(attention.handle(store.settleBackgroundWaits(now: Date(), isAlive: Self.isAlive), prefs: preferences, now: Date(),
                                 quiet: !afterUpdate, sharing: sharing, isLookingAt: lookingAt))
        if afterUpdate { present(attention.resume(prefs: preferences, now: Date(), sharing: sharing)) }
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

    func drain(quiet: Bool) {
        guard let events = try? EventSpool(directory: paths.events).drain(), !events.isEmpty else { return }
        health.record(events, now: Date())
        let alerting: Set<String> = ["Stop", "PermissionRequest", "Notification"]
        focus = focusReader.read(needTerminalState: !quiet && (attention.hasPendingWork || events.contains { alerting.contains($0.event) }))
        var commands: [PresentationCommand] = []
        for event in events {
            let effects = store.apply(event, waitingGrace: preferences.waitingGrace)
            commands += attention.handle(effects, prefs: preferences, now: Date(), quiet: quiet, sharing: sharing, isLookingAt: lookingAt)
        }
        refreshTitles(events.filter { Self.titleEvents.contains($0.event) }.map(\.sessionID))
        commands += settleAcknowledged(now: Date())
        let rows = store.orderedForMenu.map { "\($0.state.rawValue) \(menuName(for: $0.id))" }
        debugLog.debug("drained \(events.count) events; menu: \(rows, privacy: .public)")
        present(commands)
    }

    private func tick() {
        let now = Date()
        var commands: [PresentationCommand] = []
        sharing = ScreenShareDetector.isActive
        focus = focusReader.read(needTerminalState: attention.hasPendingWork)
        if now.timeIntervalSince(lastHealthCheck) >= Self.healthCheckInterval { checkHealth() }
        let fullPass = now.timeIntervalSince(lastPrune) >= Self.pruneInterval
        if fullPass {
            lastPrune = now
            commands += attention.handle(store.prune(now: now, isAlive: Self.isAlive) + dropContinued(), prefs: preferences, now: now, sharing: sharing, isLookingAt: lookingAt)
            refreshTitles(store.sessions.keys)   // a rename between turns
        }
        commands += attention.handle(detectInterrupts(now: now, fullPass: fullPass), prefs: preferences, now: now, sharing: sharing, isLookingAt: lookingAt)
        // A background wait quiet for 2 minutes is a finished turn (a dev server never wakes Claude up).
        commands += attention.handle(store.settleBackgroundWaits(now: now, isAlive: Self.isAlive), prefs: preferences, now: now, sharing: sharing, isLookingAt: lookingAt)
        commands += attention.tick(prefs: preferences, now: now, sharing: sharing, isLookingAt: lookingAt)
        commands += settleAcknowledged(now: now)
        commands += pollUsage(now: now)
        if let until = preferences.snoozeUntil, now >= until {
            preferencesStore.update { $0.snoozeMode = nil; $0.snoozeUntil = nil }
        }
        present(commands)
        updater?.installIfQuiet(userIdleSeconds: focus.userIdleSeconds, hasPendingWork: attention.hasPendingWork,
                                blocked: isUninstalling, now: now)
    }

    /// Esc and permission denials send no hook event; the transcript shows them (docs/verification.md).
    /// Waiting sessions are checked every tick (a denial must beat the grace alert); working ones on the prune pass.
    private func detectInterrupts(now: Date, fullPass: Bool) -> [StoreEffect] {
        var effects: [StoreEffect] = []
        for session in store.sessions.values {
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
        for session in store.sessions.values {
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
        for id in Set(ids) {
            guard let path = store.sessions[id]?.transcriptPath,
                  let tail = Self.tail(of: path, bytes: Self.titleTailBytes) else { continue }
            if let title = TranscriptProbe.customTitle(tail: tail), store.setTitle(title, for: id) { renamed = true }
            if let aiTitle = TranscriptProbe.aiTitle(tail: tail), store.setAITitle(aiTitle, for: id) { renamed = true }
        }
        if renamed { overlay?.refreshBubble() }
    }

    private func present(_ commands: [PresentationCommand]) {
        if !commands.isEmpty { presenter.perform(commands) }
        overlay?.setRestingMood(ClawdMood.resting(lines: attention.lines, now: Date()))
        refreshUI()
        scheduleSave()
    }

    private var lookingAt: (String) -> Bool {
        { [store, focus] id in store.sessions[id].map { focus.isLookingAt($0.origin, cwd: $0.cwd) } ?? false }
    }

    /// Sessions the user checked (clicked, or looked at) become idle in the store (spec §5.1).
    private func settleAcknowledged(now: Date) -> [PresentationCommand] {
        var commands: [PresentationCommand] = []
        for id in attention.takeAcknowledged() {
            commands += attention.handle(store.acknowledge(id, now: now), prefs: preferences, now: now, sharing: sharing, isLookingAt: lookingAt)
        }
        return commands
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
        var commands = attention.acknowledge(sessionID: sessionID, prefs: preferences, now: Date(), sharing: sharing)
        commands += settleAcknowledged(now: Date())
        present(commands)
    }

    /// A fake finished session, used by onboarding and settings to show what an alert looks like.
    func injectTestAlert(name: String) {
        let event = HookEvent(ts: Date().timeIntervalSince1970, event: "Stop", sessionID: Self.testSessionID,
                              cwd: "/" + name, backgroundTaskCount: 0, sessionCronCount: 0, origin: Origin(entrypoint: "cli"))
        present(attention.handle(store.apply(event, waitingGrace: 0), prefs: preferences, now: Date(), sharing: sharing, isLookingAt: { _ in false }))
    }

    func snooze(_ mode: SnoozeMode, until: Date) {
        preferencesStore.update { $0.snoozeMode = mode; $0.snoozeUntil = until }
        present(attention.tick(prefs: preferences, now: Date(), sharing: sharing, isLookingAt: lookingAt))
    }

    func endSnooze() {
        preferencesStore.update { $0.snoozeMode = nil; $0.snoozeUntil = nil }
        present(attention.tick(prefs: preferences, now: Date(), sharing: sharing, isLookingAt: lookingAt))
    }

    func openSettings(tab: Int? = nil) {
        settingsModel.hooksInstalled = settingsModel.hooks.isInstalled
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
        let files = hooks.uninstallFiles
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

    func refreshUI() {
        let working = store.sessions.values.contains { $0.hasActivity && $0.state == .working }
        statusItem?.update(working: working, badge: attention.badgeCount,
                           sleeping: preferences.stopsJump(at: Date(), sharing: sharing),
                           warning: preferences.onboardingDone && !health.isHealthy)
        statusItem?.setUsage(UsageDisplay.menuBarItems(usageInstalled ? usage : nil, mode: preferences.usageMenuBar,
                                                       figure: preferences.usageMenuBarFigure, now: Date()))
        let label = attention.badgeCount > 0
            ? L10n.f("a11y.statusPending", appName, attention.badgeCount)
            : L10n.f(health.isHealthy ? "a11y.statusIdle" : "a11y.statusBroken", appName)
        statusItem?.setAccessibilityLabel([label, statusItem?.usageDescription].compactMap { $0 }.joined(separator: ", "))
        updateUsageMenu()
    }

    var statusItemAnchor: (rect: NSRect, screen: NSScreen)? { statusItem?.anchor }

    /// Any session still at work: when none is, checking the last alert earns a dance (spec §5.9).
    var isAnySessionWorking: Bool { store.sessions.values.contains { $0.hasActivity && $0.state == .working } }

    /// The bubble's name, as long as Settings › Session name length allows.
    func displayName(for id: String) -> String { store.displayName(for: id, maxLength: preferences.nameLength.characters) }
    /// The menu's name, short whatever that setting is (SessionStore.menuNameLength).
    func menuName(for id: String) -> String { store.displayName(for: id) }

    /// The hook setup for the settings file Claude Code actually reads.
    var hooks: HookSetup { HookSetup(paths: paths, customSettingsPath: preferences.claudeSettingsPath) }

    func checkHealth() {
        lastHealthCheck = Date()
        health.check(hooks)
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
        present(pollUsage(now: Date()))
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

    func openUsagePage() {
        NSWorkspace.shared.open(Self.usagePageURL)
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
        guard let line = attention.newestLine else { return }
        activate(sessionID: line.sessionID)
    }

    /// "Dismiss all": acknowledge every waiting line at once.
    func acknowledgeAll() {
        var commands: [PresentationCommand] = []
        for line in attention.lines {
            commands += attention.acknowledge(sessionID: line.sessionID, prefs: preferences, now: Date(), sharing: sharing)
        }
        commands += settleAcknowledged(now: Date())
        present(commands)
    }

    /// Shown in the menu so the quiet isn't a mystery.
    var isQuietForSharing: Bool { sharing && preferences.quietWhileSharing }

    func setStatusItemHidden(_ hidden: Bool) { statusItem?.setHiddenForJump(hidden) }

    private func setScreensAsleep(_ asleep: Bool) {
        screensAsleep = asleep
        statusItem?.setScreensAsleep(asleep)
        overlay?.setScreensAsleep(asleep)
    }

    private var currentSnapshot: Snapshot {
        Snapshot(store: store, attention: attention, lastEventAt: health.lastEventAt, usage: usageMonitor)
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
