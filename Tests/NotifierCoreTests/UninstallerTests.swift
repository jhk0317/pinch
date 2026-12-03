import Foundation
import Testing
@testable import NotifierCore

private let chosen = URL(fileURLWithPath: "/Users/me/.config/claude/settings.json")
private let standard = URL(fileURLWithPath: "/Users/me/.claude/settings.json")

private struct Boom: Error {}

/// Records the order steps ran in; any step named in `failing` throws.
private final class Recorder {
    var calls: [String] = []
    var failing: Set<String> = []
    var backups: [URL: URL] = [:]

    var steps: UninstallSteps {
        UninstallSteps(
            removeHooks: { url in try self.call("hooks:\(url.path)"); return self.backups[url] },
            disableLoginItem: { try self.call("loginItem") },
            resetAutomation: { try self.call("automation") },
            deletePreferences: { try self.call("preferences") },
            deleteData: { try self.call("data") },
            moveAppToTrash: { try self.call("app") })
    }

    private func call(_ name: String) throws {
        calls.append(name)
        if failing.contains(name) { throw Boom() }
    }
}

@Test func hooksComeOutFirstThenEverythingElse() {
    let recorder = Recorder()
    let report = Uninstaller.run(settingsFiles: [chosen, standard], steps: recorder.steps, describe: { _ in "boom" })
    #expect(recorder.calls == ["hooks:\(chosen.path)", "hooks:\(standard.path)", "loginItem", "automation", "preferences", "data", "app"])
    #expect(report.finished)
    #expect(report.problems.isEmpty)
}

@Test func nothingElseIsRemovedWhenTheHooksCannotBe() {
    // Deleting the helper while its hooks stay would leave Claude Code pointing at nothing.
    let recorder = Recorder()
    recorder.failing = ["hooks:\(standard.path)"]
    let report = Uninstaller.run(settingsFiles: [chosen, standard], steps: recorder.steps, describe: { _ in "invalid JSON" })
    #expect(recorder.calls == ["hooks:\(chosen.path)", "hooks:\(standard.path)"])
    #expect(!report.finished)
    #expect(report.hookFailure == UninstallReport.HookFailure(file: standard, message: "invalid JSON"))
}

@Test func laterStepsKeepGoingAndReportWhatNeedsAHand() {
    let recorder = Recorder()
    recorder.failing = ["loginItem", "app"]
    let report = Uninstaller.run(settingsFiles: [standard], steps: recorder.steps, describe: { _ in "nope" })
    #expect(recorder.calls == ["hooks:\(standard.path)", "loginItem", "automation", "preferences", "data", "app"])
    #expect(report.finished)
    #expect(report.problems == [.loginItem, .app])
}

@Test func backupsAreCollectedForEveryFileThatChanged() {
    let recorder = Recorder()
    let backup = URL(fileURLWithPath: "/Users/me/.claude/settings.json.bak-20261130-101500")
    recorder.backups = [standard: backup]
    let report = Uninstaller.run(settingsFiles: [chosen, standard], steps: recorder.steps, describe: { _ in "" })
    #expect(report.backups == [backup])
}

@Test func settingsFilesCoverTheChosenFileAndTheDefaultOnce() {
    #expect(Uninstaller.settingsFiles(chosen: chosen, standard: standard) == [chosen, standard])
    #expect(Uninstaller.settingsFiles(chosen: standard, standard: standard) == [standard])
    #expect(Uninstaller.settingsFiles(chosen: URL(fileURLWithPath: "/Users/me/.claude/../.claude/settings.json"), standard: standard) == [standard])
}

// MARK: data folder

private func scratchRoot() -> URL {
    let url = FileManager.default.temporaryDirectory.appendingPathComponent("pinch-root-\(UUID().uuidString)")
    try! FileManager.default.createDirectory(at: url, withIntermediateDirectories: true)
    return url
}

private func populate(_ paths: AppPaths) throws {
    let fm = FileManager.default
    try fm.createDirectory(at: paths.bin, withIntermediateDirectories: true)
    try fm.createDirectory(at: paths.events, withIntermediateDirectories: true)
    try Data("helper".utf8).write(to: paths.hookExecutable)
    try Data("{}".utf8).write(to: paths.events.appendingPathComponent("0001.json"))
    try Data("{}".utf8).write(to: paths.stateFile)
    try Data().write(to: paths.lockFile)
    try Data("{}".utf8).write(to: paths.usageFile)
    try Data("{}".utf8).write(to: paths.statusLineConfig)
}

@Test func removingDataDeletesWhatPinchWroteAndTheEmptyFolder() throws {
    let paths = AppPaths(root: scratchRoot().appendingPathComponent("Pinch"))
    try populate(paths)
    try paths.removeOwnedItems()
    #expect(!FileManager.default.fileExists(atPath: paths.root.path))
}

@Test func removingDataNeverTouchesFilesPinchDidNotWrite() throws {
    // NOTIFIER_ROOT (or a bad app name) could point at a folder that holds other things.
    let paths = AppPaths(root: scratchRoot())
    try populate(paths)
    let theirs = paths.root.appendingPathComponent("someone-elses-notes.txt")
    try Data("keep me".utf8).write(to: theirs)
    try paths.removeOwnedItems()
    #expect(FileManager.default.fileExists(atPath: theirs.path))
    #expect(!FileManager.default.fileExists(atPath: paths.bin.path))
    #expect(!FileManager.default.fileExists(atPath: paths.events.path))
    #expect(!FileManager.default.fileExists(atPath: paths.stateFile.path))
}

@Test func removingDataThatIsAlreadyGoneIsFine() throws {
    let paths = AppPaths(root: scratchRoot().appendingPathComponent("never-created"))
    try paths.removeOwnedItems()
}
