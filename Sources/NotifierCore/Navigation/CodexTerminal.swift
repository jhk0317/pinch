import Foundation

/// A `codex` program running in a terminal.
public struct TerminalProcess: Equatable, Sendable {
    public var pid: Int32
    public var tty: String
    public var cwd: String
    public var environment: [String: String]

    public init(pid: Int32, tty: String, cwd: String, environment: [String: String]) {
        self.pid = pid
        self.tty = tty
        self.cwd = cwd
        self.environment = environment
    }
}

/// Finds the terminal a Codex session shows in when Codex's shared server ran the hook. The server passes on the
/// terminal that first started it, which is usually another tab (docs/verification.md, 2026-12-27).
public enum CodexTerminal {
    /// `known`: where this session was found before. `claimed`: the terminals of other sessions.
    public static func resolve(_ origin: Origin, cwd: String, terminals: [TerminalProcess], claimed: Set<Int32>, known: Origin?) -> Origin {
        guard origin.viaServer == true else { return origin }
        var result = origin
        result.termProgram = nil
        result.itermSessionID = nil
        result.termSessionID = nil
        result.tty = nil
        // VS Code and the ChatGPT app start their own server: the session shows there.
        if let entrypoint = origin.entrypoint, entrypoint != "codex-cli" { return result }
        result.bundleID = nil
        if let known, let pid = known.claudePID, terminals.contains(where: { $0.pid == pid && $0.tty == known.tty }) {
            var kept = known
            kept.entrypoint = origin.entrypoint
            return kept
        }
        let folder = canonical(cwd)
        let here = terminals.filter { canonical($0.cwd) == folder }
        let free = here.filter { !claimed.contains($0.pid) }
        // Its terminal was closed; the server still reports the end of the turn. Keep the process that is gone, so
        // the session goes too: the server's own lives on.
        if let known, known.tty != nil, free.count != 1 {
            var gone = known
            gone.entrypoint = origin.entrypoint
            return gone
        }
        // All taken: one of them moved on to this session (`/new`, `/resume`).
        let matches = free.isEmpty ? here : free
        if matches.count == 1, let match = matches.first {
            result.termProgram = match.environment["TERM_PROGRAM"]
            result.itermSessionID = match.environment["ITERM_SESSION_ID"]
            result.termSessionID = match.environment["TERM_SESSION_ID"]
            result.bundleID = match.environment["__CFBundleIdentifier"]
            result.claudePID = match.pid
            result.tty = match.tty
            return result
        }
        // Several in this folder: the app they all run in, never a guessed tab.
        let apps = Set(matches.map { $0.environment["__CFBundleIdentifier"] })
        if apps.count == 1, let app = apps.first { result.bundleID = app }
        return result
    }

    /// `/tmp` and `/private/tmp` are one folder.
    static func canonical(_ path: String) -> String {
        guard let resolved = realpath(path, nil) else { return path }
        defer { free(resolved) }
        return String(cString: resolved)
    }
}
