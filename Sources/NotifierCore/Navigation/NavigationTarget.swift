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

    /// `open` arguments for targets LaunchServices can bring forward. Activating another app from a
    /// background menu-bar app is unreliable on macOS 14+, while `open -b` always works.
    public var openArguments: [String]? {
        switch self {
        case let .vscode(folder): return ["-b", KnownApp.vscode, folder]
        case let .activate(bundleID): return ["-b", bundleID]
        default: return nil
        }
    }

    /// iTerm's session UUID from `ITERM_SESSION_ID`, or from an iTerm-style `TERM_SESSION_ID`
    /// (`w<N>t<N>p<N>:<UUID>`), which is all a background-hosted session keeps. Not trusted when the
    /// session runs in tmux or another app: those inherit the id of the iTerm tab they started from.
    static func itermUUID(_ origin: Origin) -> String? {
        if let bundleID = origin.bundleID, bundleID != KnownApp.iterm { return nil }
        if let program = origin.termProgram, ["tmux", "vscode"].contains(program) { return nil }
        for candidate in [origin.itermSessionID, origin.termSessionID].compactMap({ $0 }) {
            guard candidate.range(of: #"^w\d+t\d+p\d+:[0-9A-Fa-f-]+$"#, options: .regularExpression) != nil,
                  let colon = candidate.firstIndex(of: ":")
            else { continue }
            return String(candidate[candidate.index(after: colon)...])
        }
        return nil
    }
}

/// Which copy of an app a script talks to. By bundle id, AppleScript reaches the copy LaunchServices
/// prefers, which is not always the one running the session (an iTerm in both /Applications and
/// ~/Applications: the session's tab is never found, and the other copy opens a new window). By path,
/// it reaches the copy running from that bundle.
public enum ScriptApp: Equatable, Sendable {
    case id(String)
    case path(String)

    public var specifier: String {
        switch self {
        case let .id(bundleID): "application id \"\(AppleScriptSource.escape(bundleID))\""
        case let .path(path): "application \"\(AppleScriptSource.escape(path))\""
        }
    }
}

/// One running copy of an app.
public struct RunningCopy: Equatable, Sendable {
    public var pid: Int32
    public var path: String

    public init(pid: Int32, path: String) {
        self.pid = pid
        self.path = path
    }

    /// Best first: the copy the session runs under (one of the claude process's ancestors), then the rest.
    public static func ordered(_ copies: [RunningCopy], ancestry: [Int32]) -> [RunningCopy] {
        let owners = Set(ancestry)
        return copies.filter { owners.contains($0.pid) } + copies.filter { !owners.contains($0.pid) }
    }
}

/// AppleScript sources for selecting a terminal tab and asking which one is in front.
public enum AppleScriptSource {
    public static func escape(_ text: String) -> String {
        text.replacingOccurrences(of: "\\", with: "\\\\").replacingOccurrences(of: "\"", with: "\\\"")
    }

    // Every script carries an Apple-event timeout so a stalled terminal can't freeze the app.

    public static func itermSelect(uuid: String, in app: ScriptApp = .id(KnownApp.iterm)) -> String {
        """
        with timeout of 3 seconds
          tell \(app.specifier)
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
        end timeout
        return "missing"
        """
    }

    public static func itermCurrentSessionID(in app: ScriptApp = .id(KnownApp.iterm)) -> String {
        "with timeout of 1 second\ntell \(app.specifier) to get unique id of current session of current window\nend timeout"
    }

    public static func terminalSelect(tty: String, in app: ScriptApp = .id(KnownApp.terminal)) -> String {
        """
        with timeout of 3 seconds
          tell \(app.specifier)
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
        end timeout
        return "missing"
        """
    }

    public static func terminalSelectedTTY(in app: ScriptApp = .id(KnownApp.terminal)) -> String {
        "with timeout of 1 second\ntell \(app.specifier) to get tty of selected tab of front window\nend timeout"
    }
}

/// What the user is looking at right now, read once per tick (spec §5.4: only iTerm2 and Terminal
/// can be answered precisely; anything else, or a user away from the keyboard, counts as not looking).
public struct FocusSnapshot: Equatable, Sendable {
    /// No input for this long means the user stepped away, even if the tab is still in front.
    public static let idleThreshold: Double = 60

    public var frontmostBundleID: String?
    public var itermCurrentSessionUUID: String?
    public var terminalSelectedTTY: String?
    public var userIdleSeconds: Double

    public init(frontmostBundleID: String?, itermCurrentSessionUUID: String?, terminalSelectedTTY: String?, userIdleSeconds: Double) {
        self.frontmostBundleID = frontmostBundleID
        self.itermCurrentSessionUUID = itermCurrentSessionUUID
        self.terminalSelectedTTY = terminalSelectedTTY
        self.userIdleSeconds = userIdleSeconds
    }

    public func isLookingAt(_ origin: Origin, cwd: String) -> Bool {
        guard userIdleSeconds < Self.idleThreshold else { return false }
        switch NavigationTarget.resolve(origin, cwd: cwd) {
        case let .iterm(uuid): return frontmostBundleID == KnownApp.iterm && itermCurrentSessionUUID == uuid
        case let .terminal(tty): return frontmostBundleID == KnownApp.terminal && terminalSelectedTTY == tty
        default: return false
        }
    }
}
