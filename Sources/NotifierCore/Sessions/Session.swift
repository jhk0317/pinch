import Foundation

public enum SessionState: String, Codable, Sendable {
    /// Waiting for the next prompt, nothing pending.
    case idle
    case working
    /// Finished its turn; the user's move. Alerts.
    case done
    /// Waiting for permission or other input. Alerts after the grace period.
    case waiting
    /// Ended its turn with background tasks still running; Claude will resume on its own.
    case backgroundWait
    /// Ended its turn with a `/loop` or scheduled wake-up pending.
    case looping

    public var needsAttention: Bool { self == .done || self == .waiting }
}

public struct Session: Codable, Equatable, Sendable {
    public var id: String
    public var cwd: String
    public var state: SessionState
    public var stateSince: Date
    public var lastEventAt: Date
    public var lastPrompt: String?
    public var waitingDetail: String?
    public var origin: Origin
    /// The tool, when it isn't Claude Code (older saved sessions have none).
    var tool: Agent?
    /// Codex: the last turn that ended.
    var endedTurn: String?
    public var agent: Agent { tool ?? .claude }
    /// The session transcript (JSONL); read to detect Esc and permission denials, and for the title.
    public var transcriptPath: String?
    /// The session's title from its transcript (the Desktop app's name for it, or `/rename`); names it.
    public var title: String?
    /// Claude Code's own title for the session (`ai-title`); names it as `folder · aiTitle` when there is no `title`.
    public var aiTitle: String?
    /// False until the session sends anything besides `SessionStart`. Claude Code keeps pre-warmed
    /// spare sessions alive that only ever send `SessionStart`; they stay out of the menu.
    public var hasActivity = false
    /// The background tasks still running at this session's last `Stop`.
    public var backgroundTaskIDs: [String]?
    /// `backgroundTaskIDs` as they were when the user last typed a prompt. A `Stop` with only these is a
    /// real turn end: Claude isn't waiting for them, e.g. a dev server (spec §3, 2026-12-07).
    public var taskIDsAtPrompt: [String]?

    public init(
        id: String, cwd: String, state: SessionState, stateSince: Date, lastEventAt: Date,
        lastPrompt: String? = nil, waitingDetail: String? = nil, origin: Origin
    ) {
        self.id = id
        self.cwd = cwd
        self.state = state
        self.stateSince = stateSince
        self.lastEventAt = lastEventAt
        self.lastPrompt = lastPrompt
        self.waitingDetail = waitingDetail
        self.origin = origin
    }

    /// Folder name of the working directory, e.g. `eeg-pipeline`.
    public var folderName: String {
        let name = URL(fileURLWithPath: cwd).lastPathComponent
        return name.isEmpty || name == "/" ? cwd : name
    }
}

public enum AlertKind: String, Codable, Sendable {
    case done
    case waiting
}

/// What the store asks the attention policy to do.
public enum StoreEffect: Equatable, Sendable {
    /// Alert for this session at `at` (now, or after the waiting grace period).
    case raise(sessionID: String, kind: AlertKind, at: Date)
    /// Drop any pending or shown alert for this session, silently.
    case retract(sessionID: String)
}
