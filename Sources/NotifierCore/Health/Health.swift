import Foundation

/// Whether Claude Code will actually call our hooks, judged from its settings file.
public enum HookHealth: Equatable, Sendable {
    case ok
    case notInstalled
    /// `"disableAllHooks": true` turns every hook off, ours included.
    case disabled
    case unreadable
    /// Codex only: installed, but the person hasn't trusted the hooks yet, so Codex skips them.
    case untrusted
}

public enum HealthCheck {
    public static func evaluate(settings: Data?, command: String, agent: Agent = .claude) -> HookHealth {
        guard let settings else { return .notInstalled }
        guard let root = try? OrderedJSON.parse(settings) else { return .unreadable }
        if root["disableAllHooks"] == .bool(true) { return .disabled }
        return HookInstaller.isInstalled(in: settings, command: command, agent: agent) ? .ok : .notInstalled
    }
}

/// Where Claude Code keeps its settings: `$CLAUDE_CONFIG_DIR/settings.json`, else `~/.claude/settings.json`.
/// The app can't see the user's shell environment, so it asks a login shell once (see the app's locator).
public enum ClaudeConfig {
    public static let probeMarker = "__PINCH_CLAUDE_CONFIG_DIR__="

    public static func settingsPath(configDir: String?, home: String) -> String {
        guard var dir = configDir, !dir.isEmpty else { return home + "/.claude/settings.json" }
        if dir.hasPrefix("~") { dir = home + dir.dropFirst() }
        while dir.count > 1 && dir.hasSuffix("/") { dir.removeLast() }
        return dir + "/settings.json"
    }

    /// The shell prints `<marker><value>` last; banners from rc files come before it.
    public static func parseProbe(_ output: String) -> String? {
        guard let range = output.range(of: probeMarker, options: .backwards) else { return nil }
        let value = output[range.upperBound...].trimmingCharacters(in: .whitespacesAndNewlines)
        return value.isEmpty ? nil : value
    }
}

/// One running app per data root: two would split the spool's events between them.
public final class InstanceLock: @unchecked Sendable {
    private let descriptor: Int32

    private init(descriptor: Int32) {
        self.descriptor = descriptor
    }

    /// nil when another process (or another holder in this process) has the lock.
    public static func acquire(at url: URL) -> InstanceLock? {
        try? FileManager.default.createDirectory(at: url.deletingLastPathComponent(), withIntermediateDirectories: true)
        let fd = open(url.path, O_CREAT | O_RDWR | O_CLOEXEC, 0o644)
        guard fd >= 0 else { return nil }
        guard flock(fd, LOCK_EX | LOCK_NB) == 0 else {
            close(fd)
            return nil
        }
        return InstanceLock(descriptor: fd)
    }

    /// Programs Pinch starts don't get the lock (tests).
    var closesOnExec: Bool { fcntl(descriptor, F_GETFD) & FD_CLOEXEC != 0 }

    public func release() {
        flock(descriptor, LOCK_UN)
        close(descriptor)
    }
}
