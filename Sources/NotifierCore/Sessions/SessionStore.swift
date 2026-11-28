import Foundation

/// All known Claude Code sessions and the rules that move them between states (spec §5.1).
/// Pure: feed events in, get effects out.
public struct SessionStore: Codable, Equatable, Sendable {
    public private(set) var sessions: [String: Session] = [:]

    static let handledEvents: Set<String> = [
        "SessionStart", "UserPromptSubmit", "PreToolUse", "PostToolUse", "PostToolUseFailure",
        "PermissionRequest", "Notification", "Stop", "SessionEnd",
    ]
    static let inputNotifications: Set<String> = ["elicitation_dialog", "elicitation_url_dialog"]
    /// Claude resumes by itself after a background task with a synthetic prompt that starts like this.
    static let selfResumePrefix = "<task-notification>"
    static let namePromptLength = 20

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

        var session = sessions[id] ?? Session(
            id: id, cwd: e.cwd ?? "", state: .idle, stateSince: at, lastEventAt: at, origin: e.origin)
        session.lastEventAt = at
        session.origin = e.origin
        if e.event != "SessionStart" { session.hasActivity = true }
        if let cwd = e.cwd { session.cwd = cwd }
        if let transcript = e.transcriptPath { session.transcriptPath = transcript }

        var effects: [StoreEffect] = []
        func move(to state: SessionState) {
            guard state != session.state else { return }
            session.state = state
            session.stateSince = at
            if !state.needsAttention { effects.append(.retract(sessionID: id)) }
        }

        switch e.event {
        case "UserPromptSubmit":
            if let prompt = e.prompt, !prompt.hasPrefix(Self.selfResumePrefix) { session.lastPrompt = prompt }
            move(to: .working)
            if effects.isEmpty { effects.append(.retract(sessionID: id)) }
        case "Stop":
            if (e.backgroundTaskCount ?? 0) > 0 {
                move(to: .backgroundWait)
            } else if (e.sessionCronCount ?? 0) > 0 {
                move(to: .looping)
            } else {
                move(to: .done)
                effects.append(.raise(sessionID: id, kind: .done, at: at))
            }
        case "PermissionRequest":
            move(to: .waiting)
            session.waitingDetail = e.toolName
            effects.append(.raise(sessionID: id, kind: .waiting, at: at.addingTimeInterval(waitingGrace)))
        case "Notification":
            if e.notificationType == "permission_prompt" {
                if session.state != .waiting {
                    move(to: .waiting)
                    session.waitingDetail = e.message
                    effects.append(.raise(sessionID: id, kind: .waiting, at: at))
                }
            } else {
                move(to: .waiting)
                session.waitingDetail = e.message
                effects.append(.raise(sessionID: id, kind: .waiting, at: at.addingTimeInterval(waitingGrace)))
            }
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

    /// Removes sessions whose claude process is gone, and idle sessions with no events for `idleTimeout`.
    public mutating func prune(now: Date, isAlive: (Int32) -> Bool, idleTimeout: TimeInterval = 86_400) -> [StoreEffect] {
        var effects: [StoreEffect] = []
        for (id, session) in sessions.sorted(by: { $0.key < $1.key }) {
            let dead = session.origin.claudePID.map { !isAlive($0) } ?? false
            let stale = session.state == .idle && now.timeIntervalSince(session.lastEventAt) > idleTimeout
            if dead || stale {
                sessions[id] = nil
                effects.append(.retract(sessionID: id))
            }
        }
        return effects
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

    /// Folder name, plus the start of the last prompt when another session shares the folder name.
    public func displayName(for id: String) -> String {
        guard let session = sessions[id] else { return id }
        let name = session.folderName
        let shared = sessions.values.contains { $0.id != id && $0.hasActivity && $0.folderName == name }
        guard shared, let prompt = session.lastPrompt?.trimmingCharacters(in: .whitespacesAndNewlines),
              !prompt.isEmpty
        else { return name }
        let flat = prompt.replacingOccurrences(of: "\n", with: " ")
        return "\(name) · \(flat.prefix(Self.namePromptLength))"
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

    public static func wasInterrupted(tail: String) -> Bool {
        for line in tail.split(whereSeparator: \.isNewline).reversed() {
            guard let object = try? JSONSerialization.jsonObject(with: Data(line.utf8)) as? [String: Any],
                  let type = object["type"] as? String, type == "user" || type == "assistant"
            else { continue }
            return type == "user" && line.contains(interruptMarker)
        }
        return false
    }
}
