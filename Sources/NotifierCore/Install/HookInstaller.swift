import Foundation

public enum InstallerError: Error, Equatable {
    case invalidJSON
    case unexpectedShape(String)
}

/// Adds and removes this app's entries in a Claude Code settings.json without touching anything
/// else: existing hooks, key order and number formatting stay as they were (spec §6.4).
public enum HookInstaller {
    public static let events = [
        "SessionStart", "UserPromptSubmit", "PreToolUse", "PostToolUse", "PostToolUseFailure",
        "PermissionRequest", "Notification", "Stop", "SessionEnd",
    ]
    public static let matcherEvents: Set<String> = [
        "PreToolUse", "PostToolUse", "PostToolUseFailure", "PermissionRequest", "Notification",
    ]
    /// Every command we install contains this, which is how uninstall finds our entries.
    public static let marker = "/bin/notifier-hook"
    static let timeoutSeconds = "10"

    /// Runs the helper only while it exists, so hooks left behind by an app that was dragged to the
    /// Trash do nothing instead of failing in every session. The path is double-quoted for the shell
    /// (the default root contains a space).
    public static func command(for helper: URL) -> String {
        let quoted = "\"\(marker(for: helper))\""
        return "[ -x \(quoted) ] && \(quoted) || true"
    }

    /// This copy's helper path as it appears inside its commands: what uninstall looks for, so another
    /// copy's hooks (a dev build, a second install) are left alone.
    public static func marker(for helper: URL) -> String {
        var escaped = ""
        for character in helper.path {
            if "\"\\$`".contains(character) { escaped.append("\\") }
            escaped.append(character)
        }
        return escaped
    }

    /// True when this copy's hooks are installed in an older command form that should be rewritten.
    public static func needsUpgrade(in settings: Data, helper: URL) -> Bool {
        guard let root = try? OrderedJSON.parse(settings), case let .object(events)? = root["hooks"] else { return false }
        let ours = marker(for: helper), current = command(for: helper)
        for (_, value) in events {
            guard case let .array(groups) = value else { continue }
            for group in groups {
                guard case let .array(entries)? = group["hooks"] else { continue }
                for entry in entries {
                    if case let .string(command)? = entry["command"], command.contains(ours), command != current { return true }
                }
            }
        }
        return false
    }

    public static func install(into settings: Data?, command: String) throws -> Data {
        var root = try stripped(load(settings), marker: marker)
        var hooks = root["hooks"] ?? .object([])
        guard case .object = hooks else { throw InstallerError.unexpectedShape("hooks") }
        for event in events {
            let existing = hooks[event] ?? .array([])
            guard case var .array(groups) = existing else { throw InstallerError.unexpectedShape("hooks.\(event)") }
            groups.append(group(for: event, command: command))
            hooks = hooks.setting(event, to: .array(groups))
        }
        root = root.setting("hooks", to: hooks)
        return root.serialized()
    }

    public static func uninstall(from settings: Data, marker: String = HookInstaller.marker) throws -> Data {
        try stripped(load(settings), marker: marker).serialized()
    }

    public static func isInstalled(in settings: Data, command: String) -> Bool {
        guard let root = try? OrderedJSON.parse(settings), let hooks = root["hooks"] else { return false }
        return events.allSatisfy { event in
            guard case let .array(groups)? = hooks[event] else { return false }
            return groups.contains { group in
                guard case let .array(entries)? = group["hooks"] else { return false }
                return entries.contains { $0["command"] == .string(command) }
            }
        }
    }

    // MARK: -

    static func group(for event: String, command: String) -> OrderedJSON {
        let entry = OrderedJSON.object([
            ("type", .string("command")),
            ("command", .string(command)),
            ("async", .bool(true)),
            ("timeout", .number(timeoutSeconds)),
        ])
        var members: [(String, OrderedJSON)] = []
        if matcherEvents.contains(event) { members.append(("matcher", .string("*"))) }
        members.append(("hooks", .array([entry])))
        return .object(members)
    }

    static func load(_ settings: Data?) throws -> OrderedJSON {
        guard let settings, !settings.allSatisfy({ [0x20, 0x09, 0x0A, 0x0D].contains($0) }) else { return .object([]) }
        let root: OrderedJSON
        do { root = try OrderedJSON.parse(settings) } catch { throw InstallerError.invalidJSON }
        guard case .object = root else { throw InstallerError.unexpectedShape("root") }
        return root
    }

    /// Removes our hook entries. A container is dropped only when our removal emptied it,
    /// so the user's own empty arrays or objects survive.
    static func stripped(_ root: OrderedJSON, marker: String) throws -> OrderedJSON {
        guard let hooks = root["hooks"] else { return root }
        guard case let .object(events) = hooks else { throw InstallerError.unexpectedShape("hooks") }
        var keptEvents: [(String, OrderedJSON)] = []
        var removedAny = false
        for (event, value) in events {
            guard case let .array(groups) = value else { throw InstallerError.unexpectedShape("hooks.\(event)") }
            var keptGroups: [OrderedJSON] = []
            var removedHere = false
            for group in groups {
                guard case let .array(entries)? = group["hooks"] else { keptGroups.append(group); continue }
                let kept = entries.filter { entry in
                    guard case let .string(command)? = entry["command"] else { return true }
                    return !command.contains(marker)
                }
                if kept.count == entries.count {
                    keptGroups.append(group)
                } else {
                    removedHere = true
                    if !kept.isEmpty { keptGroups.append(group.setting("hooks", to: .array(kept))) }
                }
            }
            removedAny = removedAny || removedHere
            if !(removedHere && keptGroups.isEmpty) { keptEvents.append((event, .array(keptGroups))) }
        }
        if removedAny && keptEvents.isEmpty { return root.removing("hooks") }
        return root.setting("hooks", to: .object(keptEvents))
    }
}
