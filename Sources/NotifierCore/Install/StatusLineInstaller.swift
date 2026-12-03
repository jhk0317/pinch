import Foundation

/// Adds and removes Pinch's status line in a Claude Code settings.json (spec §5.11). Claude Code has
/// one status line, so one the user already had is kept to be chained by the helper and restored on
/// removal, never deleted. Everything else in the file stays as it was (spec §6.4).
public enum StatusLineInstaller {
    /// Runs the helper only while it exists, like the hooks (`HookInstaller.command`).
    public static func command(for helper: URL) -> String {
        let quoted = "\"\(HookInstaller.marker(for: helper))\""
        return "[ -x \(quoted) ] && \(quoted) statusline || true"
    }

    /// `previous` is the status line that was there (serialized), when it wasn't already Pinch's.
    public static func install(into settings: Data?, command: String) throws -> (settings: Data, previous: String?) {
        let root = try HookInstaller.load(settings)
        var line: [(String, OrderedJSON)] = [("type", .string("command")), ("command", .string(command))]
        var previous: String?
        if let existing = root["statusLine"] {
            guard case .object = existing else { throw InstallerError.unexpectedShape("statusLine") }
            if !isOurs(existing) { previous = String(decoding: existing.serialized(), as: UTF8.self) }
            if let padding = existing["padding"] { line.append(("padding", padding)) }
        }
        return (root.setting("statusLine", to: .object(line)).serialized(), previous)
    }

    /// Takes Pinch's status line out, putting `previous` back. Someone else's status line is left alone.
    public static func uninstall(from settings: Data, marker: String, previous: String?) throws -> Data {
        let root = try HookInstaller.load(settings)
        guard case let .string(current)? = root["statusLine"]?["command"], current.contains(marker) else { return settings }
        if let previous, let restored = try? OrderedJSON.parse(Data(previous.utf8)), case .object = restored {
            return root.setting("statusLine", to: restored).serialized()
        }
        return root.removing("statusLine").serialized()
    }

    public static func isInstalled(in settings: Data, command: String) -> Bool {
        guard let root = try? OrderedJSON.parse(settings) else { return false }
        return root["statusLine"]?["command"] == .string(command)
    }

    private static func isOurs(_ line: OrderedJSON) -> Bool {
        guard case let .string(command)? = line["command"] else { return false }
        return command.contains(HookInstaller.marker) && command.contains(" statusline")
    }
}
