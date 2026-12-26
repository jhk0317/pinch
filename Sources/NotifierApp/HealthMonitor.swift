import AppKit
import NotifierCore
import Observation

/// Is the hook path alive? Tracks the last event of any kind, the last one from a real session, the
/// state of Claude Code's settings file, and the onboarding self-test. Observable for the UI.
@MainActor
@Observable
final class HealthMonitor {
    enum SelfTest: Equatable { case idle, running, passed, failed }

    static let selfTestSessionID = "__selftest__"

    var lastEventAt: Date?
    var lastInteractiveEventAt: Date?
    var hookHealth: HookHealth = .ok
    var selfTest: SelfTest = .idle

    /// Hooks waiting for the person's trust aren't broken: there is a step left.
    var isHealthy: Bool { hookHealth == .ok || hookHealth == .untrusted }

    /// Called for every drained event.
    func record(_ events: [HookEvent], now: Date) {
        guard !events.isEmpty else { return }
        lastEventAt = now
        if events.contains(where: { $0.sessionID == Self.selfTestSessionID }) { selfTest = .passed }
        if events.contains(where: { $0.sessionID != Self.selfTestSessionID && Interactivity.isInteractive($0.origin) }) {
            lastInteractiveEventAt = now
        }
    }

    func check(_ hooks: HookSetup, trust: CodexTrust = .unknown) {
        var found = HealthCheck.evaluate(settings: try? SettingsFile(url: hooks.settingsURL).read(), command: hooks.command, agent: hooks.agent)
        if found == .ok, trust == .untrusted { found = .untrusted }
        if found == .ok, trust == .disabled { found = .disabled }
        if hookHealth != found { hookHealth = found }
    }

    /// Runs the installed helper the way Claude Code would, with an event the app recognises but the
    /// session store ignores (non-interactive). Passes when that event comes back through the spool.
    func runSelfTest(_ hooks: HookSetup) {
        selfTest = .running
        let payload = #"{"session_id":"\#(Self.selfTestSessionID)","hook_event_name":"SessionStart","source":"selftest"}"#
        let process = Process()
        process.executableURL = hooks.paths.hookExecutable
        process.arguments = hooks.agent == .codex ? ["codex"] : []
        var environment = ProcessInfo.processInfo.environment
        environment["CLAUDE_CODE_ENTRYPOINT"] = "sdk-selftest"
        process.environment = environment
        let input = Pipe()
        process.standardInput = input
        do {
            try process.run()
            input.fileHandleForWriting.write(Data(payload.utf8))
            try input.fileHandleForWriting.close()
        } catch {
            selfTest = .failed
            return
        }
        DispatchQueue.main.asyncAfter(deadline: .now() + 4) { [weak self] in
            MainActor.assumeIsolated {
                if self?.selfTest == .running { self?.selfTest = .failed }
            }
        }
    }
}

/// Finds `CLAUDE_CONFIG_DIR`, which a menu-bar app can't see directly: asks launchd, then the user's
/// login shell (3 s limit, rc-file banners ignored via a marker).
enum ClaudeConfigLocator {
    static func detectSettingsPath() async -> String? {
        let home = FileManager.default.homeDirectoryForCurrentUser.path
        if let dir = run("/bin/launchctl", ["getenv", "CLAUDE_CONFIG_DIR"])?.trimmingCharacters(in: .whitespacesAndNewlines), !dir.isEmpty {
            return ClaudeConfig.settingsPath(configDir: dir, home: home)
        }
        let shell = ProcessInfo.processInfo.environment["SHELL"] ?? "/bin/zsh"
        let script = "printf '\(ClaudeConfig.probeMarker)%s' \"$CLAUDE_CONFIG_DIR\""
        if let output = run(shell, ["-l", "-i", "-c", script]), let dir = ClaudeConfig.parseProbe(output) {
            return ClaudeConfig.settingsPath(configDir: dir, home: home)
        }
        return nil
    }

    static func run(_ path: String, _ arguments: [String], timeout: TimeInterval = 3) -> String? {
        let process = Process()
        process.executableURL = URL(fileURLWithPath: path)
        process.arguments = arguments
        let output = Pipe()
        process.standardOutput = output
        process.standardError = FileHandle.nullDevice
        process.standardInput = FileHandle.nullDevice
        guard (try? process.run()) != nil else { return nil }
        let deadline = Date().addingTimeInterval(timeout)
        while process.isRunning && Date() < deadline { usleep(50_000) }
        if process.isRunning {   // an interactive shell ignores SIGTERM
            kill(process.processIdentifier, SIGKILL)
            return nil
        }
        return String(decoding: output.fileHandleForReading.readDataToEndOfFile(), as: UTF8.self)
    }
}
