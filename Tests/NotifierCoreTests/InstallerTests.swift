import Foundation
import Testing
@testable import NotifierCore

private let helper = URL(fileURLWithPath: "/Users/me/Library/Application Support/Pinch/bin/notifier-hook")
private let cmd = HookInstaller.command(for: helper)

private func parse(_ data: Data) throws -> OrderedJSON { try OrderedJSON.parse(data) }
private func keys(_ json: OrderedJSON?) -> [String] {
    guard case let .object(members)? = json else { return [] }
    return members.map(\.0)
}

// MARK: OrderedJSON

@Test func orderedJSONKeepsKeyOrderAndRawNumbers() throws {
    let json = try parse(fixture("settings-user.json"))
    #expect(keys(json) == ["env", "attribution", "hooks", "enabledPlugins", "extraKnownMarketplaces", "effortLevel",
                           "skipDangerousModePermissionPrompt", "switchModelsOnFlag", "agentPushNotifEnabled", "modelSettings"])
    let text = String(decoding: json.serialized(), as: UTF8.self)
    #expect(text.contains("\"ratio\": 1.50"))
    #expect(text.contains("\"extraKnownMarketplaces\": {}"))
    #expect(text.contains("\"list\": []"))
    #expect(text.hasSuffix("}\n"))
}

@Test func orderedJSONRoundTripIsStable() throws {
    let once = try parse(fixture("settings-user.json")).serialized()
    #expect(try parse(once).serialized() == once)
    #expect(once == (try fixture("settings-user.json")))
}

@Test func orderedJSONStringsSurviveEscaping() throws {
    let original = "한글 \"quote\" \\ / é \n tab\t \u{01} 😀"
    let json = OrderedJSON.object([("s", .string(original))])
    guard case let .object(members) = try parse(json.serialized()), case let .string(back) = members[0].1 else {
        Issue.record("not a string"); return
    }
    #expect(back == original)
    #expect(String(decoding: json.serialized(), as: UTF8.self).contains("한글"))
}

@Test(arguments: ["{", #"{"a":1,}"#, "{} x", #"{"a" 1}"#, "[1 2]", #""\x""#, "tru", ""])
func orderedJSONRejectsBadInput(text: String) {
    #expect(throws: (any Error).self) { try OrderedJSON.parse(Data(text.utf8)) }
}

@Test func orderedJSONParsesEscapesAndSurrogates() throws {
    let json = try parse(Data(#"{"k":"é😀\/\n","n":-1.5e3,"t":true,"f":false,"z":null}"#.utf8))
    #expect(json == .object([("k", .string("é😀/\n")), ("n", .number("-1.5e3")), ("t", .bool(true)), ("f", .bool(false)), ("z", .null)]))
}

// MARK: HookInstaller

@Test func installKeepsUserHooks() throws {
    let out = try parse(HookInstaller.install(into: fixture("settings-user.json"), command: cmd))
    #expect(keys(out) == keys(try parse(fixture("settings-user.json"))))
    let hooks = out["hooks"]
    #expect(keys(hooks) == ["Stop"] + HookInstaller.events.filter { $0 != "Stop" })
    guard case let .array(stop)? = hooks?["Stop"] else { Issue.record("no Stop"); return }
    #expect(stop.count == 2)
    #expect(String(decoding: stop[0].serialized(), as: UTF8.self).contains("timeline-stop-hook"))
    #expect(String(decoding: stop[1].serialized(), as: UTF8.self).contains("notifier-hook"))
}

@Test func installIsIdempotent() throws {
    let once = try HookInstaller.install(into: fixture("settings-user.json"), command: cmd)
    #expect(try HookInstaller.install(into: once, command: cmd) == once)
}

@Test func installReplacesAnOlderHelperPath() throws {
    let old = HookInstaller.command(for: URL(fileURLWithPath: "/old/place/bin/notifier-hook"))
    let first = try HookInstaller.install(into: nil, command: old)
    let second = try HookInstaller.install(into: first, command: cmd)
    let text = String(decoding: second, as: UTF8.self)
    #expect(!text.contains("/old/place"))
    #expect(second == (try HookInstaller.install(into: nil, command: cmd)))
}

@Test func installIntoMissingFile() throws {
    let out = try parse(HookInstaller.install(into: nil, command: cmd))
    #expect(keys(out) == ["hooks"])
    #expect(keys(out["hooks"]) == HookInstaller.events)
}

@Test func entryShape() throws {
    let out = try parse(HookInstaller.install(into: nil, command: cmd))
    for event in HookInstaller.events {
        guard case let .array(groups)? = out["hooks"]?[event], groups.count == 1 else { Issue.record("missing group for \(event)"); continue }
        let group = groups[0]
        let expectedMatcher: OrderedJSON? = HookInstaller.matcherEvents.contains(event) ? .string("*") : nil
        #expect(group["matcher"] == expectedMatcher)
        #expect(group["hooks"] == .array([.object([
            ("type", .string("command")), ("command", .string(cmd)), ("async", .bool(true)), ("timeout", .number("10")),
        ])]))
    }
    #expect(HookInstaller.events == ["SessionStart", "UserPromptSubmit", "PreToolUse", "PostToolUse", "PostToolUseFailure",
                                     "PermissionRequest", "Notification", "Stop", "SessionEnd"])
}

@Test func uninstallRestores() throws {
    let user = try fixture("settings-user.json")
    let restored = try HookInstaller.uninstall(from: HookInstaller.install(into: user, command: cmd))
    #expect(try parse(restored) == parse(user))
    #expect(restored == user)
}

@Test func uninstallDropsEmptyContainers() throws {
    let out = try HookInstaller.uninstall(from: HookInstaller.install(into: nil, command: cmd))
    #expect(String(decoding: out, as: UTF8.self) == "{}\n")
}

@Test func uninstallKeepsUserEmptyContainersWeDidNotTouch() throws {
    let original = Data("{\n  \"hooks\": {\n    \"PreCompact\": []\n  },\n  \"permissions\": {}\n}\n".utf8)
    #expect(try HookInstaller.uninstall(from: HookInstaller.install(into: original, command: cmd)) == original)
}

@Test func isInstalledReflectsState() throws {
    let user = try fixture("settings-user.json")
    #expect(!HookInstaller.isInstalled(in: user, command: cmd))
    let installed = try HookInstaller.install(into: user, command: cmd)
    #expect(HookInstaller.isInstalled(in: installed, command: cmd))
    #expect(!HookInstaller.isInstalled(in: try HookInstaller.uninstall(from: installed), command: cmd))
}

@Test func badShapesThrow() throws {
    #expect(throws: InstallerError.invalidJSON) { try HookInstaller.install(into: fixture("settings-broken.json"), command: cmd) }
    #expect(throws: InstallerError.unexpectedShape("hooks")) { try HookInstaller.install(into: Data(#"{"hooks": []}"#.utf8), command: cmd) }
    #expect(throws: InstallerError.unexpectedShape("hooks.Stop")) { try HookInstaller.install(into: Data(#"{"hooks": {"Stop": {}}}"#.utf8), command: cmd) }
    #expect(throws: InstallerError.unexpectedShape("root")) { try HookInstaller.install(into: Data("[]".utf8), command: cmd) }
}

@Test func commandRunsTheHelperOnlyWhenItExists() {
    #expect(HookInstaller.command(for: URL(fileURLWithPath: "/tmp/a b/bin/notifier-hook"))
        == #"[ -x "/tmp/a b/bin/notifier-hook" ] && "/tmp/a b/bin/notifier-hook" || true"#)
    #expect(HookInstaller.command(for: URL(fileURLWithPath: "/tmp/$x`y\"z/bin/notifier-hook"))
        == #"[ -x "/tmp/\$x\`y\"z/bin/notifier-hook" ] && "/tmp/\$x\`y\"z/bin/notifier-hook" || true"#)
}

/// Runs a hook command the way Claude Code does (through the shell), with `input` on stdin.
private func runHook(_ command: String, input: String) throws -> (status: Int32, stderr: String) {
    let process = Process()
    process.executableURL = URL(fileURLWithPath: "/bin/sh")
    process.arguments = ["-c", command]
    let stdin = Pipe(), stderr = Pipe()
    process.standardInput = stdin
    process.standardError = stderr
    process.standardOutput = FileHandle.nullDevice
    try process.run()
    stdin.fileHandleForWriting.write(Data(input.utf8))
    try stdin.fileHandleForWriting.close()
    process.waitUntilExit()
    return (process.terminationStatus, String(decoding: stderr.fileHandleForReading.readDataToEndOfFile(), as: UTF8.self))
}

@Test func leftoverHookIsSilentOnceTheHelperIsGone() throws {
    // Pinch dragged to the Trash without "Uninstall": its hooks must not fail in every session.
    let missing = tempDir().appendingPathComponent("Pinch/bin/notifier-hook")
    let result = try runHook(HookInstaller.command(for: missing), input: "{}")
    #expect(result.status == 0)
    #expect(result.stderr.isEmpty)
}

@Test func hookPassesClaudeCodesInputToTheHelper() throws {
    let bin = tempDir().appendingPathComponent("Application Support/Pinch/bin")
    try FileManager.default.createDirectory(at: bin, withIntermediateDirectories: true)
    let helper = bin.appendingPathComponent("notifier-hook")
    try Data("#!/bin/sh\ncat > \"$(dirname \"$0\")/received\"\n".utf8).write(to: helper)
    try FileManager.default.setAttributes([.posixPermissions: 0o755], ofItemAtPath: helper.path)
    let input = #"{"hook_event_name":"Stop","session_id":"s1"}"#
    let result = try runHook(HookInstaller.command(for: helper), input: input)
    #expect(result.status == 0)
    #expect(try String(contentsOf: bin.appendingPathComponent("received"), encoding: .utf8) == input)
}

@Test func olderCommandFormNeedsAnUpgrade() throws {
    // v0.1.0 builds wrote the bare quoted path; the app rewrites those entries on launch.
    let bare = try HookInstaller.install(into: nil, command: "\"\(helper.path)\"")
    #expect(HookInstaller.needsUpgrade(in: bare, helper: helper))
    #expect(!HookInstaller.needsUpgrade(in: try HookInstaller.install(into: nil, command: cmd), helper: helper))
    #expect(!HookInstaller.needsUpgrade(in: try fixture("settings-user.json"), helper: helper))
    #expect(!HookInstaller.needsUpgrade(in: try fixture("settings-broken.json"), helper: helper))
}

@Test func uninstallLeavesAnotherCopysHooks() throws {
    // A dev copy (or a second install) keeps its helper elsewhere; removing ours must not remove it.
    let other = HookInstaller.command(for: URL(fileURLWithPath: "/tmp/dev root/bin/notifier-hook"))
    func group(_ command: String) -> OrderedJSON {
        .object([("hooks", .array([.object([("type", .string("command")), ("command", .string(command))])]))])
    }
    let both = OrderedJSON.object([("hooks", .object([("Stop", .array([group(cmd), group(other)]))]))]).serialized()
    let out = String(decoding: try HookInstaller.uninstall(from: both, marker: HookInstaller.marker(for: helper)), as: UTF8.self)
    #expect(!out.contains(helper.path))
    #expect(out.contains("/tmp/dev root/bin/notifier-hook"))
}

// MARK: SettingsFile

private func tempDir() -> URL {
    let url = FileManager.default.temporaryDirectory.appendingPathComponent("settings-\(UUID().uuidString)")
    try! FileManager.default.createDirectory(at: url, withIntermediateDirectories: true)
    return url.resolvingSymlinksInPath()
}

@Test func writeThroughSymlink() throws {
    let dir = tempDir()
    let fm = FileManager.default
    try fm.createDirectory(at: dir.appendingPathComponent("real"), withIntermediateDirectories: true)
    try fm.createDirectory(at: dir.appendingPathComponent("link"), withIntermediateDirectories: true)
    let real = dir.appendingPathComponent("real/settings.json")
    let link = dir.appendingPathComponent("link/settings.json")
    try Data("old\n".utf8).write(to: real)
    try fm.setAttributes([.posixPermissions: 0o600], ofItemAtPath: real.path)
    try fm.createSymbolicLink(at: link, withDestinationURL: real)

    let file = SettingsFile(url: link)
    #expect(try file.read() == Data("old\n".utf8))
    let backup = try #require(try file.write(Data("new\n".utf8), now: Date(timeIntervalSince1970: 1_795_877_716)))

    #expect(try fm.destinationOfSymbolicLink(atPath: link.path) == real.path)
    #expect(try Data(contentsOf: real) == Data("new\n".utf8))
    #expect(backup.deletingLastPathComponent() == real.deletingLastPathComponent())
    #expect(backup.lastPathComponent.hasPrefix("settings.json.bak-") && backup.lastPathComponent.count == "settings.json.bak-".count + 15)
    #expect(try Data(contentsOf: backup) == Data("old\n".utf8))
    #expect((try fm.attributesOfItem(atPath: real.path)[.posixPermissions] as? Int) == 0o600)
}

@Test func secondBackupInTheSameSecondGetsItsOwnName() throws {
    let url = tempDir().appendingPathComponent("settings.json")
    try Data("1".utf8).write(to: url)
    let file = SettingsFile(url: url)
    let now = Date(timeIntervalSince1970: 1_795_877_716)
    let a = try file.write(Data("2".utf8), now: now)
    let b = try file.write(Data("3".utf8), now: now)
    #expect(a != nil && b != nil && a != b)
    #expect(try Data(contentsOf: b!) == Data("2".utf8))
}

@Test func missingFileReadsNilAndWritesWithoutBackup() throws {
    let url = tempDir().appendingPathComponent("settings.json")
    let file = SettingsFile(url: url)
    #expect(try file.read() == nil)
    #expect(try file.write(Data("{}\n".utf8), now: Date()) == nil)
    #expect(try Data(contentsOf: url) == Data("{}\n".utf8))
}

/// Opt-in check against a real settings file (read only):
/// `NOTIFIER_SETTINGS_SAMPLE=/path/to/copy swift test --filter realSettingsRoundTrip`
@Test(.enabled(if: ProcessInfo.processInfo.environment["NOTIFIER_SETTINGS_SAMPLE"] != nil))
func realSettingsRoundTrip() throws {
    let url = URL(fileURLWithPath: ProcessInfo.processInfo.environment["NOTIFIER_SETTINGS_SAMPLE"]!)
    let original = try Data(contentsOf: url)
    let installed = try HookInstaller.install(into: original, command: cmd)
    #expect(HookInstaller.isInstalled(in: installed, command: cmd))
    #expect(try HookInstaller.uninstall(from: installed) == original)
}
