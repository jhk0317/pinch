import Foundation
import Testing
@testable import NotifierCore

// Pinch's status line in Claude Code's settings, and what the helper prints (spec §5.11).

private let helper = URL(fileURLWithPath: "/Users/me/Library/Application Support/Pinch/bin/notifier-hook")
private let cmd = StatusLineInstaller.command(for: helper)
private let marker = HookInstaller.marker(for: helper)
private let theirs = #"{"model": "opus", "statusLine": {"type": "command", "command": "~/.claude/statusline.sh", "padding": 2}}"#
private func t(_ s: Double) -> Date { Date(timeIntervalSince1970: s) }

@Test func theStatusLineRunsTheHelperOnlyWhileItExists() {
    let path = "/Users/me/Library/Application Support/Pinch/bin/notifier-hook"
    #expect(cmd == "[ -x \"\(path)\" ] && \"\(path)\" statusline || true")
}

@Test func installingAddsAStatusLineAndKeepsTheRest() throws {
    let result = try StatusLineInstaller.install(into: Data(#"{"model": "opus", "hooks": {}}"#.utf8), command: cmd)
    let json = try OrderedJSON.parse(result.settings)
    #expect(json["model"] == .string("opus") && json["hooks"] == .object([]))
    #expect(json["statusLine"]?["type"] == .string("command"))
    #expect(json["statusLine"]?["command"] == .string(cmd))
    #expect(result.previous == nil)
    #expect(StatusLineInstaller.isInstalled(in: result.settings, command: cmd))
    #expect(try StatusLineInstaller.install(into: nil, command: cmd).previous == nil)
}

@Test func installingOverSomeoneElsesStatusLineKeepsItToChainAndRestore() throws {
    let result = try StatusLineInstaller.install(into: Data(theirs.utf8), command: cmd)
    let json = try OrderedJSON.parse(result.settings)
    #expect(json["statusLine"]?["command"] == .string(cmd))
    #expect(json["statusLine"]?["padding"] == .number("2"))
    let previous = try #require(result.previous)
    #expect(StatusLineConfig(previous: previous).previousCommand == "~/.claude/statusline.sh")
    // Installing again over our own keeps nothing new to restore.
    #expect(try StatusLineInstaller.install(into: result.settings, command: cmd).previous == nil)
}

@Test func uninstallingRestoresTheirsOrRemovesOurs() throws {
    let installed = try StatusLineInstaller.install(into: Data(theirs.utf8), command: cmd)
    let restored = try OrderedJSON.parse(StatusLineInstaller.uninstall(from: installed.settings, marker: marker, previous: installed.previous))
    #expect(restored == (try OrderedJSON.parse(Data(theirs.utf8))))
    let fresh = try StatusLineInstaller.install(into: Data(#"{"model": "opus"}"#.utf8), command: cmd)
    let removed = try OrderedJSON.parse(StatusLineInstaller.uninstall(from: fresh.settings, marker: marker, previous: nil))
    #expect(removed == .object([("model", .string("opus"))]))
}

@Test func uninstallingLeavesSomeoneElsesStatusLineAlone() throws {
    let untouched = try StatusLineInstaller.uninstall(from: Data(theirs.utf8), marker: marker, previous: nil)
    #expect(try OrderedJSON.parse(untouched) == (try OrderedJSON.parse(Data(theirs.utf8))))
    #expect(!StatusLineInstaller.isInstalled(in: Data(theirs.utf8), command: cmd))
}

@Test func aBrokenSettingsFileIsNotTouched() {
    #expect(throws: InstallerError.invalidJSON) { try StatusLineInstaller.install(into: Data("{ nope".utf8), command: cmd) }
}

// MARK: what the helper prints

private let config = StatusLineConfig()

@Test func theTerminalLineIsDimWithColouredNumbersPastTheThresholds() {
    let calm = UsageReading(session: UsageWindow(usedPercentage: 42, resetsAt: t(1000)),
                            weekly: UsageWindow(usedPercentage: 18, resetsAt: t(9000)), observedAt: t(1))
    #expect(StatusLineText.render(calm, config: config, now: t(2))
            == "\u{1B}[2mSession 42%\u{1B}[0m\u{1B}[2m · \u{1B}[0m\u{1B}[2mWeekly 18%\u{1B}[0m")
    let hot = UsageReading(session: UsageWindow(usedPercentage: 82, resetsAt: t(1000)),
                           weekly: UsageWindow(usedPercentage: 97, resetsAt: t(9000)), observedAt: t(1))
    #expect(StatusLineText.render(hot, config: config, now: t(2))
            == "\u{1B}[2mSession \u{1B}[0m\u{1B}[33m82%\u{1B}[0m\u{1B}[2m · \u{1B}[0m\u{1B}[2mWeekly \u{1B}[0m\u{1B}[31m97%\u{1B}[0m")
}

@Test func theTerminalLineSkipsResetWindowsAndIsEmptyWithoutUsage() {
    var korean = StatusLineConfig()
    korean.sessionLabel = "세션"
    korean.weeklyLabel = "주간"
    let reading = UsageReading(session: UsageWindow(usedPercentage: 90, resetsAt: t(10)),
                               weekly: UsageWindow(usedPercentage: 18, resetsAt: t(9000)), observedAt: t(1))
    #expect(StatusLineText.render(reading, config: korean, now: t(20)) == "\u{1B}[2m주간 18%\u{1B}[0m")
    #expect(StatusLineText.render(reading, config: korean, now: t(9000)) == nil)
}

@Test func theOutputPutsTheirStatusLineFirst() {
    #expect(StatusLineText.compose(previous: "git main\n", ours: "S", append: true) == "git main\nS")
    #expect(StatusLineText.compose(previous: "git main", ours: "S", append: false) == "git main")
    #expect(StatusLineText.compose(previous: "", ours: "S", append: true) == "S")
    #expect(StatusLineText.compose(previous: nil, ours: "S", append: false) == "S")
    #expect(StatusLineText.compose(previous: nil, ours: nil, append: true) == "")
}

@Test func theHelperConfigFallsBackToDefaults() throws {
    let decoded = try JSONDecoder().decode(StatusLineConfig.self, from: Data("{}".utf8))
    #expect(decoded == StatusLineConfig())
    #expect(decoded.showInTerminal && !decoded.appendToPrevious && decoded.previousCommand == nil)
    #expect(decoded.sessionWarnAt == 80 && decoded.weeklyWarnAt == 80)
}
