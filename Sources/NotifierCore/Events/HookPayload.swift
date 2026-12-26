import Foundation

public enum HookPayloadError: Error, Equatable {
    case notJSON
    case missingField(String)
}

/// Turns the raw JSON a Claude Code hook receives on stdin, plus the hook's environment,
/// into a slim `HookEvent`. Large fields (`tool_input`, `tool_response`, …) are dropped.
public enum HookPayload {
    public static let maxTextLength = 200

    /// `agent`: the tool that ran the hook, from the helper's argument. The environment can't tell: Codex
    /// started inside a Claude Code session inherits Claude's variables, which are ignored for it.
    public static func makeEvent(
        agent: Agent = .claude, viaServer: Bool = false, payload: Data, environment: [String: String], claudePID: Int32?, tty: String?, now: Date
    ) throws -> HookEvent {
        guard let object = try? JSONSerialization.jsonObject(with: payload),
              let fields = object as? [String: Any]
        else { throw HookPayloadError.notJSON }
        guard let sessionID = fields["session_id"] as? String else {
            throw HookPayloadError.missingField("session_id")
        }
        guard let event = fields["hook_event_name"] as? String else {
            throw HookPayloadError.missingField("hook_event_name")
        }
        if agent == .codex {
            return codexEvent(fields, event: event, sessionID: sessionID, environment: environment,
                              pid: claudePID, tty: tty, viaServer: viaServer, now: now)
        }
        let origin = Origin(
            termProgram: environment["TERM_PROGRAM"],
            itermSessionID: environment["ITERM_SESSION_ID"],
            termSessionID: environment["TERM_SESSION_ID"],
            bundleID: environment["__CFBundleIdentifier"],
            entrypoint: environment["CLAUDE_CODE_ENTRYPOINT"],
            attended: attended(environment["CLAUDE_CODE_SESSION_ATTENDED"]),
            claudePID: claudePID,
            tty: tty,
            wtSession: environment["WT_SESSION"],
            wslDistro: environment["PINCH_WSL_DISTRO"],
            wslPID: environment["PINCH_WSL_PID"].flatMap { Int32($0) }
        )
        return HookEvent(
            ts: now.timeIntervalSince1970,
            event: event,
            sessionID: sessionID,
            cwd: fields["cwd"] as? String,
            projectDir: environment["CLAUDE_PROJECT_DIR"].flatMap { $0.isEmpty ? nil : $0 },
            transcriptPath: fields["transcript_path"] as? String,
            prompt: truncated((fields["prompt"] as? String).map(PromptText.withoutInjectedContext)),
            notificationType: fields["notification_type"] as? String,
            message: truncated(fields["message"] as? String),
            toolName: fields["tool_name"] as? String,
            source: fields["source"] as? String,
            reason: fields["reason"] as? String,
            backgroundTaskCount: count(fields["background_tasks"]),
            backgroundTaskIDs: ids(fields["background_tasks"]),
            sessionCronCount: count(fields["session_crons"]),
            stopHookActive: fields["stop_hook_active"] as? Bool,
            origin: origin
        )
    }

    private static func codexEvent(
        _ fields: [String: Any], event: String, sessionID: String, environment: [String: String],
        pid: Int32?, tty: String?, viaServer: Bool, now: Date
    ) -> HookEvent {
        let transcript = fields["transcript_path"] as? String
        return HookEvent(
            ts: now.timeIntervalSince1970,
            event: event,
            sessionID: sessionID,
            cwd: fields["cwd"] as? String,
            transcriptPath: transcript,
            prompt: truncated((fields["prompt"] as? String).map(PromptText.withoutInjectedContext)),
            toolName: fields["tool_name"] as? String,
            source: fields["source"] as? String,
            reason: fields["reason"] as? String,
            stopHookActive: fields["stop_hook_active"] as? Bool,
            agent: .codex,
            turnID: fields["turn_id"] as? String,
            origin: Origin(
                termProgram: environment["TERM_PROGRAM"],
                itermSessionID: environment["ITERM_SESSION_ID"],
                termSessionID: environment["TERM_SESSION_ID"],
                bundleID: environment["__CFBundleIdentifier"],
                entrypoint: transcript.flatMap(CodexTranscript.entrypoint(path:)),
                claudePID: pid,
                tty: tty,
                viaServer: viaServer ? true : nil)
        )
    }

    static func truncated(_ text: String?) -> String? {
        guard let text, text.count > maxTextLength else { return text }
        return String(text.prefix(maxTextLength)) + "…"
    }

    /// `background_tasks` / `session_crons` are arrays today (docs/verification.md);
    /// objects and plain numbers are accepted too so a format change doesn't break counting.
    static func count(_ value: Any?) -> Int? {
        switch value {
        case let array as [Any]: return array.count
        case let dictionary as [String: Any]: return dictionary.count
        case let number as NSNumber: return number.intValue
        default: return nil
        }
    }

    /// The `id` of each `background_tasks` entry; nil unless it is an array whose entries all have one.
    static func ids(_ value: Any?) -> [String]? {
        guard let array = value as? [Any] else { return nil }
        var ids: [String] = []
        for entry in array {
            guard let id = (entry as? [String: Any])?["id"] as? String else { return nil }
            ids.append(id)
        }
        return ids
    }

    static func attended(_ raw: String?) -> Bool? {
        switch raw {
        case "1": return true
        case "0": return false
        default: return nil
        }
    }
}
