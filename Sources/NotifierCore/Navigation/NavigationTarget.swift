import Foundation

public enum KnownApp {
    public static let iterm = "com.googlecode.iterm2"
    public static let terminal = "com.apple.Terminal"
    public static let vscode = "com.microsoft.VSCode"
    /// Observed in docs/verification.md.
    public static let claudeDesktop = "com.anthropic.claudefordesktop"

    /// Short name of the app a session runs in, for the menu.
    public static func label(for origin: Origin) -> String {
        if NavigationTarget.itermUUID(origin) != nil || origin.bundleID == iterm { return "iTerm" }
        if origin.bundleID == terminal { return "Terminal" }
        if origin.bundleID == vscode || origin.entrypoint == "claude-vscode" { return "VS Code" }
        if origin.bundleID == claudeDesktop || origin.entrypoint == "claude-desktop" { return "Desktop" }
        return origin.termProgram ?? "?"
    }
}

/// Where clicking a session should take the user (spec §5.4).
public enum NavigationTarget: Equatable, Sendable {
    case iterm(uuid: String)
    case terminal(tty: String)
    case vscode(folder: String)
    case activate(bundleID: String)
    case none

    public static func resolve(_ origin: Origin, cwd: String) -> NavigationTarget {
        if let uuid = itermUUID(origin) { return .iterm(uuid: uuid) }
        if origin.bundleID == KnownApp.terminal, let tty = origin.tty { return .terminal(tty: tty) }
        if origin.bundleID == KnownApp.vscode { return .vscode(folder: cwd) }
        if let bundleID = origin.bundleID { return .activate(bundleID: bundleID) }
        return .none
    }

    /// iTerm's session UUID from `ITERM_SESSION_ID`, or from an iTerm-style `TERM_SESSION_ID`
    /// (`w<N>t<N>p<N>:<UUID>`), which is all a background-hosted session keeps.
    static func itermUUID(_ origin: Origin) -> String? {
        for candidate in [origin.itermSessionID, origin.termSessionID].compactMap({ $0 }) {
            guard candidate.range(of: #"^w\d+t\d+p\d+:[0-9A-Fa-f-]+$"#, options: .regularExpression) != nil,
                  let colon = candidate.firstIndex(of: ":")
            else { continue }
            return String(candidate[candidate.index(after: colon)...])
        }
        return nil
    }
}

/// AppleScript sources for selecting a terminal tab and asking which one is in front.
public enum AppleScriptSource {
    public static func escape(_ text: String) -> String {
        text.replacingOccurrences(of: "\\", with: "\\\\").replacingOccurrences(of: "\"", with: "\\\"")
    }

    public static func itermSelect(uuid: String) -> String {
        """
        tell application id "\(KnownApp.iterm)"
          repeat with w in windows
            repeat with t in tabs of w
              repeat with s in sessions of t
                if unique id of s is "\(escape(uuid))" then
                  tell w to select
                  tell t to select
                  tell s to select
                  activate
                  return "ok"
                end if
              end repeat
            end repeat
          end repeat
        end tell
        return "missing"
        """
    }

    public static func itermCurrentSessionID() -> String {
        "tell application id \"\(KnownApp.iterm)\" to get unique id of current session of current window"
    }

    public static func terminalSelect(tty: String) -> String {
        """
        tell application id "\(KnownApp.terminal)"
          repeat with w in windows
            repeat with t in tabs of w
              if tty of t is "\(escape(tty))" then
                set selected of t to true
                set index of w to 1
                activate
                return "ok"
              end if
            end repeat
          end repeat
        end tell
        return "missing"
        """
    }

    public static func terminalSelectedTTY() -> String {
        "tell application id \"\(KnownApp.terminal)\" to get tty of selected tab of front window"
    }
}
