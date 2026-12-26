import AppKit
import NotifierCore

/// Finds `codex` like `ClaudeFinder` finds `claude`; the ChatGPT app carries a copy too.
enum CodexFinder {
    static func find() -> ClaudeLocator.Found? {
        let files = FileManager.default
        let shell = ProcessInfo.processInfo.environment["SHELL"] ?? "/bin/zsh"
        let output = ClaudeConfigLocator.run(shell, ["-l", "-i", "-c", ClaudeLocator.probeScript(for: "codex")], timeout: 5)
        if let output, let found = ClaudeLocator.parseProbe(output), files.isExecutableFile(atPath: found.executable) { return found }
        let path = output.flatMap(ClaudeLocator.probedPath) ?? "/opt/homebrew/bin:/usr/local/bin:/usr/bin:/bin:/usr/sbin:/sbin"
        return places.first { files.isExecutableFile(atPath: $0) }.map { ClaudeLocator.Found(executable: $0, path: path) }
    }

    static var places: [String] {
        ["\(FileManager.default.homeDirectoryForCurrentUser.path)/.local/bin/codex", "/opt/homebrew/bin/codex", "/usr/local/bin/codex",
         "/Applications/ChatGPT.app/Contents/Resources/codex-cli/CodexCLI.app/Contents/MacOS/codex"]
    }

    /// `CODEX_HOME` from launchd or the login shell, when it is set.
    static func detectHome() -> String? {
        if let dir = ClaudeConfigLocator.run("/bin/launchctl", ["getenv", "CODEX_HOME"])?
            .trimmingCharacters(in: .whitespacesAndNewlines), !dir.isEmpty { return dir }
        let shell = ProcessInfo.processInfo.environment["SHELL"] ?? "/bin/zsh"
        return ClaudeConfigLocator.run(shell, ["-l", "-i", "-c", "printf '\(CodexConfig.probeMarker)%s' \"$CODEX_HOME\""])
            .flatMap(CodexConfig.parseProbe)
    }
}

/// What Pinch asks Codex itself (`CodexServer`): its usage, and whether it trusts Pinch's hooks yet.
@MainActor
final class CodexLink {
    /// How often to ask while the person hasn't trusted the hooks: often right after connecting, then rarely.
    static let trustInterval: TimeInterval = 15, trustPatience: TimeInterval = 600, trustSlowInterval: TimeInterval = 300

    private(set) var usage: UsageReading?
    private(set) var trust = CodexTrust.unknown
    let menu = UsageMenuState()
    var monitor = UsageMonitor()
    var onChange: (() -> Void)?
    private var policy = UsageRefreshPolicy()
    private var location: ClaudeLocator.Found?
    private var connectedAt: Date?
    private var asked = false
    private var fresh = false

    /// The hooks were just installed: Codex skips them until they are trusted.
    func connected(now: Date) {
        trust = .untrusted
        connectedAt = now
        asked = false
    }

    /// Codex ran one of the hooks. True when that is news.
    func heard() -> Bool {
        guard trust != .trusted else { return false }
        trust = .trusted
        return true
    }

    func forget() {
        usage = nil
        trust = .unknown
        updateMenu(problem: nil)
    }

    func tick(now: Date, hooks: HookSetup, preferences: AppPreferences, userIdle: TimeInterval, locked: Bool) -> [UsageNotice] {
        let wantsUsage = preferences.codexUsage
        if !wantsUsage, usage != nil {
            usage = nil
            updateMenu(problem: nil)
        }
        var due = wantsUsage && policy.isDue(now: now, newest: usage?.observedAt, interval: preferences.usageRefreshInterval, userIdle: userIdle, locked: locked)
        if !asked { due = true }
        if trust == .untrusted, !locked {
            let patient = now.timeIntervalSince(connectedAt ?? .distantPast) > Self.trustPatience
            due = due || now.timeIntervalSince(policy.lastAttempt ?? .distantPast) >= (patient ? Self.trustSlowInterval : Self.trustInterval)
        }
        if due { refresh(hooks: hooks, wantsUsage: wantsUsage) }
        guard wantsUsage else { return [] }
        var notices: [UsageNotice] = []
        if fresh, let usage {
            fresh = false
            notices += monitor.observe(usage.current(now: now), session: preferences.sessionThresholds, weekly: preferences.weeklyThresholds)
        }
        return notices + monitor.tick(now: now, limitBack: preferences.usageLimitBack)
    }

    func refresh(hooks: HookSetup, wantsUsage: Bool) {
        guard policy.begin(now: Date()) else { return }
        asked = true
        updateMenu(problem: menu.problem)
        let known = location, command = hooks.command
        let home = hooks.settingsURL.deletingLastPathComponent().path
        let custom = home == CodexConfig.home(custom: nil, userHome: FileManager.default.homeDirectoryForCurrentUser.path) ? nil : home
        let version = Bundle.main.object(forInfoDictionaryKey: "CFBundleShortVersionString") as? String ?? "0"
        Task.detached(priority: .utility) { [weak self] in
            let found = known.flatMap { FileManager.default.isExecutableFile(atPath: $0.executable) ? $0 : nil } ?? CodexFinder.find()
            var reply: CodexServer.Reply?
            if let found {
                reply = await CodexServer.query(executable: found.executable, path: found.path, codexHome: custom, command: command, version: version)
            }
            await self?.finish(reply, found: found, wantsUsage: wantsUsage)
        }
    }

    private func finish(_ reply: CodexServer.Reply?, found: ClaudeLocator.Found?, wantsUsage: Bool) {
        location = found
        // Without usage (signed out, an API key), the next tries wait longer, like Claude's.
        policy.finish(reply?.usage != nil || !wantsUsage ? .refreshed : .failed, now: Date())
        if let trust = reply?.trust, trust != .unknown { self.trust = trust }
        if wantsUsage, let usage = reply?.usage {
            self.usage = usage
            fresh = true
        }
        updateMenu(problem: !wantsUsage || reply?.usage != nil ? nil : found == nil ? .notFound : .failed)
        onChange?()
    }

    private func updateMenu(problem: UsageRefreshProblem?) {
        menu.reading = usage
        menu.refreshing = policy.running
        menu.problem = problem
    }
}
