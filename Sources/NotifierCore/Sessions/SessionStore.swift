import Foundation

/// All known Claude Code sessions and the rules that move them between states (spec §5.1).
/// Pure: feed events in, get effects out.
public struct SessionStore: Codable, Equatable, Sendable {
    public private(set) var sessions: [String: Session] = [:]

    static let handledEvents: Set<String> = [
        "SessionStart", "UserPromptSubmit", "PreToolUse", "PostToolUse", "PostToolUseFailure",
        "PermissionRequest", "Notification", "Stop", "SessionEnd", "Interrupt",
    ]
    static let inputNotifications: Set<String> = ["elicitation_dialog", "elicitation_url_dialog"]
    /// Claude resumes by itself after a background task with a synthetic prompt that starts like this.
    static let selfResumePrefix = "<task-notification>"
    /// Prompts that Claude Code or another session sent, not the person: they don't name the session.
    static let notTypedPrefixes = [selfResumePrefix, "<cross-session-message"]
    /// How long to wait before alerting for a Stop inside a Stop-hook loop: Claude usually starts the
    /// next round within this time, and that cancels the alert.
    public static let stopHookDelay: TimeInterval = 15

    public init() {}

    public mutating func apply(_ e: HookEvent, waitingGrace: TimeInterval) -> [StoreEffect] {
        guard Interactivity.isInteractive(e.origin), Self.handledEvents.contains(e.event) else { return [] }
        let id = e.sessionID
        let at = Date(timeIntervalSince1970: e.ts)

        if e.event == "SessionEnd" {
            sessions[id] = nil
            return [.retract(sessionID: id)]
        }
        if e.event == "Notification" {
            let type = e.notificationType ?? ""
            guard type == "permission_prompt" || Self.inputNotifications.contains(type) else { return [] }
        }

        // The session's folder is where it started; `cwd` alone would follow Claude's `cd` (an older helper sends only that).
        let folder = e.projectDir ?? e.cwd
        var session = sessions[id] ?? Session(
            id: id, cwd: folder ?? "", state: .idle, stateSince: at, lastEventAt: at, origin: e.origin)
        session.lastEventAt = at
        session.origin = e.origin
        if e.agent == .codex { session.tool = .codex }
        if e.event != "SessionStart" { session.hasActivity = true }
        if let folder { session.cwd = folder }
        if let transcript = e.transcriptPath { session.transcriptPath = transcript }

        var effects: [StoreEffect] = []
        func move(to state: SessionState) {
            guard state != session.state else { return }
            session.state = state
            session.stateSince = at
            if !state.needsAttention { effects.append(.retract(sessionID: id)) }
        }

        if let turn = e.turnID {
            if ["Stop", "Interrupt"].contains(e.event) {
                session.endedTurn = turn
            } else if turn == session.endedTurn, at.timeIntervalSince(session.stateSince) < Self.lateHookWindow {
                // Codex runs its hooks side by side: one from before the end can arrive after it.
                sessions[id] = session
                return []
            }
        }

        switch e.event {
        case "UserPromptSubmit":
            if let prompt = e.prompt, Self.isTyped(prompt) { session.lastPrompt = prompt }
            // A prompt the user typed starts a turn: what runs in the background now is not what this
            // turn will wait for. A self-resume (a task finished) continues the same turn.
            if !(e.prompt?.hasPrefix(Self.selfResumePrefix) ?? false) { session.taskIDsAtPrompt = session.backgroundTaskIDs }
            move(to: .working)
            if effects.isEmpty { effects.append(.retract(sessionID: id)) }
        case "Stop":
            // Tasks that were already running when the user sent this turn's prompt (a dev server) are not
            // what Claude waits for; only a task started during the turn makes the Stop a background wait.
            // A loop wakes up on its own anyway, so it stays "looping" whatever runs in the background.
            session.backgroundTaskIDs = e.backgroundTaskIDs
            let carriedOver = Self.onlyCarriedOver(e.backgroundTaskIDs, since: session.taskIDsAtPrompt)
            if (e.sessionCronCount ?? 0) > 0 {
                move(to: .looping)
            } else if (e.backgroundTaskCount ?? 0) > 0 && !carriedOver {
                move(to: .backgroundWait)
            } else {
                move(to: .done)
                let delay = e.stopHookActive == true ? Self.stopHookDelay : 0
                effects.append(.raise(sessionID: id, kind: .done, at: at.addingTimeInterval(delay)))
            }
        case "PermissionRequest":
            move(to: .waiting)
            session.waitingDetail = e.toolName
            // CLI sessions send Notification(permission_prompt) only if the prompt is still open after
            // ~6 s, which is the exact signal we want; a quick approval then never alerts, and an approved
            // long-running tool never looks like a wait. Other clients fall back to the grace period.
            if session.agent == .codex || Self.usesGraceForPermissions(e.origin) {
                effects.append(.raise(sessionID: id, kind: .waiting, at: at.addingTimeInterval(waitingGrace)))
            }
        case "Notification":
            if e.notificationType == "permission_prompt" {
                if session.state != .waiting {
                    move(to: .waiting)
                    session.waitingDetail = e.message
                }
                effects.append(.raise(sessionID: id, kind: .waiting, at: at))
            } else {
                move(to: .waiting)
                session.waitingDetail = e.message
                effects.append(.raise(sessionID: id, kind: .waiting, at: at.addingTimeInterval(waitingGrace)))
            }
        case "Interrupt":
            // Codex reports Esc; Claude Code doesn't, so the app reads its transcript instead (`markInterrupted`).
            move(to: .idle)
        case "PostToolUse", "PostToolUseFailure":
            move(to: .working)
        case "PreToolUse":
            // A PreToolUse arrives just before its own PermissionRequest, so it cannot end a wait.
            if session.state != .waiting { move(to: .working) }
        default:
            break   // SessionStart: create if new, otherwise keep state (it also fires on compaction)
        }
        sessions[id] = session
        return effects
    }

    /// A turn that a Stop hook keeps going moves on later than this, and counts as work again.
    static let lateHookWindow: TimeInterval = 1

    static let graceEntrypoints: Set<String> = ["claude-vscode", "claude-desktop"]

    static func usesGraceForPermissions(_ origin: Origin) -> Bool {
        origin.entrypoint.map(graceEntrypoints.contains) ?? false
    }

    /// The user checked a finished session (clicked it, or looked at its tab): it becomes idle.
    /// A waiting session stays waiting until it actually moves on.
    public mutating func acknowledge(_ id: String, now: Date) -> [StoreEffect] {
        guard var session = sessions[id], session.state == .done else { return [] }
        session.state = .idle
        session.stateSince = now
        sessions[id] = session
        return [.retract(sessionID: id)]
    }

    /// Removes sessions whose claude process is gone, and idle sessions with no events for `idleTimeout`.
    /// An unacknowledged `done` session is kept even if its process exited (the Desktop app may end it
    /// after each turn); once acknowledged it is idle and goes on the next pass.
    public mutating func prune(now: Date, isAlive: (Int32) -> Bool, idleTimeout: TimeInterval = 86_400) -> [StoreEffect] {
        var effects: [StoreEffect] = []
        for (id, session) in sessions.sorted(by: { $0.key < $1.key }) {
            let dead = session.state != .done && (session.origin.claudePID.map { !isAlive($0) } ?? false)
            let stale = session.state == .idle && now.timeIntervalSince(session.lastEventAt) > idleTimeout
            if dead || stale {
                sessions[id] = nil
                effects.append(.retract(sessionID: id))
            }
        }
        return effects
    }

    /// A background wait with no event for `after` seconds is a finished turn: whatever runs in the
    /// background isn't waking Claude up (spec §3, 2026-12-07). If Claude does move later, the usual
    /// rule takes the session back to working and the alert line goes away silently.
    /// A session whose claude process is gone is left to `prune` (after a reboot it would otherwise stay
    /// "done" with a badge, as an unacknowledged done session outlives its process).
    public mutating func settleBackgroundWaits(now: Date, isAlive: (Int32) -> Bool, after: TimeInterval = 120) -> [StoreEffect] {
        var effects: [StoreEffect] = []
        for (id, session) in sessions.sorted(by: { $0.key < $1.key })
        where session.state == .backgroundWait && now.timeIntervalSince(session.lastEventAt) >= after
            && (session.origin.claudePID.map(isAlive) ?? true) {
            sessions[id]?.state = .done
            sessions[id]?.stateSince = now
            effects.append(.raise(sessionID: id, kind: .done, at: now))
        }
        return effects
    }

    /// True when every running task was already running when the user sent the turn's prompt.
    static func onlyCarriedOver(_ current: [String]?, since previous: [String]?) -> Bool {
        guard let current, let previous, !current.isEmpty else { return false }
        return Set(current).isSubset(of: Set(previous))
    }


    /// Esc and a permission denial send no hook event; the app detects them from the transcript
    /// and calls this. Only a working or waiting session can be interrupted.
    public mutating func markInterrupted(_ id: String, now: Date) -> [StoreEffect] {
        guard var session = sessions[id], session.state == .working || session.state == .waiting else { return [] }
        session.state = .idle
        session.stateSince = now
        sessions[id] = session
        return [.retract(sessionID: id)]
    }

    /// Claude Code moved this session's conversation into another session (it parks an interactive
    /// session into a background job, which resumes it as a fork with a new id). The old process stays
    /// alive to show it, so `prune` alone would keep a second, frozen copy in the menu.
    public mutating func markContinued(_ id: String) -> [StoreEffect] {
        guard sessions.removeValue(forKey: id) != nil else { return [] }
        return [.retract(sessionID: id)]
    }

    /// A prompt with words in it that the person sent (not a task's or another session's message).
    static func isTyped(_ prompt: String) -> Bool {
        !PromptText.flat(prompt).isEmpty && !notTypedPrefixes.contains { prompt.hasPrefix($0) }
    }

    /// Names the session by its title (a transcript's `custom-title`: what the Desktop app calls the
    /// session, or `/rename`). A blank title changes nothing. Returns whether the name changed.
    @discardableResult
    public mutating func setTitle(_ title: String, for id: String) -> Bool {
        let title = PromptText.flat(title)
        guard !title.isEmpty, let session = sessions[id], session.title != title else { return false }
        sessions[id]?.title = title
        return true
    }

    /// Keeps Claude Code's own title for the session (a transcript's `ai-title`). A blank one changes
    /// nothing. Returns whether it changed.
    @discardableResult
    public mutating func setAITitle(_ aiTitle: String, for id: String) -> Bool {
        let aiTitle = PromptText.flat(aiTitle)
        guard !aiTitle.isEmpty, let session = sessions[id], session.aiTitle != aiTitle else { return false }
        sessions[id]?.aiTitle = aiTitle
        return true
    }

    /// The menu's names stay this short whatever the bubble's length: a long name made 1.0.2's menu over 600 pt wide.
    public static let menuNameLength = NameLength.short.characters

    /// The session's title when it has one. Otherwise the folder name, then Claude Code's own title for the
    /// session, or without one the start of the last prompt when another session shares the folder name.
    /// The title, or what follows the folder, is cut at `maxLength` (the menu's length unless given).
    public func displayName(for id: String, maxLength: Int = menuNameLength) -> String {
        guard let session = sessions[id] else { return id }
        if let title = session.title { return PromptText.cut(title, to: maxLength) }
        let name = session.folderName
        if let aiTitle = session.aiTitle { return "\(name) · \(PromptText.cut(aiTitle, to: maxLength))" }
        let shared = sessions.values.contains { $0.id != id && $0.hasActivity && $0.folderName == name }
        guard shared, let prompt = session.lastPrompt.map(PromptText.forName), !prompt.isEmpty else { return name }
        return "\(name) · \(PromptText.cut(prompt, to: maxLength))"
    }

    /// Needs-attention first (newest first), then working, background, looping, idle.
    public var orderedForMenu: [Session] {
        func rank(_ state: SessionState) -> Int {
            switch state {
            case .done, .waiting: return 0
            case .working: return 1
            case .backgroundWait: return 2
            case .looping: return 3
            case .idle: return 4
            }
        }
        return sessions.values.filter(\.hasActivity).sorted {
            let (a, b) = (rank($0.state), rank($1.state))
            if a != b { return a < b }
            if $0.stateSince != $1.stateSince { return $0.stateSince > $1.stateSince }
            return $0.id < $1.id
        }
    }
}

/// Detects an Esc interrupt or a permission denial from the tail of a session transcript (JSONL).
/// Both leave a `user` entry starting with the marker. Meta entries written afterwards are skipped
/// by looking only at the last `user`/`assistant` entry (docs/verification.md).
public enum TranscriptProbe {
    public static let interruptMarker = "[Request interrupted by user"

    /// The session's title: the last `{"type":"custom-title","customTitle":…}` record that names one.
    /// Claude Code writes it again after each turn, so the tail of a long transcript still has it.
    public static func customTitle(tail: String) -> String? {
        lastTitle(type: "custom-title", field: "customTitle", tail: tail)
    }

    /// Claude Code's own title for the session: the last `{"type":"ai-title","aiTitle":…}` record that names
    /// one. It appears after the first prompt and, like `custom-title`, is written again after each turn.
    public static func aiTitle(tail: String) -> String? {
        lastTitle(type: "ai-title", field: "aiTitle", tail: tail)
    }

    private static func lastTitle(type: String, field: String, tail: String) -> String? {
        for line in tail.split(whereSeparator: \.isNewline).reversed() where line.contains("\"\(type)\"") {
            guard let object = try? JSONSerialization.jsonObject(with: Data(line.utf8)) as? [String: Any],
                  object["type"] as? String == type, let title = object[field] as? String
            else { continue }
            let flat = PromptText.flat(title)
            if !flat.isEmpty { return flat }
        }
        return nil
    }

    public static func wasInterrupted(tail: String) -> Bool {
        for line in tail.split(whereSeparator: \.isNewline).reversed() {
            guard let object = try? JSONSerialization.jsonObject(with: Data(line.utf8)) as? [String: Any],
                  let type = object["type"] as? String, type == "user" || type == "assistant"
            else { continue }
            return type == "user" && line.contains(interruptMarker)
        }
        return false
    }

    /// The session this transcript's conversation moved to: its last record is
    /// `{"type":"continued-in","continuedInSessionId":…}` with no message after it.
    public static func continuedIn(tail: String) -> String? {
        for line in tail.split(whereSeparator: \.isNewline).reversed() {
            guard let object = try? JSONSerialization.jsonObject(with: Data(line.utf8)) as? [String: Any],
                  let type = object["type"] as? String else { continue }
            if type == "user" || type == "assistant" { return nil }
            if type == "continued-in" {
                guard let next = object["continuedInSessionId"] as? String, !next.isEmpty else { return nil }
                return next
            }
        }
        return nil
    }
}
