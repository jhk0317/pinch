import Foundation

/// When Pinch starts the next 5-hour session itself (Settings › Usage › Start the next session right away):
/// as soon as the session it last saw has ended, so the next one starts at once and the reset after it comes
/// sooner. Always, also while nobody is at the Mac; a sleeping Mac sends when it wakes.
/// (docs/superpowers/specs/2026-12-11-session-kickoff-design.md)
public struct SessionKickoffPolicy: Equatable, Sendable {
    /// The wait after the first failure; it doubles per failure up to `maxBackoff`.
    public static let firstRetry: TimeInterval = 60
    public static let maxBackoff: TimeInterval = 1800
    /// How long after a session's end the send waits: the end is known to the second at best (`/usage` cuts
    /// it), and a message before the real reset lands in the session that is ending and starts nothing.
    public static let afterReset: TimeInterval = 60

    public private(set) var running = false
    public private(set) var failures = 0
    /// When the last send went through.
    public private(set) var lastSent: Date?
    /// The end of the newest session seen in any reading. Kept because `/usage` stops reporting a session once
    /// it has ended, and the send is due for that ended session.
    public private(set) var sessionEnd: Date?
    private var lastAttempt: Date?

    public init() {}

    /// `reading`: the newest usage reading as saved (ended windows included, not `current(now:)`); its session
    /// end is remembered (`sessionEnd`). `enabled`: the setting, usage tracking, and an account with a plan.
    public mutating func isDue(now: Date, reading: UsageReading?, enabled: Bool) -> Bool {
        if let end = reading?.session?.resetsAt, end > sessionEnd ?? .distantPast { sessionEnd = end }
        // No session seen at all: nothing yet, or an API key account, which has none.
        guard enabled, !running, let end = sessionEnd, now.timeIntervalSince(end) >= Self.afterReset else { return false }
        // A week at its limit refuses the message until it resets.
        if let weekly = reading?.weekly, weekly.resetsAt > now, weekly.usedPercentage >= 100 { return false }
        // Sent already for this ended session: wait for a newer one, or until the one the send started is
        // surely over (the `/usage` check after the send didn't bring it).
        if let lastSent, end <= lastSent, now.timeIntervalSince(lastSent) < UsageWindowKind.session.duration {
            return false
        }
        if failures > 0, let lastAttempt {
            let wait = min(Self.firstRetry * pow(2, Double(failures - 1)), Self.maxBackoff)
            if now.timeIntervalSince(lastAttempt) < wait { return false }
        }
        return true
    }

    /// Starts a send; false while one is running.
    public mutating func begin(now: Date) -> Bool {
        guard !running else { return false }
        running = true
        lastAttempt = now
        return true
    }

    /// `sent`: `claude` exited 0. A failure (offline, logged out, timed out) waits before the next try.
    public mutating func finish(sent: Bool, now: Date) {
        running = false
        lastAttempt = now
        if sent {
            failures = 0
            lastSent = now
        } else {
            failures += 1
        }
    }
}

/// The message that starts a session: the user's own `claude` with the smallest model, a one-word prompt and
/// answer, no tools, isolated like `/usage` (no hooks, MCP servers, saved session, prompt history or update)
/// but without its guard model, since this one has to reach a model. The answer is ignored.
public enum SessionKickoffCommand {
    public static let arguments = ["-p", "hi", "--model", "haiku", "--tools", "", "--system-prompt", "Reply with one word.",
                                   "--no-session-persistence", "--strict-mcp-config", "--settings", UsageCommand.settings]
    public static let timeout: TimeInterval = 60

    /// Claude Code's config folder too when it isn't the default, so the send uses the same account.
    public static func environment(settingsPath: String, home: String, fileExists: (String) -> Bool) -> [String: String] {
        var result = ["CLAUDE_CODE_SKIP_PROMPT_HISTORY": "1", "DISABLE_AUTOUPDATER": "1"]
        result["CLAUDE_CONFIG_DIR"] = ClaudeConfig.customConfigDir(settingsPath: settingsPath, home: home, fileExists: fileExists)
        return result
    }
}
