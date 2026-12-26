import Foundation

/// The coding tool a session belongs to. Saved files and events from before Codex support carry none, which
/// means Claude Code.
public enum Agent: String, Codable, Sendable, CaseIterable, Comparable {
    case claude, codex

    /// Claude first, wherever both show.
    public static func < (lhs: Agent, rhs: Agent) -> Bool { lhs == .claude && rhs == .codex }
}

/// Where Codex keeps its files: `$CODEX_HOME`, else `~/.codex`.
public enum CodexConfig {
    public static let probeMarker = "__PINCH_CODEX_HOME__="

    public static func home(custom: String?, userHome: String) -> String {
        guard var dir = custom, !dir.isEmpty else { return userHome + "/.codex" }
        if dir.hasPrefix("~") { dir = userHome + dir.dropFirst() }
        while dir.count > 1 && dir.hasSuffix("/") { dir.removeLast() }
        return dir
    }

    public static func parseProbe(_ output: String) -> String? {
        guard let range = output.range(of: probeMarker, options: .backwards) else { return nil }
        let value = output[range.upperBound...].trimmingCharacters(in: .whitespacesAndNewlines)
        return value.isEmpty ? nil : value
    }
}

/// What the first line of a Codex transcript (`session_meta`) says about who runs the session.
public enum CodexTranscript {
    /// The line also holds Codex's instructions, tens of kilobytes; this much always covers it.
    public static let headBytes = 512 * 1024

    /// The entrypoint Pinch files the session under: `sdk-codex-exec` for `codex exec` (nobody is at the
    /// keyboard, see `Interactivity`), else `codex-` and the source Codex names (`cli`, `vscode`, …). A
    /// terminal session run by Codex's shared server also says `vscode`; its originator tells. Not a documented
    /// format: nil when it can't be read.
    public static func entrypoint(head: Data) -> String? {
        let line = head.prefix { $0 != 0x0A }
        guard let object = try? JSONSerialization.jsonObject(with: line) as? [String: Any],
              object["type"] as? String == "session_meta", let meta = object["payload"] as? [String: Any],
              let source = meta["source"] as? String else { return nil }
        if meta["originator"] as? String == "codex-tui" { return "codex-cli" }
        return source == "exec" ? "sdk-codex-exec" : "codex-\(source)"
    }

    public static func entrypoint(path: String) -> String? {
        guard let handle = FileHandle(forReadingAtPath: path) else { return nil }
        defer { try? handle.close() }
        return (try? handle.read(upToCount: headBytes)).flatMap(entrypoint(head:))
    }
}

/// Codex's list of thread names, `$CODEX_HOME/session_index.jsonl`: one line per change, the newest last.
/// Not a documented format: no title when it can't be read.
public enum CodexIndex {
    public static func title(for sessionID: String, in tail: String) -> String? {
        for line in tail.split(whereSeparator: \.isNewline).reversed() where line.contains(sessionID) {
            guard let object = try? JSONSerialization.jsonObject(with: Data(line.utf8)) as? [String: Any],
                  object["id"] as? String == sessionID, let name = object["thread_name"] as? String else { continue }
            let flat = PromptText.flat(name)
            if !flat.isEmpty { return flat }
        }
        return nil
    }
}
