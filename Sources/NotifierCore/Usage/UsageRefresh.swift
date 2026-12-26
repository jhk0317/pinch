import Foundation

/// What one `/usage` run came to.
public enum UsageRefreshOutcome: String, Codable, Equatable, Sendable {
    /// It printed usage and Claude Code saved new numbers.
    case refreshed
    /// Not logged in, offline, timed out, or no new numbers: try again later, waiting longer each time.
    case failed
    /// It printed something that isn't usage (a model's answer, an API-key account's cost view):
    /// automatic runs stop until a manual refresh works, so Pinch can never use the plan on its own.
    case unrecognized
}

/// When Pinch runs `claude -p /usage` on its own. Claude Code's status line already confirms the
/// numbers after every response, so a run is due only when they're older than the interval, while
/// someone is at the Mac (usage elsewhere shows up within a minute of coming back).
public struct UsageRefreshPolicy: Equatable, Sendable {
    /// No automatic runs after this long without keyboard or mouse input.
    public static let idlePause: TimeInterval = 300
    /// The longest wait after failures (the interval doubles per failure up to this).
    public static let maxBackoff: TimeInterval = 1800
    public static let intervals: [TimeInterval] = [60, 300, 600]
    public static let defaultInterval: TimeInterval = 60

    /// A saved interval as one of the choices in Settings (0 or less: off).
    public static func normalizedInterval(_ seconds: TimeInterval) -> TimeInterval {
        guard seconds > 0 else { return 0 }
        return intervals.min { abs($0 - seconds) < abs($1 - seconds) } ?? defaultInterval
    }

    public private(set) var running = false
    public private(set) var lastAttempt: Date?
    public private(set) var failures = 0
    public private(set) var stopped = false

    public init() {}

    /// `newest`: when the shown numbers were last confirmed. `interval` 0 means off.
    public func isDue(now: Date, newest: Date?, interval: TimeInterval, userIdle: TimeInterval, locked: Bool) -> Bool {
        guard interval > 0, !running, !stopped, !locked, userIdle < Self.idlePause else { return false }
        if let newest, now.timeIntervalSince(newest) < interval { return false }
        guard let lastAttempt else { return true }
        let wait = failures == 0 ? interval : min(interval * pow(2, Double(failures)), Self.maxBackoff)
        return now.timeIntervalSince(lastAttempt) >= wait
    }

    /// Starts a run (automatic or the refresh button); false while one is running.
    public mutating func begin(now: Date) -> Bool {
        guard !running else { return false }
        running = true
        lastAttempt = now
        return true
    }

    public mutating func finish(_ outcome: UsageRefreshOutcome, now: Date) {
        running = false
        lastAttempt = now
        switch outcome {
        case .refreshed: failures = 0; stopped = false
        case .failed: failures += 1
        case .unrecognized: failures += 1; stopped = true
        }
    }
}

/// `claude -p /usage`, run the way Pinch runs it: the user's own Claude Code, no hooks, MCP servers,
/// saved session or prompt history, and a model name that doesn't exist, so the run can only ever
/// answer locally. `/usage` is answered by Claude Code itself and saves what it fetched in its state
/// file, which `UsageReading.parse(claudeState:)` reads.
public enum UsageCommand {
    public static let guardModel = "pinch-usage-only"
    public static let settings = #"{"disableAllHooks":true,"autoMemoryEnabled":false}"#
    public static let arguments = ["-p", "/usage", "--model", guardModel, "--no-session-persistence",
                                   "--strict-mcp-config", "--settings", settings]
    /// No prompt history; Claude Code's background calls to its small model hit the guard too; no
    /// update starts inside a 3-second run.
    public static let environment = [
        "CLAUDE_CODE_SKIP_PROMPT_HISTORY": "1",
        "ANTHROPIC_DEFAULT_HAIKU_MODEL": guardModel,
        "ANTHROPIC_SMALL_FAST_MODEL": guardModel,
        "DISABLE_AUTOUPDATER": "1",
    ]

    /// The environment for a run: Claude Code's config folder too when it isn't the default, so the
    /// run uses the same account and saves into the state file Pinch reads (`ClaudeConfig.statePath`).
    public static func environment(settingsPath: String, home: String, fileExists: (String) -> Bool) -> [String: String] {
        var result = environment
        result["CLAUDE_CONFIG_DIR"] = ClaudeConfig.customConfigDir(settingsPath: settingsPath, home: home, fileExists: fileExists)
        return result
    }
    public static let timeout: TimeInterval = 30
    /// What every plan line of `/usage` prints ("Current session: 8% used · resets …").
    public static let usageMarker = "% used"
    /// Claude Code saves what `/usage` fetched at most this often: younger saved numbers stay as they are.
    public static let claudeSaveInterval: TimeInterval = 60

    /// `saved`: Claude Code's state file read after the run. It must hold numbers this run fetched, or
    /// numbers under a minute old when it started, which Claude Code keeps (`claudeSaveInterval`).
    public static func outcome(exitCode: Int32, output: String, saved: UsageReading?, startedAt: Date) -> UsageRefreshOutcome {
        guard exitCode == 0 else { return .failed }
        guard output.contains(usageMarker) else { return .unrecognized }
        guard let saved, startedAt.timeIntervalSince(saved.observedAt) < claudeSaveInterval else { return .failed }
        return .refreshed
    }
}

extension ClaudeConfig {
    /// The folder Claude Code was given as `CLAUDE_CONFIG_DIR`, or nil for the default. The settings
    /// file's folder counts only when it holds Claude Code's state file (`.claude.json`), which Claude
    /// Code keeps there in that case: a project's `.claude` folder or the target of a symlinked
    /// `~/.claude` doesn't, and must not get another account or a new state file.
    public static func customConfigDir(settingsPath: String, home: String, fileExists: (String) -> Bool) -> String? {
        let dir = (settingsPath as NSString).deletingLastPathComponent
        return fileExists(dir + "/.claude.json") ? dir : nil
    }

    /// Claude Code's state file: `~/.claude.json` by default, inside `CLAUDE_CONFIG_DIR` when that is set.
    public static func statePath(settingsPath: String, home: String, fileExists: (String) -> Bool) -> String {
        (customConfigDir(settingsPath: settingsPath, home: home, fileExists: fileExists) ?? home) + "/.claude.json"
    }
}

/// Where `claude` is and the `PATH` it needs (an npm install runs on `node`). A menu-bar app has
/// neither, so Pinch asks the user's login shell once.
public enum ClaudeLocator {
    public static let marker = "__PINCH_CLAUDE__="

    public struct Found: Equatable, Sendable {
        public var executable: String
        public var path: String
        public init(executable: String, path: String) {
            self.executable = executable
            self.path = path
        }
    }

    /// Prints `<marker><claude>` then `<marker><PATH>`, after anything the rc files print. The file,
    /// not an alias: zsh `whence -p`, bash `type -P`, else `command -v`.
    public static let probeScript = probeScript(for: "claude")

    public static func probeScript(for command: String) -> String { "printf '\\n\(marker)%s\\n\(marker)%s\\n' "
        + "\"$(whence -p \(command) 2>/dev/null || type -P \(command) 2>/dev/null || command -v \(command))\" \"$PATH\"" }

    public static func parseProbe(_ output: String) -> Found? {
        let values = output.components(separatedBy: "\n").filter { $0.hasPrefix(marker) }.map { String($0.dropFirst(marker.count)) }
        guard values.count >= 2, let executable = values[values.count - 2].nilIfEmpty, executable.hasPrefix("/") else { return nil }
        return Found(executable: executable, path: values[values.count - 1])
    }

    /// The login shell's `PATH`, also when `claude` itself wasn't found (an alias), so a fallback
    /// location still runs with the user's `node`.
    public static func probedPath(_ output: String) -> String? {
        let values = output.components(separatedBy: "\n").filter { $0.hasPrefix(marker) }.map { String($0.dropFirst(marker.count)) }
        guard values.count >= 2 else { return nil }
        return values[values.count - 1].nilIfEmpty
    }
}

private extension String {
    var nilIfEmpty: String? { isEmpty ? nil : self }
}

/// Runs a program in its own process group with a time limit, and returns what it printed.
public enum UsageCommandRunner {
    public struct Result: Equatable, Sendable {
        public var exitCode: Int32
        public var output: String
    }

    /// `extra`: added to Pinch's own environment (`UsageCommand.environment(settingsPath:home:)`).
    /// `arguments`: `/usage` unless given (`SessionKickoffCommand.arguments` starts the next session).
    public static func run(executable: URL, arguments: [String] = UsageCommand.arguments, path: String, directory: URL,
                           timeout: TimeInterval, extra: [String: String] = UsageCommand.environment) async -> Result {
        await withCheckedContinuation { continuation in
            DispatchQueue.global(qos: .utility).async {
                continuation.resume(returning: runBlocking(executable: executable, arguments: arguments, path: path, directory: directory,
                                                           timeout: timeout, extra: extra))
            }
        }
    }

    static func runBlocking(executable: URL, arguments: [String], path: String, directory: URL, timeout: TimeInterval,
                            extra: [String: String]) -> Result {
        var environment = ProcessInfo.processInfo.environment
        environment["PATH"] = path
        environment["CLAUDE_CONFIG_DIR"] = nil
        environment.merge(extra) { _, new in new }
        var fileActions: posix_spawn_file_actions_t? = nil
        var attributes: posix_spawnattr_t? = nil
        posix_spawn_file_actions_init(&fileActions)
        posix_spawnattr_init(&attributes)
        defer {
            posix_spawn_file_actions_destroy(&fileActions)
            posix_spawnattr_destroy(&attributes)
        }
        var pipe: [Int32] = [0, 0]
        guard Darwin.pipe(&pipe) == 0 else { return Result(exitCode: -1, output: "") }
        posix_spawn_file_actions_addopen(&fileActions, 0, "/dev/null", O_RDONLY, 0)
        posix_spawn_file_actions_adddup2(&fileActions, pipe[1], 1)
        posix_spawn_file_actions_adddup2(&fileActions, pipe[1], 2)
        posix_spawn_file_actions_addclose(&fileActions, pipe[0])
        posix_spawn_file_actions_addchdir_np(&fileActions, directory.path)
        // Its own process group, so a timeout stops everything it started.
        // Nothing but stdin, stdout and stderr: not the instance lock, not other runs' pipes.
        posix_spawnattr_setflags(&attributes, Int16(POSIX_SPAWN_SETPGROUP | POSIX_SPAWN_CLOEXEC_DEFAULT))
        posix_spawnattr_setpgroup(&attributes, 0)

        let argv: [UnsafeMutablePointer<CChar>?] = ([executable.path] + arguments).map { strdup($0) } + [nil]
        let envp: [UnsafeMutablePointer<CChar>?] = environment.map { strdup("\($0.key)=\($0.value)") } + [nil]
        defer { (argv + envp).forEach { free($0) } }
        var pid: pid_t = 0
        let spawned = posix_spawn(&pid, executable.path, &fileActions, &attributes, argv, envp)
        close(pipe[1])
        guard spawned == 0 else {
            close(pipe[0])
            return Result(exitCode: -1, output: "")
        }

        let reader = PipeReader(descriptor: pipe[0])
        let deadline = Date().addingTimeInterval(timeout)
        var status: Int32 = 0
        var exited = false
        while Date() < deadline {
            if waitpid(pid, &status, WNOHANG) == pid { exited = true; break }
            usleep(50_000)
        }
        if !exited {
            kill(-pid, SIGTERM)
            usleep(300_000)
            kill(-pid, SIGKILL)
            waitpid(pid, &status, 0)
        }
        let output = reader.finish(waitingUpTo: exited ? 2 : 0.2)
        let code: Int32 = exited && (status & 0x7f) == 0 ? (status >> 8) & 0xff : -1
        return Result(exitCode: code, output: output)
    }
}

/// Drains a pipe on its own thread so a chatty program can't block on a full pipe.
private final class PipeReader: @unchecked Sendable {
    private let descriptor: Int32
    private let lock = NSLock()
    private var data = Data()
    private let done = DispatchSemaphore(value: 0)

    init(descriptor: Int32) {
        self.descriptor = descriptor
        Thread.detachNewThread { [self] in
            var buffer = [UInt8](repeating: 0, count: 16_384)
            while true {
                let count = read(descriptor, &buffer, buffer.count)
                if count <= 0 { break }
                lock.lock(); data.append(contentsOf: buffer[0..<count]); lock.unlock()
            }
            close(descriptor)
            done.signal()
        }
    }

    /// What was read; waits a little for the end (a killed group's pipe closes once all are gone).
    func finish(waitingUpTo seconds: TimeInterval) -> String {
        _ = done.wait(timeout: .now() + seconds)
        lock.lock(); defer { lock.unlock() }
        return String(decoding: data, as: UTF8.self)
    }
}
