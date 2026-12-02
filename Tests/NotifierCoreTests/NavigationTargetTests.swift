import Foundation
import Testing
@testable import NotifierCore

private let uuid = "6F1C2D3E-0000-4000-8000-ABCDEFABCDEF"

@Test func itermFromItermSessionID() {
    let o = Origin(termProgram: "iTerm.app", itermSessionID: "w0t1p0:\(uuid)", bundleID: KnownApp.iterm)
    #expect(NavigationTarget.resolve(o, cwd: "/a") == .iterm(uuid: uuid))
}

@Test func itermFromTermSessionIDOfBackgroundHostedSession() {
    // docs/verification.md: background-hosted sessions keep only TERM_SESSION_ID.
    let o = Origin(termSessionID: "w4t0p0:\(uuid)", entrypoint: "cli", tty: "/dev/ttys007")
    #expect(NavigationTarget.resolve(o, cwd: "/a") == .iterm(uuid: uuid))
}

@Test func inheritedItermIDIsNotTrusted() {
    // Final review I3: tmux windows and apps launched from an iTerm tab inherit its ITERM_SESSION_ID.
    let terminal = Origin(itermSessionID: "w0t0p0:\(uuid)", bundleID: KnownApp.terminal, tty: "/dev/ttys001")
    #expect(NavigationTarget.resolve(terminal, cwd: "/a") == .terminal(tty: "/dev/ttys001"))
    let vscode = Origin(termProgram: "vscode", itermSessionID: "w0t0p0:\(uuid)", bundleID: KnownApp.vscode)
    #expect(NavigationTarget.resolve(vscode, cwd: "/a") == .vscode(folder: "/a"))
    let tmux = Origin(termProgram: "tmux", itermSessionID: "w0t0p0:\(uuid)", bundleID: KnownApp.iterm)
    #expect(NavigationTarget.resolve(tmux, cwd: "/a") == .activate(bundleID: KnownApp.iterm))
    #expect(KnownApp.label(for: tmux) == "iTerm")
}

@Test func launchArgumentsUseLaunchServices() {
    #expect(NavigationTarget.vscode(folder: "/a b").openArguments == ["-b", KnownApp.vscode, "/a b"])
    #expect(NavigationTarget.activate(bundleID: "x.y").openArguments == ["-b", "x.y"])
    #expect(NavigationTarget.iterm(uuid: uuid).openArguments == nil)
    #expect(NavigationTarget.none.openArguments == nil)
}

@Test func focusSnapshotDecidesLooking() {
    let iterm = Origin(itermSessionID: "w0t1p0:\(uuid)", bundleID: KnownApp.iterm)
    let terminal = Origin(bundleID: KnownApp.terminal, tty: "/dev/ttys008")
    let here = FocusSnapshot(frontmostBundleID: KnownApp.iterm, itermCurrentSessionUUID: uuid, terminalSelectedTTY: nil, userIdleSeconds: 3)
    #expect(here.isLookingAt(iterm, cwd: "/a"))
    #expect(!here.isLookingAt(terminal, cwd: "/a"))
    var away = here
    away.userIdleSeconds = 60
    #expect(!away.isLookingAt(iterm, cwd: "/a"))
    var otherTab = here
    otherTab.itermCurrentSessionUUID = "OTHER"
    #expect(!otherTab.isLookingAt(iterm, cwd: "/a"))
    let term = FocusSnapshot(frontmostBundleID: KnownApp.terminal, itermCurrentSessionUUID: nil, terminalSelectedTTY: "/dev/ttys008", userIdleSeconds: 0)
    #expect(term.isLookingAt(terminal, cwd: "/a"))
    #expect(!term.isLookingAt(Origin(bundleID: KnownApp.vscode), cwd: "/a"))
}

@Test func terminalByTTY() {
    let o = Origin(termProgram: "Apple_Terminal", termSessionID: "4C61D5CF-0A8B-4C5E-9F00-000000000000",
                   bundleID: KnownApp.terminal, tty: "/dev/ttys008")
    #expect(NavigationTarget.resolve(o, cwd: "/a") == .terminal(tty: "/dev/ttys008"))
    #expect(NavigationTarget.resolve(Origin(bundleID: KnownApp.terminal), cwd: "/a") == .activate(bundleID: KnownApp.terminal))
}

@Test func vscodeOpensTheFolder() {
    let o = Origin(bundleID: KnownApp.vscode, entrypoint: "claude-vscode")
    #expect(NavigationTarget.resolve(o, cwd: "/Users/j/내 프로젝트") == .vscode(folder: "/Users/j/내 프로젝트"))
}

@Test func otherAppsAreActivated() {
    #expect(NavigationTarget.resolve(Origin(bundleID: KnownApp.claudeDesktop, entrypoint: "claude-desktop"), cwd: "/a")
            == .activate(bundleID: "com.anthropic.claudefordesktop"))
    #expect(NavigationTarget.resolve(Origin(bundleID: "com.mitchellh.ghostty"), cwd: "/a") == .activate(bundleID: "com.mitchellh.ghostty"))
    #expect(NavigationTarget.resolve(Origin(), cwd: "/a") == .none)
}

@Test func plainUUIDTermSessionIsNotIterm() {
    let o = Origin(termSessionID: uuid)
    #expect(NavigationTarget.resolve(o, cwd: "/a") == .none)
}

@Test(arguments: [
    (Origin(itermSessionID: "w0t0p0:\(uuid)"), "iTerm"),
    (Origin(termSessionID: "w4t0p0:\(uuid)"), "iTerm"),
    (Origin(bundleID: "com.apple.Terminal"), "Terminal"),
    (Origin(bundleID: "com.microsoft.VSCode"), "VS Code"),
    (Origin(entrypoint: "claude-vscode"), "VS Code"),
    (Origin(bundleID: "com.anthropic.claudefordesktop"), "Desktop"),
    (Origin(entrypoint: "claude-desktop"), "Desktop"),
    (Origin(termProgram: "ghostty"), "ghostty"),
    (Origin(), "?"),
])
func labels(origin: Origin, expected: String) {
    #expect(KnownApp.label(for: origin) == expected)
}

@Test func appleScriptEscaping() {
    #expect(AppleScriptSource.escape("a\"b\\c") == "a\\\"b\\\\c")
    let select = AppleScriptSource.itermSelect(uuid: "x\"y")
    #expect(select.contains("unique id of s is \"x\\\"y\""))
    #expect(select.contains("application id \"com.googlecode.iterm2\""))
    #expect(AppleScriptSource.terminalSelect(tty: "/dev/ttys008").contains("tty of t is \"/dev/ttys008\""))
    #expect(AppleScriptSource.itermCurrentSessionID().contains("unique id of current session of current window"))
    #expect(AppleScriptSource.terminalSelectedTTY().contains("tty of selected tab of front window"))
    for script in [AppleScriptSource.itermSelect(uuid: "u"), AppleScriptSource.itermCurrentSessionID(),
                   AppleScriptSource.terminalSelect(tty: "t"), AppleScriptSource.terminalSelectedTTY()] {
        #expect(script.contains("with timeout of"))
    }
}

// MARK: two copies of one app (an iTerm in /Applications and another in ~/Applications)

@Test func scriptsCanAddressACopyByItsPath() {
    let copy = ScriptApp.path("/Users/me/Applications/iTerm \"2\".app")
    let quoted = "tell application \"/Users/me/Applications/iTerm \\\"2\\\".app\""
    for script in [AppleScriptSource.itermSelect(uuid: "u", in: copy), AppleScriptSource.itermCurrentSessionID(in: copy),
                   AppleScriptSource.terminalSelect(tty: "t", in: copy), AppleScriptSource.terminalSelectedTTY(in: copy)] {
        #expect(script.contains(quoted))
        #expect(!script.contains("application id"))
    }
}

@Test func theCopyTheSessionRunsUnderIsTriedFirst() {
    let preferred = RunningCopy(pid: 6282, path: "/Applications/iTerm.app")
    let users = RunningCopy(pid: 40931, path: "/Users/me/Applications/iTerm.app")
    // claude → zsh → login → iTermServer → iTerm2
    let ancestry: [Int32] = [68210, 68209, 40933, 40931]
    #expect(RunningCopy.ordered([preferred, users], ancestry: ancestry) == [users, preferred])
}

@Test func withoutAKnownAncestorTheCopiesKeepTheirOrder() {
    let a = RunningCopy(pid: 10, path: "/Applications/iTerm.app")
    let b = RunningCopy(pid: 20, path: "/Users/me/Applications/iTerm.app")
    #expect(RunningCopy.ordered([a, b], ancestry: []) == [a, b])
    #expect(RunningCopy.ordered([a, b], ancestry: [99, 98]) == [a, b])
}

@Test func ancestorsStartAtTheParentAndStopAtLaunchd() {
    let chain = ProcessInspector.ancestors(of: getpid())
    #expect(chain.first == getppid())
    #expect(!chain.contains(getpid()))
    #expect(chain.allSatisfy { $0 > 1 })
}
