import Foundation
import Testing
@testable import NotifierCore

// Pinch's status line in Claude Code's settings, and what the helper prints (spec §5.11).

private let helper = URL(fileURLWithPath: "/Users/me/Library/Application Support/Pinch/bin/notifier-hook")
private let marker = HookInstaller.marker(for: helper)
private let theirsLine = #"{"type": "command", "command": "~/.claude/statusline.sh", "padding": 2}"#
private let theirs = #"{"model": "opus", "statusLine": \#(theirsLine)}"#
private func t(_ s: Double) -> Date { Date(timeIntervalSince1970: s) }
private func line(_ settings: Data) throws -> OrderedJSON? { try OrderedJSON.parse(settings)["statusLine"] }
private func command(_ settings: Data) throws -> String {
    guard case let .string(command)? = try line(settings)?["command"] else { return "" }
    return command
}

@Test func theStatusLineRunsTheHelperOnlyWhileItExists() {
    let path = "/Users/me/Library/Application Support/Pinch/bin/notifier-hook"
    #expect(StatusLineInstaller.command(for: helper) == "[ -x \"\(path)\" ] && \"\(path)\" statusline || true")
}

@Test func installingAddsAStatusLineAndKeepsTheRest() throws {
    let installed = try StatusLineInstaller.install(into: Data(#"{"model": "opus", "hooks": {}}"#.utf8), helper: helper)
    let json = try OrderedJSON.parse(installed)
    #expect(json["model"] == .string("opus") && json["hooks"] == .object([]))
    #expect(json["statusLine"]?["type"] == .string("command"))
    #expect(try command(installed) == StatusLineInstaller.command(for: helper))
    #expect(StatusLineInstaller.isInstalled(in: installed, marker: marker))
    #expect(StatusLineInstaller.previous(in: installed) == nil)
    #expect(try StatusLineInstaller.install(into: nil, helper: helper).isEmpty == false)
}

/// Someone else's status line travels inside Pinch's command, so each settings file keeps its own
/// and nothing outside the file is needed to restore it.
@Test func installingOverSomeoneElsesStatusLineCarriesItInTheCommand() throws {
    let installed = try StatusLineInstaller.install(into: Data(theirs.utf8), helper: helper)
    #expect(try line(installed)?["padding"] == .number("2"))
    let previous = try #require(StatusLineInstaller.previous(in: installed))
    #expect(try OrderedJSON.parse(Data(previous.utf8)) == (try OrderedJSON.parse(Data(theirsLine.utf8))))
    let argument = try #require(try command(installed).split(separator: " ").drop { $0 != "statusline" }.dropFirst().first)
    #expect(StatusLineInstaller.previousCommand(argument: String(argument)) == "~/.claude/statusline.sh")
    // Installing again over Pinch's own keeps carrying the original.
    let again = try StatusLineInstaller.install(into: installed, helper: helper)
    #expect(again == installed)
}

@Test func uninstallingRestoresTheirsOrRemovesOurs() throws {
    let installed = try StatusLineInstaller.install(into: Data(theirs.utf8), helper: helper)
    let restored = try StatusLineInstaller.uninstall(from: installed, marker: marker)
    #expect(try OrderedJSON.parse(restored) == (try OrderedJSON.parse(Data(theirs.utf8))))
    let fresh = try StatusLineInstaller.install(into: Data(#"{"model": "opus"}"#.utf8), helper: helper)
    let removed = try OrderedJSON.parse(StatusLineInstaller.uninstall(from: fresh, marker: marker))
    #expect(removed == .object([("model", .string("opus"))]))
}

@Test func uninstallingLeavesSomeoneElsesStatusLineAlone() throws {
    let untouched = try StatusLineInstaller.uninstall(from: Data(theirs.utf8), marker: marker)
    #expect(try OrderedJSON.parse(untouched) == (try OrderedJSON.parse(Data(theirs.utf8))))
    #expect(!StatusLineInstaller.isInstalled(in: Data(theirs.utf8), marker: marker))
    let otherCopy = URL(fileURLWithPath: "/tmp/dev/bin/notifier-hook")
    let theirsPinch = try StatusLineInstaller.install(into: Data(theirs.utf8), helper: otherCopy)
    #expect(try StatusLineInstaller.uninstall(from: theirsPinch, marker: marker) == theirsPinch)
}

@Test func aBrokenSettingsFileIsNotTouched() {
    #expect(throws: InstallerError.invalidJSON) { try StatusLineInstaller.install(into: Data("{ nope".utf8), helper: helper) }
}

@Test func aGarbledArgumentChainsNothing() {
    #expect(StatusLineInstaller.previousCommand(argument: "%%%") == nil)
    #expect(StatusLineInstaller.previousCommand(argument: Data("not json".utf8).base64EncodedString()) == nil)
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
    #expect(decoded.showInTerminal && !decoded.appendToPrevious)
    #expect(decoded.sessionWarnAt == 80 && decoded.weeklyWarnAt == 80)
}

/// With no thresholds the number never turns orange: "none" must survive the trip through the file.
@Test func noThresholdSurvivesTheHelperConfig() throws {
    var none = StatusLineConfig()
    none.sessionWarnAt = nil
    let decoded = try JSONDecoder().decode(StatusLineConfig.self, from: JSONEncoder().encode(none))
    #expect(decoded == none && decoded.sessionWarnAt == nil)
}
