import Foundation

/// Where a Claude Code session runs, as seen from inside its hook process.
/// Used to jump back to the session and to tell interactive sessions from `claude -p`/SDK runs.
public struct Origin: Codable, Equatable, Sendable {
    public var termProgram: String?
    public var itermSessionID: String?
    public var termSessionID: String?
    public var bundleID: String?
    public var entrypoint: String?
    /// `CLAUDE_CODE_SESSION_ATTENDED`: true for a person at the keyboard, false for `-p`.
    public var attended: Bool?
    public var claudePID: Int32?
    public var tty: String?
    /// Windows (Windows spec §6.2): `WT_SESSION` when the session runs in Windows Terminal.
    public var wtSession: String?
    /// Windows: the WSL distro and the Linux PID of `claude` when the session runs inside WSL.
    public var wslDistro: String?
    public var wslPID: Int32?
    /// Codex: the hook ran in a Codex app server, not in the terminal the session shows in (`CodexTerminal`).
    public var viaServer: Bool?

    public init(
        termProgram: String? = nil, itermSessionID: String? = nil, termSessionID: String? = nil,
        bundleID: String? = nil, entrypoint: String? = nil, attended: Bool? = nil,
        claudePID: Int32? = nil, tty: String? = nil,
        wtSession: String? = nil, wslDistro: String? = nil, wslPID: Int32? = nil,
        viaServer: Bool? = nil
    ) {
        self.termProgram = termProgram
        self.itermSessionID = itermSessionID
        self.termSessionID = termSessionID
        self.bundleID = bundleID
        self.entrypoint = entrypoint
        self.attended = attended
        self.claudePID = claudePID
        self.tty = tty
        self.wtSession = wtSession
        self.wslDistro = wslDistro
        self.wslPID = wslPID
        self.viaServer = viaServer
    }

    enum CodingKeys: String, CodingKey {
        case termProgram = "term_program"
        case itermSessionID = "iterm_session_id"
        case termSessionID = "term_session_id"
        case bundleID = "bundle_id"
        case entrypoint
        case attended
        case claudePID = "claude_pid"
        case tty
        case wtSession = "wt_session"
        case wslDistro = "wsl_distro"
        case wslPID = "wsl_pid"
        case viaServer = "via_server"
    }
}

/// One slimmed hook event in the spool (schema v1, documented in docs/event-schema.md).
public struct HookEvent: Codable, Equatable, Sendable {
    public static let schemaVersion = 1

    public var v: Int
    /// Unix seconds when the hook ran.
    public var ts: Double
    /// `hook_event_name`, verbatim.
    public var event: String
    public var sessionID: String
    /// The working directory now: follows Claude's `cd`.
    public var cwd: String?
    /// `CLAUDE_PROJECT_DIR`: the folder the session started in. Stays put when Claude runs `cd`.
    public var projectDir: String?
    public var transcriptPath: String?
    public var prompt: String?
    public var notificationType: String?
    public var message: String?
    public var toolName: String?
    public var source: String?
    public var reason: String?
    public var backgroundTaskCount: Int?
    /// The `id` of each running background task, in order (nil when any has no id). The store compares
    /// them with the last turn end's to spot tasks Claude isn't waiting for, like a dev server.
    public var backgroundTaskIDs: [String]?
    public var sessionCronCount: Int?
    /// `Stop.stop_hook_active`: this Stop comes from Claude continuing because a Stop hook blocked.
    public var stopHookActive: Bool?
    /// The tool whose hook this is; none from a helper older than Codex support, or for Claude Code.
    public var agent: Agent?
    /// Codex: the turn this belongs to.
    public var turnID: String?
    public var origin: Origin

    public init(
        v: Int = HookEvent.schemaVersion, ts: Double, event: String, sessionID: String,
        cwd: String? = nil, projectDir: String? = nil, transcriptPath: String? = nil, prompt: String? = nil,
        notificationType: String? = nil, message: String? = nil, toolName: String? = nil,
        source: String? = nil, reason: String? = nil, backgroundTaskCount: Int? = nil,
        backgroundTaskIDs: [String]? = nil, sessionCronCount: Int? = nil, stopHookActive: Bool? = nil, agent: Agent? = nil, turnID: String? = nil,
        origin: Origin = Origin()
    ) {
        self.v = v
        self.ts = ts
        self.event = event
        self.sessionID = sessionID
        self.cwd = cwd
        self.projectDir = projectDir
        self.transcriptPath = transcriptPath
        self.prompt = prompt
        self.notificationType = notificationType
        self.message = message
        self.toolName = toolName
        self.source = source
        self.reason = reason
        self.backgroundTaskCount = backgroundTaskCount
        self.backgroundTaskIDs = backgroundTaskIDs
        self.sessionCronCount = sessionCronCount
        self.stopHookActive = stopHookActive
        self.agent = agent
        self.turnID = turnID
        self.origin = origin
    }

    enum CodingKeys: String, CodingKey {
        case v, ts, event
        case sessionID = "session_id"
        case cwd
        case projectDir = "project_dir"
        case transcriptPath = "transcript_path"
        case prompt
        case notificationType = "notification_type"
        case message
        case toolName = "tool_name"
        case source, reason
        case backgroundTaskCount = "background_task_count"
        case backgroundTaskIDs = "background_task_ids"
        case sessionCronCount = "session_cron_count"
        case stopHookActive = "stop_hook_active"
        case agent, origin
        case turnID = "turn_id"
    }
}
