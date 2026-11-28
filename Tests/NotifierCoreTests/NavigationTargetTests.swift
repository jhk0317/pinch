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

@Test func itermIDWinsOverBundle() {
    let o = Origin(itermSessionID: "w0t0p0:\(uuid)", bundleID: KnownApp.terminal, tty: "/dev/ttys001")
    #expect(NavigationTarget.resolve(o, cwd: "/a") == .iterm(uuid: uuid))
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
}
