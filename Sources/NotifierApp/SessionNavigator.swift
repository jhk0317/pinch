import AppKit
import CoreGraphics
import NotifierCore

/// Brings a session's terminal tab (or its app) to the front (spec §5.4).
@MainActor
enum SessionNavigator {
    static func reveal(_ session: Session) {
        let target = NavigationTarget.resolve(session.origin, cwd: session.cwd)
        switch target {
        case let .iterm(uuid):
            select(in: KnownApp.iterm, under: session.origin.claudePID) { AppleScriptSource.itermSelect(uuid: uuid, in: $0) }
        case let .terminal(tty):
            select(in: KnownApp.terminal, under: session.origin.claudePID) { AppleScriptSource.terminalSelect(tty: tty, in: $0) }
        case .none:
            break
        default:
            if let arguments = target.openArguments { open(arguments) }
        }
    }

    /// Asks each running copy of the terminal, the one the session runs under first, to select the
    /// tab; when none has it, brings that copy forward. Scripts address a copy by its path: by bundle
    /// id they reach whichever copy LaunchServices prefers, which may not be the session's (ScriptApp).
    private static func select(in bundleID: String, under claudePID: Int32?, script: (ScriptApp) -> String) {
        let ancestry = claudePID.map(ProcessInspector.ancestors(of:)) ?? []
        let copies = RunningCopy.ordered(AppleScriptRunner.runningCopies(of: bundleID), ancestry: ancestry)
        guard let best = copies.first else { return }
        for copy in copies where AppleScriptRunner.run(script(.path(copy.path))) == "ok" { return }
        open(["-a", best.path])
    }

    /// `open` through LaunchServices: reliable from a background menu-bar app, and paths are passed as
    /// arguments (no shell), so any characters in them are safe.
    private static func open(_ arguments: [String]) {
        let process = Process()
        process.executableURL = URL(fileURLWithPath: "/usr/bin/open")
        process.arguments = arguments
        try? process.run()
    }
}

/// Reads a `FocusSnapshot` at most once per tick. AppleScript is asked only when an alert could
/// depend on it and the terminal is frontmost; slow or failing replies back off so a stalled
/// terminal can't keep the app busy.
@MainActor
final class FocusReader {
    static let slowReply: TimeInterval = 0.5
    static let backoff: TimeInterval = 15

    private var backoffUntil = Date.distantPast

    func read(needTerminalState: Bool) -> FocusSnapshot {
        let frontApp = NSWorkspace.shared.frontmostApplication
        let front = frontApp?.bundleIdentifier
        let idle = CGEventSource.secondsSinceLastEventType(.combinedSessionState, eventType: CGEventType(rawValue: ~0)!)
        var snapshot = FocusSnapshot(frontmostBundleID: front, itermCurrentSessionUUID: nil, terminalSelectedTTY: nil, userIdleSeconds: idle)
        guard needTerminalState, idle < FocusSnapshot.idleThreshold, Date() >= backoffUntil,
              front == KnownApp.iterm || front == KnownApp.terminal
        else { return snapshot }
        let started = Date()
        let reply: String?
        // Ask the copy that is in front, not whichever copy the bundle id would reach.
        let app: ScriptApp = frontApp?.bundleURL.map { .path($0.path) } ?? .id(front ?? KnownApp.iterm)
        if front == KnownApp.iterm {
            reply = AppleScriptRunner.run(AppleScriptSource.itermCurrentSessionID(in: app))
            snapshot.itermCurrentSessionUUID = reply
        } else {
            reply = AppleScriptRunner.run(AppleScriptSource.terminalSelectedTTY(in: app))
            snapshot.terminalSelectedTTY = reply
        }
        if reply == nil || Date().timeIntervalSince(started) > Self.slowReply {
            backoffUntil = Date().addingTimeInterval(Self.backoff)
        }
        return snapshot
    }
}
