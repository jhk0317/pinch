import Foundation

/// Adds and removes Pinch's status line in a Claude Code settings.json (spec §5.11). Claude Code has
/// one status line, so one the user already had is kept, never deleted: it travels inside Pinch's
/// command as an argument (base64 of its JSON object, which needs no shell quoting), so the helper
/// can chain it and removal can put it back, per settings file and with nothing stored elsewhere.
/// Everything else in the file stays as it was (spec §6.4).
public enum StatusLineInstaller {
    /// Runs the helper only while it exists, like the hooks (`HookInstaller.command`).
    public static func command(for helper: URL, previous: String? = nil) -> String {
        let quoted = "\"\(HookInstaller.marker(for: helper))\""
        let chained = previous.map { " " + Data($0.utf8).base64EncodedString() } ?? ""
        return "[ -x \(quoted) ] && \(quoted) \(mode)\(chained) || true"
    }

    static let mode = "statusline"

    public static func install(into settings: Data?, helper: URL) throws -> Data {
        let root = try HookInstaller.load(settings)
        var previous: String?
        var padding: OrderedJSON?
        if let existing = root["statusLine"] {
            guard case .object = existing else { throw InstallerError.unexpectedShape("statusLine") }
            if case let .string(current)? = existing["command"], isPinch(current) {
                previous = embeddedPrevious(in: current)   // reinstalling: keep carrying the original
            } else {
                previous = String(decoding: existing.serialized(), as: UTF8.self)
            }
            padding = existing["padding"]
        }
        var line: [(String, OrderedJSON)] = [("type", .string("command")), ("command", .string(command(for: helper, previous: previous)))]
        if let padding { line.append(("padding", padding)) }
        return root.setting("statusLine", to: .object(line)).serialized()
    }

    /// Takes this copy's status line out, putting back the one it carried. Anyone else's is left alone.
    public static func uninstall(from settings: Data, marker: String) throws -> Data {
        let root = try HookInstaller.load(settings)
        guard case let .string(current)? = root["statusLine"]?["command"], isOurs(current, marker: marker) else { return settings }
        if let previous = embeddedPrevious(in: current), let restored = try? OrderedJSON.parse(Data(previous.utf8)), case .object = restored {
            return root.setting("statusLine", to: restored).serialized()
        }
        return root.removing("statusLine").serialized()
    }

    /// This copy's status line is the one Claude Code runs.
    public static func isInstalled(in settings: Data, marker: String) -> Bool {
        guard let root = try? OrderedJSON.parse(settings), case let .string(current)? = root["statusLine"]?["command"] else { return false }
        return isOurs(current, marker: marker)
    }

    /// The status line Pinch's carries (serialized JSON object), if any.
    public static func previous(in settings: Data) -> String? {
        guard let root = try? OrderedJSON.parse(settings), case let .string(current)? = root["statusLine"]?["command"],
              isPinch(current) else { return nil }
        return embeddedPrevious(in: current)
    }

    /// For the helper: the shell command inside the argument it was given.
    public static func previousCommand(argument: String) -> String? {
        guard let data = Data(base64Encoded: argument), let json = try? OrderedJSON.parse(data),
              case let .string(command)? = json["command"], !command.isEmpty
        else { return nil }
        return command
    }

    // MARK: -

    private static func isOurs(_ command: String, marker: String) -> Bool {
        command.contains("\"\(marker)\" \(mode)")
    }

    /// Any copy of Pinch (a dev build too): its line is never chained into another Pinch line.
    private static func isPinch(_ command: String) -> Bool {
        command.contains(HookInstaller.marker) && command.contains("\" \(mode)")
    }

    private static func embeddedPrevious(in command: String) -> String? {
        guard let range = command.range(of: "\" \(mode) ") else { return nil }
        let argument = command[range.upperBound...].prefix { $0 != " " }
        guard let data = Data(base64Encoded: String(argument)) else { return nil }
        return String(data: data, encoding: .utf8)
    }
}
