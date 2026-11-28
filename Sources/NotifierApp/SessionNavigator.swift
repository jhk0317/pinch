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
            guard AppleScriptRunner.isRunning(KnownApp.iterm) else { return }
            if AppleScriptRunner.run(AppleScriptSource.itermSelect(uuid: uuid)) != "ok" { open(.activate(bundleID: KnownApp.iterm)) }
        case let .terminal(tty):
            guard AppleScriptRunner.isRunning(KnownApp.terminal) else { return }
            if AppleScriptRunner.run(AppleScriptSource.terminalSelect(tty: tty)) != "ok" { open(.activate(bundleID: KnownApp.terminal)) }
        case .none:
            break
        default:
            open(target)
        }
    }

    /// `open -b …` through LaunchServices: reliable from a background menu-bar app, and the folder is
    /// passed as an argument (no shell), so any characters in it are safe.
    private static func open(_ target: NavigationTarget) {
        guard let arguments = target.openArguments else { return }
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
        let front = AppleScriptRunner.frontmostBundleID
        let idle = CGEventSource.secondsSinceLastEventType(.combinedSessionState, eventType: CGEventType(rawValue: ~0)!)
        var snapshot = FocusSnapshot(frontmostBundleID: front, itermCurrentSessionUUID: nil, terminalSelectedTTY: nil, userIdleSeconds: idle)
        guard needTerminalState, idle < FocusSnapshot.idleThreshold, Date() >= backoffUntil,
              front == KnownApp.iterm || front == KnownApp.terminal
        else { return snapshot }
        let started = Date()
        let reply: String?
        if front == KnownApp.iterm {
            reply = AppleScriptRunner.run(AppleScriptSource.itermCurrentSessionID())
            snapshot.itermCurrentSessionUUID = reply
        } else {
            reply = AppleScriptRunner.run(AppleScriptSource.terminalSelectedTTY())
            snapshot.terminalSelectedTTY = reply
        }
        if reply == nil || Date().timeIntervalSince(started) > Self.slowReply {
            backoffUntil = Date().addingTimeInterval(Self.backoff)
        }
        return snapshot
    }
}
