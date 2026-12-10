import Foundation
import Testing
@testable import NotifierCore

private func t(_ seconds: Double) -> Date { Date(timeIntervalSince1970: seconds) }

// MARK: when to run /usage on its own

@Test func refreshIsDueWhenTheNumbersAreOlderThanTheInterval() {
    let policy = UsageRefreshPolicy()
    #expect(policy.isDue(now: t(1000), newest: t(900), interval: 60, userIdle: 0, locked: false))
    #expect(!policy.isDue(now: t(1000), newest: t(950), interval: 60, userIdle: 0, locked: false))   // the status line just confirmed them
    #expect(policy.isDue(now: t(1000), newest: nil, interval: 60, userIdle: 0, locked: false))
    #expect(!policy.isDue(now: t(1000), newest: nil, interval: 0, userIdle: 0, locked: false))      // off
}

@Test func refreshWaitsWhileNobodyIsLooking() {
    let policy = UsageRefreshPolicy()
    #expect(!policy.isDue(now: t(1000), newest: t(0), interval: 60, userIdle: 0, locked: true))
    #expect(!policy.isDue(now: t(1000), newest: t(0), interval: 60, userIdle: UsageRefreshPolicy.idlePause, locked: false))
    #expect(policy.isDue(now: t(1000), newest: t(0), interval: 60, userIdle: UsageRefreshPolicy.idlePause - 1, locked: false))
}

@Test func oneRunAtATimeAndFailuresBackOff() {
    var policy = UsageRefreshPolicy()
    let first = policy.begin(now: t(1000)), second = policy.begin(now: t(1001))
    #expect(first && !second)
    #expect(!policy.isDue(now: t(2000), newest: nil, interval: 60, userIdle: 0, locked: false))     // still running
    policy.finish(.failed, now: t(1003))
    #expect(!policy.isDue(now: t(1100), newest: nil, interval: 60, userIdle: 0, locked: false))     // 120 s after one failure
    #expect(policy.isDue(now: t(1123), newest: nil, interval: 60, userIdle: 0, locked: false))
    _ = policy.begin(now: t(1123)); policy.finish(.failed, now: t(1124))
    #expect(!policy.isDue(now: t(1350), newest: nil, interval: 60, userIdle: 0, locked: false))     // 240 s after two
    #expect(policy.isDue(now: t(1364), newest: nil, interval: 60, userIdle: 0, locked: false))
    for i in 0..<10 { _ = policy.begin(now: t(2000 + Double(i))); policy.finish(.failed, now: t(2000 + Double(i))) }
    #expect(policy.isDue(now: t(2009 + UsageRefreshPolicy.maxBackoff), newest: nil, interval: 60, userIdle: 0, locked: false))
    _ = policy.begin(now: t(5000)); policy.finish(.refreshed, now: t(5003))
    #expect(policy.failures == 0)
}

@Test func outputThatIsNotUsageStopsAutomaticRunsUntilAManualOneWorks() {
    var policy = UsageRefreshPolicy()
    _ = policy.begin(now: t(1000)); policy.finish(.unrecognized, now: t(1003))
    #expect(policy.stopped)
    #expect(!policy.isDue(now: t(9000), newest: nil, interval: 60, userIdle: 0, locked: false))
    let manual = policy.begin(now: t(9000))
    #expect(manual)   // the refresh button still runs it
    policy.finish(.refreshed, now: t(9003))
    #expect(!policy.stopped)
    #expect(policy.isDue(now: t(9100), newest: t(9003), interval: 60, userIdle: 0, locked: false))
}

// MARK: what a run produced

@Test func aRunCountsOnlyWhenItPrintedUsageAndClaudeSavedNewNumbers() {
    let printed = "Current session: 8% used · resets Dec 4 at 2:20pm (Asia/Seoul)\n"
    let fresh = UsageReading(session: nil, weekly: UsageWindow(usedPercentage: 15, resetsAt: t(9000)), observedAt: t(1001))
    #expect(UsageCommand.outcome(exitCode: 0, output: printed, saved: fresh, startedAt: t(1000)) == .refreshed)
    // Claude Code saves /usage numbers at most once a minute: younger ones stay, and are as fresh as it gets.
    #expect(UsageCommand.outcome(exitCode: 0, output: printed, saved: fresh, startedAt: t(1010)) == .refreshed)
    #expect(UsageCommand.outcome(exitCode: 0, output: printed, saved: fresh, startedAt: t(1001 + UsageCommand.claudeSaveInterval)) == .failed)   // old numbers
    #expect(UsageCommand.outcome(exitCode: 0, output: printed, saved: nil, startedAt: t(1000)) == .failed)
    #expect(UsageCommand.outcome(exitCode: 1, output: "Not logged in", saved: fresh, startedAt: t(1000)) == .failed)
    // Anything else (an answer from a model, an API-key account's cost view): never run it on its own again.
    #expect(UsageCommand.outcome(exitCode: 0, output: "Sure! Here's your usage…", saved: fresh, startedAt: t(1000)) == .unrecognized)
}

@Test func theCommandAsksOnlyForUsage() {
    let args = UsageCommand.arguments
    #expect(Array(args.prefix(2)) == ["-p", "/usage"])
    // A model name that doesn't exist: if /usage ever reached a model, the request fails instead of using the plan.
    #expect(args.contains("--model") && args[args.firstIndex(of: "--model")! + 1] == UsageCommand.guardModel)
    #expect(args.contains("--no-session-persistence") && args.contains("--strict-mcp-config"))
    #expect(args.contains(UsageCommand.settings) && UsageCommand.settings.contains(#""disableAllHooks":true"#))
    // Claude Code otherwise makes a project folder (for auto-memory) for the folder it runs in.
    #expect(UsageCommand.settings.contains(#""autoMemoryEnabled":false"#))
    #expect(UsageCommand.environment["CLAUDE_CODE_SKIP_PROMPT_HISTORY"] == "1")
    // Background calls to the small model hit the guard too; no update starts inside a 3-second run.
    #expect(UsageCommand.environment["ANTHROPIC_DEFAULT_HAIKU_MODEL"] == UsageCommand.guardModel)
    #expect(UsageCommand.environment["ANTHROPIC_SMALL_FAST_MODEL"] == UsageCommand.guardModel)
    #expect(UsageCommand.environment["DISABLE_AUTOUPDATER"] == "1")
}

@Test func oddIntervalsSnapToTheChoicesInSettings() {
    #expect(UsageRefreshPolicy.normalizedInterval(0) == 0)
    #expect(UsageRefreshPolicy.normalizedInterval(-5) == 0)
    #expect(UsageRefreshPolicy.normalizedInterval(1) == 60)
    #expect(UsageRefreshPolicy.normalizedInterval(200) == 300)
    #expect(UsageRefreshPolicy.normalizedInterval(99_999) == 600)
    let decoded = try? JSONDecoder().decode(AppPreferences.self, from: Data(#"{"usageRefreshInterval":5}"#.utf8))
    #expect(decoded?.usageRefreshInterval == 60)
}

@Test func claudeStateLivesNextToTheConfigDirectory() {
    let custom: (String) -> Bool = { $0 == "/Users/j/work-claude/.claude.json" }
    #expect(ClaudeConfig.statePath(settingsPath: "/Users/j/.claude/settings.json", home: "/Users/j", fileExists: custom) == "/Users/j/.claude.json")
    #expect(ClaudeConfig.statePath(settingsPath: "/Users/j/work-claude/settings.json", home: "/Users/j", fileExists: custom) == "/Users/j/work-claude/.claude.json")
}

@Test func aSettingsFileOutsideAConfigFolderUsesTheDefaultAccount() {
    // A project's .claude/settings.json, or ~/.claude reached through a symlink: no state file there.
    let none: (String) -> Bool = { _ in false }
    #expect(ClaudeConfig.customConfigDir(settingsPath: "/Users/j/code/app/.claude/settings.json", home: "/Users/j", fileExists: none) == nil)
    #expect(ClaudeConfig.statePath(settingsPath: "/Users/j/dotfiles/claude/settings.json", home: "/Users/j", fileExists: none) == "/Users/j/.claude.json")
    #expect(UsageCommand.environment(settingsPath: "/Users/j/dotfiles/claude/settings.json", home: "/Users/j", fileExists: none)["CLAUDE_CONFIG_DIR"] == nil)
    // CLAUDE_CONFIG_DIR set to ~/.claude itself keeps its state inside.
    let inside: (String) -> Bool = { $0 == "/Users/j/.claude/.claude.json" }
    #expect(ClaudeConfig.customConfigDir(settingsPath: "/Users/j/.claude/settings.json", home: "/Users/j", fileExists: inside) == "/Users/j/.claude")
}

@Test func aCustomConfigFolderIsPassedToTheRun() {
    let custom: (String) -> Bool = { $0 == "/Users/j/work-claude/.claude.json" }
    #expect(UsageCommand.environment(settingsPath: "/Users/j/.claude/settings.json", home: "/Users/j", fileExists: custom) == UsageCommand.environment)
    #expect(UsageCommand.environment(settingsPath: "/Users/j/work-claude/settings.json", home: "/Users/j", fileExists: custom)
        == UsageCommand.environment.merging(["CLAUDE_CONFIG_DIR": "/Users/j/work-claude"]) { a, _ in a })
}

@Test func loginShellProbeGivesClaudeAndPath() {
    let output = "Welcome banner\n\(ClaudeLocator.marker)/Users/j/.local/bin/claude\n\(ClaudeLocator.marker)/usr/bin:/opt/homebrew/bin\n"
    #expect(ClaudeLocator.parseProbe(output) == ClaudeLocator.Found(executable: "/Users/j/.local/bin/claude", path: "/usr/bin:/opt/homebrew/bin"))
    #expect(ClaudeLocator.parseProbe("\(ClaudeLocator.marker)\n\(ClaudeLocator.marker)/usr/bin\n") == nil)   // not installed
    #expect(ClaudeLocator.parseProbe("no markers") == nil)
}

@Test func anAliasedClaudeStillGivesThePath() {
    // `alias claude=~/.claude/local/claude` (the old local installer): no file found, but the PATH (nvm's node) is kept.
    let output = "\(ClaudeLocator.marker)alias claude=~/.claude/local/claude\n\(ClaudeLocator.marker)/Users/j/.nvm/versions/node/v22/bin:/usr/bin\n"
    #expect(ClaudeLocator.parseProbe(output) == nil)
    #expect(ClaudeLocator.probedPath(output) == "/Users/j/.nvm/versions/node/v22/bin:/usr/bin")
    #expect(ClaudeLocator.probedPath("no markers") == nil)
    #expect(ClaudeLocator.probeScript.contains("whence -p claude"))   // zsh: the file, not the alias
}

// MARK: running it

private func script(_ body: String) throws -> URL {
    let dir = FileManager.default.temporaryDirectory.appendingPathComponent("pinch-usage-\(UUID().uuidString)")
    try FileManager.default.createDirectory(at: dir, withIntermediateDirectories: true)
    let url = dir.appendingPathComponent("claude")
    try "#!/bin/sh\n\(body)\n".write(to: url, atomically: true, encoding: .utf8)
    try FileManager.default.setAttributes([.posixPermissions: 0o755], ofItemAtPath: url.path)
    return url
}

@Test func theRunnerPassesTheArgumentsAndReturnsWhatWasPrinted() async throws {
    let fake = try script(#"printf '%s|' "$@"; echo; echo "history=$CLAUDE_CODE_SKIP_PROMPT_HISTORY"; echo "Current session: 8% used""#)
    let result = await UsageCommandRunner.run(executable: fake, path: "/usr/bin:/bin", directory: fake.deletingLastPathComponent(), timeout: 10)
    #expect(result.exitCode == 0)
    #expect(result.output.contains(UsageCommand.arguments.joined(separator: "|") + "|"))
    #expect(result.output.contains("history=1") && result.output.contains("8% used"))
}

@Test func theRunnerPassesOtherArgumentsWithTheEmptyOneIntact() async throws {
    // Starting the next session: `--tools ""` must reach claude as an empty argument, not vanish.
    let fake = try script(#"printf '[%s]' "$@"; echo; echo "haiku=$ANTHROPIC_DEFAULT_HAIKU_MODEL""#)
    let result = await UsageCommandRunner.run(executable: fake, arguments: SessionKickoffCommand.arguments, path: "/usr/bin:/bin",
                                              directory: fake.deletingLastPathComponent(), timeout: 10,
                                              extra: SessionKickoffCommand.environment(settingsPath: "/x/settings.json", home: "/x", fileExists: { _ in false }))
    #expect(result.output.contains(SessionKickoffCommand.arguments.map { "[\($0)]" }.joined()))
    #expect(result.output.contains("[--tools][]"))
    #expect(result.output.contains("haiku=\n") || result.output.hasSuffix("haiku="))   // the guard model stays out
}

@Test func theRunnerStopsACommandThatHangs() async throws {
    let fake = try script("sleep 30")
    let clock = ContinuousClock.now
    let result = await UsageCommandRunner.run(executable: fake, path: "/usr/bin:/bin", directory: fake.deletingLastPathComponent(), timeout: 1)
    #expect(result.exitCode != 0)
    #expect(ContinuousClock.now - clock < .seconds(5))
}

@Test func theRunGetsNoneOfPinchsOpenFiles() async throws {
    // Like the instance lock: if claude inherited it, a run still going when Pinch quits would block the next launch.
    let held = open("/dev/null", O_RDONLY)
    defer { close(held) }
    let fake = try script("if [ -e /dev/fd/\(held) ]; then echo leaked; else echo clean; fi")
    let result = await UsageCommandRunner.run(executable: fake, path: "/usr/bin:/bin", directory: fake.deletingLastPathComponent(), timeout: 10)
    #expect(result.output.contains("clean"))
}

@Test func theRunnerReportsAMissingProgram() async {
    let result = await UsageCommandRunner.run(executable: URL(fileURLWithPath: "/nonexistent/claude"), path: "/usr/bin",
                                              directory: FileManager.default.temporaryDirectory, timeout: 1)
    #expect(result.exitCode != 0)
}

// MARK: against the real Claude Code (PINCH_LIVE_USAGE=1 swift test --filter liveUsageRefresh)

@Test(.enabled(if: ProcessInfo.processInfo.environment["PINCH_LIVE_USAGE"] == "1"))
func liveUsageRefreshAgainstTheRealClaude() async throws {
    let probe = Process()
    probe.executableURL = URL(fileURLWithPath: ProcessInfo.processInfo.environment["SHELL"] ?? "/bin/zsh")
    probe.arguments = ["-l", "-i", "-c", ClaudeLocator.probeScript]
    let pipe = Pipe()
    probe.standardOutput = pipe
    probe.standardError = FileHandle.nullDevice
    try probe.run()
    let probed = pipe.fileHandleForReading.readDataToEndOfFile()
    probe.waitUntilExit()
    let found = try #require(ClaudeLocator.parseProbe(String(decoding: probed, as: UTF8.self)))
    let home = FileManager.default.homeDirectoryForCurrentUser.path
    let settings = ProcessInfo.processInfo.environment["CLAUDE_CONFIG_DIR"].map { $0 + "/settings.json" } ?? home + "/.claude/settings.json"
    let started = Date()
    let result = await UsageCommandRunner.run(executable: URL(fileURLWithPath: found.executable), path: found.path,
                                              directory: FileManager.default.temporaryDirectory, timeout: UsageCommand.timeout,
                                              extra: UsageCommand.environment(settingsPath: settings, home: home, fileExists: FileManager.default.fileExists(atPath:)))
    let state = URL(fileURLWithPath: ClaudeConfig.statePath(settingsPath: settings, home: home, fileExists: FileManager.default.fileExists(atPath:)))
    let saved = (try? Data(contentsOf: state)).flatMap(UsageReading.parse(claudeState:))
    #expect(UsageCommand.outcome(exitCode: result.exitCode, output: result.output, saved: saved, startedAt: started) == .refreshed)
}
