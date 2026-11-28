import AppKit
import NotifierCore

/// Brings a session's terminal tab (or its app) to the front (spec §5.4).
@MainActor
enum SessionNavigator {
    static func reveal(_ session: Session) {
        switch NavigationTarget.resolve(session.origin, cwd: session.cwd) {
        case let .iterm(uuid):
            guard AppleScriptRunner.isRunning(KnownApp.iterm) else { return }
            if AppleScriptRunner.run(AppleScriptSource.itermSelect(uuid: uuid)) != "ok" { activate(KnownApp.iterm) }
        case let .terminal(tty):
            guard AppleScriptRunner.isRunning(KnownApp.terminal) else { return }
            if AppleScriptRunner.run(AppleScriptSource.terminalSelect(tty: tty)) != "ok" { activate(KnownApp.terminal) }
        case let .vscode(folder):
            // Argument array, no shell: folder names may contain spaces or any other character.
            let open = Process()
            open.executableURL = URL(fileURLWithPath: "/usr/bin/open")
            open.arguments = ["-b", KnownApp.vscode, folder]
            try? open.run()
        case let .activate(bundleID):
            activate(bundleID)
        case .none:
            break
        }
    }

    private static func activate(_ bundleID: String) {
        NSRunningApplication.runningApplications(withBundleIdentifier: bundleID).first?.activate()
    }
}

/// Decides whether the user is already looking at a session, so its alert can stay quiet.
/// Only iTerm2 and Terminal.app can answer precisely; everything else counts as "not looking"
/// (spec: when in doubt, alert).
@MainActor
enum FocusProbe {
    static func isLookingAt(_ session: Session) -> Bool {
        guard let front = AppleScriptRunner.frontmostBundleID else { return false }
        switch NavigationTarget.resolve(session.origin, cwd: session.cwd) {
        case let .iterm(uuid):
            guard front == KnownApp.iterm else { return false }
            return AppleScriptRunner.run(AppleScriptSource.itermCurrentSessionID()) == uuid
        case let .terminal(tty):
            guard front == KnownApp.terminal else { return false }
            return AppleScriptRunner.run(AppleScriptSource.terminalSelectedTTY()) == tty
        default:
            return false
        }
    }
}
