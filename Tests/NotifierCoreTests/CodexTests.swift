import Foundation
import Testing
@testable import NotifierCore

private let helper = URL(fileURLWithPath: "/Users/me/Library/Application Support/Pinch/bin/notifier-hook")
private let command = HookInstaller.command(for: helper, agent: .codex)
private let now = Date(timeIntervalSince1970: 1_798_297_000)

private func temporary(_ text: String, name: String = "file") throws -> URL {
    let dir = FileManager.default.temporaryDirectory.appendingPathComponent("codex-\(UUID().uuidString)")
    try FileManager.default.createDirectory(at: dir, withIntermediateDirectories: true)
    let url = dir.appendingPathComponent(name)
    try Data(text.utf8).write(to: url)
    return url
}

private func transcript(source: String, originator: String = "x") throws -> String {
    try temporary(#"{"type":"session_meta","payload":{"originator":"\#(originator)","source":"\#(source)","base_instructions":{"text":"\#(String(repeating: "a", count: 60_000))"}}}"# + "\n{}\n").path
}

private func event(_ name: String, source: String = "cli", ts: Double = 100, extra: String = "") throws -> HookEvent {
    let payload = #"{"session_id":"s","transcript_path":"\#(try transcript(source: source))","cwd":"/w/api","hook_event_name":"\#(name)"\#(extra)}"#
    return try HookPayload.makeEvent(agent: .codex, payload: Data(payload.utf8),
                                     environment: ["CLAUDE_CODE_ENTRYPOINT": "sdk-cli", "CLAUDE_PROJECT_DIR": "/elsewhere", "ITERM_SESSION_ID": "w0t0p0:U"],
                                     claudePID: 7, tty: "/dev/ttys001", now: Date(timeIntervalSince1970: ts))
}

// MARK: events and sessions

@Test func aCodexHookIgnoresTheClaudeSessionItWasStartedIn() throws {
    let e = try event("UserPromptSubmit", extra: #","prompt":"fix it""#)
    #expect(e.agent == .codex && e.projectDir == nil && e.origin.entrypoint == "codex-cli")
    var store = SessionStore()
    _ = store.apply(e, waitingGrace: 5)
    #expect(store.sessions["s"]?.agent == .codex && store.sessions["s"]?.folderName == "api")
}

@Test func codexExecNeverAlerts() throws {
    var store = SessionStore()
    #expect(store.apply(try event("Stop", source: "exec"), waitingGrace: 5).isEmpty)
    #expect(store.sessions.isEmpty)
}

@Test func aCodexTurnEndsWaitsAndIsInterrupted() throws {
    var store = SessionStore()
    _ = store.apply(try event("UserPromptSubmit", extra: #","prompt":"go""#), waitingGrace: 5)
    #expect(store.apply(try event("PermissionRequest", ts: 101, extra: #","tool_name":"Bash""#), waitingGrace: 5)
        .contains(.raise(sessionID: "s", kind: .waiting, at: Date(timeIntervalSince1970: 106))))
    #expect(store.apply(try event("Interrupt", ts: 102), waitingGrace: 5) == [.retract(sessionID: "s")])
    #expect(store.sessions["s"]?.state == .idle)
    #expect(store.apply(try event("Stop", ts: 103), waitingGrace: 5) == [.raise(sessionID: "s", kind: .done, at: Date(timeIntervalSince1970: 103))])
}

@Test func anUnreadableTranscriptStillGivesAnEvent() throws {
    let e = try HookPayload.makeEvent(agent: .codex, payload: Data(#"{"session_id":"s","hook_event_name":"Stop","transcript_path":null,"cwd":"/w"}"#.utf8),
                                      environment: [:], claudePID: 1, tty: nil, now: now)
    #expect(e.origin.entrypoint == nil && Interactivity.isInteractive(e.origin))
}

@Test func codexTitlesComeFromTheIndex() {
    let index = #"""
    {"id":"a","thread_name":"old"}
    {"id":"b","thread_name":"other a"}
    {"id":"a","thread_name":"Fix  the login"}
    {"id":"a","thread_name":" "}
    """#
    #expect(CodexIndex.title(for: "a", in: index) == "Fix the login")
    #expect(CodexIndex.title(for: "c", in: index) == nil)
}

@Test func filesFromBeforeCodexAreClaudes() throws {
    let snapshot = try #require(Snapshot.load(from: Bundle.module.url(forResource: "Fixtures/state-v0.1.0", withExtension: "json")!))
    #expect(snapshot.store.sessions.values.allSatisfy { $0.agent == .claude } && snapshot.codexAttention.lines.isEmpty)
    let old = try JSONDecoder().decode(AppPreferences.self, from: Data(#"{"onboardingDone":true}"#.utf8))
    #expect(old.agents == [.claude] && old.menuBarLayout == .sideBySide)
    let odd = try JSONDecoder().decode(AppPreferences.self, from: Data(#"{"agents":["codex","later-tool"]}"#.utf8))
    #expect(odd.agents == [.codex])
}

@Test func theLastToolStays() {
    var prefs = AppPreferences()
    prefs.setAgent(.codex, used: true)
    #expect(prefs.agents == [.claude, .codex])
    prefs.setAgent(.claude, used: false)
    prefs.setAgent(.codex, used: false)
    #expect(prefs.agents == [.codex])
}

@Test func aTerminalSessionBehindTheServerIsStillATerminals() throws {
    #expect(CodexTranscript.entrypoint(path: try transcript(source: "vscode", originator: "codex-tui")) == "codex-cli")
    #expect(CodexTranscript.entrypoint(path: try transcript(source: "vscode", originator: "codex_vscode")) == "codex-vscode")
}

@Test func aHookFromBeforeTheEndArrivingLateDoesntRestartTheTurn() throws {
    var store = SessionStore()
    _ = store.apply(try event("Stop", ts: 100, extra: #","turn_id":"t1""#), waitingGrace: 5)
    #expect(store.apply(try event("UserPromptSubmit", ts: 100.2, extra: #","turn_id":"t1""#), waitingGrace: 5).isEmpty)
    #expect(store.sessions["s"]?.state == .done)
    _ = store.apply(try event("PreToolUse", ts: 104, extra: #","turn_id":"t1""#), waitingGrace: 5)   // a Stop hook kept it going
    #expect(store.sessions["s"]?.state == .working)
    _ = store.apply(try event("Stop", ts: 105, extra: #","turn_id":"t1""#), waitingGrace: 5)
    _ = store.apply(try event("UserPromptSubmit", ts: 105.1, extra: #","turn_id":"t2""#), waitingGrace: 5)
    #expect(store.sessions["s"]?.state == .working)
}

// MARK: hooks.json

@Test func codexHooksGoInAndOutOfHooksJSON() throws {
    #expect(command == #"[ -x "/Users/me/Library/Application Support/Pinch/bin/notifier-hook" ] && "/Users/me/Library/Application Support/Pinch/bin/notifier-hook" codex || true"#)
    let mine = Data(#"{"hooks": {"Stop": [{"hooks": [{"type": "command", "command": "say done"}]}]}}"#.utf8)
    for original in [nil, Data(), mine] {
        let installed = try HookInstaller.install(into: original, command: command, agent: .codex)
        #expect(HookInstaller.isInstalled(in: installed, command: command, agent: .codex))
        #expect(HealthCheck.evaluate(settings: installed, command: command, agent: .codex) == .ok)
        #expect(try HookInstaller.install(into: installed, command: command, agent: .codex) == installed)
        let removed = try OrderedJSON.parse(HookInstaller.uninstall(from: installed, marker: HookInstaller.marker(for: helper)))
        #expect(removed == (original == mine ? try OrderedJSON.parse(mine) : .object([])))
    }
}

@Test func codexsLastEventsAreShortAndSessionEndIsNotAsync() throws {
    let root = try JSONSerialization.jsonObject(with: HookInstaller.install(into: nil, command: command, agent: .codex)) as? [String: Any]
    let hooks = try #require(root?["hooks"] as? [String: [[String: Any]]])
    #expect(Set(hooks.keys) == Set(HookInstaller.codexEvents))
    for (event, groups) in hooks {
        let entry = try #require((groups.first?["hooks"] as? [[String: Any]])?.first)
        #expect((entry["async"] as? Bool) == (event == "SessionEnd" ? nil : true))
        #expect((entry["timeout"] as? Int) == (["SessionEnd", "Interrupt"].contains(event) ? 3 : 10))
    }
}

// MARK: the terminal

private func terminal(_ pid: Int32, _ cwd: String = "/w/api", app: String = KnownApp.iterm) -> TerminalProcess {
    TerminalProcess(pid: pid, tty: "/dev/ttys00\(pid)", cwd: cwd, environment: ["ITERM_SESSION_ID": "w0t0p0:TAB\(pid)", "__CFBundleIdentifier": app])
}

private let served = Origin(itermSessionID: "w9t9p9:STALE", termSessionID: "STALE", bundleID: KnownApp.iterm, entrypoint: "codex-cli", claudePID: 99, viaServer: true)

@Test func aServedSessionGetsItsOwnTab() {
    let found = CodexTerminal.resolve(served, cwd: "/w/api", terminals: [terminal(1), terminal(2, "/w/web")], claimed: [], known: nil)
    #expect(found.itermSessionID == "w0t0p0:TAB1" && found.tty == "/dev/ttys001" && found.claudePID == 1)
}

@Test func aStaleTabIsNeverKept() {
    let none = CodexTerminal.resolve(served, cwd: "/w/api", terminals: [], claimed: [], known: nil)
    #expect(none.itermSessionID == nil && NavigationTarget.resolve(none, cwd: "/w/api") == .none)
    let two = CodexTerminal.resolve(served, cwd: "/w/api", terminals: [terminal(1), terminal(2)], claimed: [], known: nil)
    #expect(NavigationTarget.resolve(two, cwd: "/w/api") == .activate(bundleID: KnownApp.iterm))
    let apart = CodexTerminal.resolve(served, cwd: "/w/api", terminals: [terminal(1), terminal(2, app: KnownApp.terminal)], claimed: [], known: nil)
    #expect(NavigationTarget.resolve(apart, cwd: "/w/api") == .none)
}

@Test func aTerminalBelongsToOneSessionAndStaysIts() {
    let second = CodexTerminal.resolve(served, cwd: "/w/api", terminals: [terminal(1), terminal(2)], claimed: [1], known: nil)
    #expect(second.claudePID == 2)
    let later = CodexTerminal.resolve(served, cwd: "/w/api", terminals: [terminal(2), terminal(3)], claimed: [], known: second)
    #expect(later.claudePID == 2 && later.itermSessionID == "w0t0p0:TAB2")
}

@Test func aNewSessionInTheSameTerminalFindsIt() {
    // `/new`: the session before it still holds the terminal.
    let found = CodexTerminal.resolve(served, cwd: "/w/api", terminals: [terminal(1), terminal(2, "/w/web")], claimed: [1, 2], known: nil)
    #expect(found.claudePID == 1)
    let two = CodexTerminal.resolve(served, cwd: "/w/api", terminals: [terminal(1), terminal(2)], claimed: [1, 2], known: nil)
    #expect(two.tty == nil && two.bundleID == KnownApp.iterm)
}

@Test func aClosedTerminalIsntSwappedForTheServer() {
    let known = CodexTerminal.resolve(served, cwd: "/w/api", terminals: [terminal(1)], claimed: [], known: nil)
    #expect(CodexTerminal.resolve(served, cwd: "/w/api", terminals: [], claimed: [], known: known).claudePID == 1)
    #expect(CodexTerminal.resolve(served, cwd: "/w/api", terminals: [terminal(2)], claimed: [2], known: known).claudePID == 1)
    // Resumed in another terminal.
    #expect(CodexTerminal.resolve(served, cwd: "/w/api", terminals: [terminal(3)], claimed: [], known: known).claudePID == 3)
}

@Test func anUnknownMenuBarLayoutKeepsTheOtherSettings() throws {
    let saved = Data(#"{"menuBarLayout":"separate","soundEnabled":false,"agents":["claude","codex"]}"#.utf8)
    let preferences = try JSONDecoder().decode(AppPreferences.self, from: saved)
    #expect(preferences.menuBarLayout == .sideBySide)
    #expect(preferences.soundEnabled == false && preferences.agents == [.claude, .codex])
}

@Test func aDirectHookIsTakenAtItsWordAndAnEditorsServerOpensTheEditor() {
    var direct = served
    direct.viaServer = nil
    #expect(CodexTerminal.resolve(direct, cwd: "/w/api", terminals: [terminal(1)], claimed: [], known: nil) == direct)
    var editor = served
    editor.entrypoint = "codex-vscode"
    editor.bundleID = KnownApp.vscode
    let found = CodexTerminal.resolve(editor, cwd: "/w/api", terminals: [terminal(1)], claimed: [], known: nil)
    #expect(NavigationTarget.resolve(found, cwd: "/w/api") == .vscode(folder: "/w/api"))
}

@Test func processArgumentsAreParsed() throws {
    let bytes: [UInt8] = [2, 0, 0, 0] + Array("/bin/codex\0\0\0codex\0app-server\0A=1\0B=x=y\0\0junk".utf8)
    let parsed = try #require(ProcessInspector.parseArguments(bytes))
    #expect(parsed.arguments == ["codex", "app-server"] && parsed.environment == ["A": "1", "B": "x=y"])
    let own = try #require(ProcessInspector.arguments(of: getpid()))
    #expect(own.arguments.count == CommandLine.arguments.count && own.environment["PATH"] != nil)
    #expect(ProcessInspector.workingDirectory(of: getpid()) == FileManager.default.currentDirectoryPath)
}

// MARK: usage and trust

private func message(_ json: String) throws -> [String: Any] {
    try #require(JSONSerialization.jsonObject(with: Data(json.utf8)) as? [String: Any])
}

@Test func codexUsageIsReadByWindowLength() throws {
    let both = #"{"id":3,"result":{"rateLimits":{"primary":{"usedPercent":5,"windowDurationMins":300,"resetsAt":1798307221},"secondary":{"usedPercent":1,"windowDurationMins":10080,"resetsAt":1798894021}}}}"#
    let reading = try #require(CodexServer.parseUsage(message(both), now: now))
    #expect(reading.session == UsageWindow(usedPercentage: 5, resetsAt: Date(timeIntervalSince1970: 1_798_307_221)))
    #expect(reading.weekly?.usedPercentage == 1 && reading.observedAt == now)
    let week = #"{"id":3,"result":{"rateLimits":{"primary":{"usedPercent":9,"windowDurationMins":10080,"resetsAt":1798894021},"secondary":null}}}"#
    let only = try #require(CodexServer.parseUsage(message(week), now: now))
    #expect(only.session == nil && only.weekly?.usedPercentage == 9)
    #expect(CodexServer.parseUsage(try message(#"{"id":3,"error":{"code":-32600,"message":"sign in"}}"#), now: now) == nil)
}

@Test(arguments: [("trusted", true, CodexTrust.trusted), ("untrusted", true, .untrusted), ("modified", true, .untrusted), ("trusted", false, .disabled)])
func trustIsReadForPinchsHooksOnly(status: String, enabled: Bool, expected: CodexTrust) {
    func hook(_ command: String, _ status: String, _ enabled: Bool) -> [String: Any] { ["command": command, "trustStatus": status, "enabled": enabled] }
    let reply: [String: Any] = ["result": ["data": [["hooks": [hook("other", "untrusted", true), hook(command, "trusted", true), hook(command, status, enabled)]]]]]
    #expect(CodexServer.parseTrust(reply, command: command) == expected)
    #expect(CodexServer.parseTrust(reply, command: "absent") == .unknown)
}

@Test func theServerIsAskedAndStopped() async throws {
    let script = """
    #!/bin/bash
    [ "$1" = app-server ] && [ "$CODEX_HOME" = /h ] || exit 1
    for i in 1 2 3 4; do read -r line; done
    echo '{"method":"note","id":3}'
    echo '{"id":3,"result":{"rateLimits":{"primary":{"usedPercent":5,"windowDurationMins":300,"resetsAt":1798307221}}}}'
    echo '{"id":2,"result":{"data":[{"hooks":[{"command":"c","trustStatus":"trusted","enabled":true}]}]}}'
    sleep 30
    """
    let url = try temporary(script, name: "codex")
    try FileManager.default.setAttributes([.posixPermissions: 0o755], ofItemAtPath: url.path)
    let started = Date()
    let reply = await CodexServer.query(executable: url.path, path: "/usr/bin:/bin", codexHome: "/h", command: "c", version: "1", timeout: 10)
    #expect(reply?.usage?.session?.usedPercentage == 5 && reply?.trust == .trusted)
    #expect(Date().timeIntervalSince(started) < 8)
}

@Test func aServerThatHangsOrIsMissingGivesNothing() async throws {
    let url = try temporary("#!/bin/bash\nsleep 30\n", name: "codex")
    try FileManager.default.setAttributes([.posixPermissions: 0o755], ofItemAtPath: url.path)
    #expect(await CodexServer.query(executable: url.path, path: "/bin", codexHome: nil, command: "c", version: "1", timeout: 0.5) == nil)
    #expect(await CodexServer.query(executable: "/nope", path: "/bin", codexHome: nil, command: "c", version: "1", timeout: 0.5) == nil)
}

// MARK: menu bar and overlay

@Test func theMenuBarShowsOnlyTheToolsInUse() {
    for layout in MenuBarLayout.allCases {
        #expect(MenuBarPlan.items(layout: layout, agents: [.codex], latest: .claude) == [[.codex]])
        #expect(MenuBarPlan.items(layout: layout, agents: [.claude], latest: nil) == [[.claude]])
    }
    let both: [Agent] = [.codex, .claude]
    #expect(MenuBarPlan.items(layout: .sideBySide, agents: both, latest: nil) == [[.claude, .codex]])
    #expect(MenuBarPlan.items(layout: .latest, agents: both, latest: .codex) == [[.codex]])
    #expect(MenuBarPlan.items(layout: .claudeOnly, agents: both, latest: .codex) == [[.claude]])
    #expect(MenuBarPlan.items(layout: .codexOnly, agents: both, latest: .claude) == [[.codex]])
}

@Test func theLatestToolIsTheNewestAlertsElseTheLastActive() throws {
    var store = SessionStore()
    _ = store.apply(try event("Stop", ts: 50), waitingGrace: 5)
    _ = store.apply(HookEvent(ts: 60, event: "Stop", sessionID: "c"), waitingGrace: 5)
    #expect(MenuBarPlan.latest(newestAlert: nil, sessions: store.sessions.values) == .claude)
    #expect(MenuBarPlan.latest(newestAlert: .codex, sessions: store.sessions.values) == .codex)
}

@Test(arguments: [40.0, 1200, 2000, 2550])
func bothCharactersLandSideBySideOnScreen(x: Double) {
    let screen = CGRect(x: 0, y: 0, width: 2560, height: 1440), visible = CGRect(x: 0, y: 0, width: 2560, height: 1410)
    let lead = CGRect(x: x, y: 1415, width: 24, height: 24), own = CGRect(x: min(x + 60, 2540), y: 1415, width: 16, height: 24)
    let clawd = OverlayGeometry.compute(screenFrame: screen, visibleFrame: visible, statusBarThickness: 24, anchor: lead, paired: .claude, lead: lead)
    let codex = OverlayGeometry.compute(screenFrame: screen, visibleFrame: visible, statusBarThickness: 24, anchor: own,
                                        size: OverlayGeometry.codexLandedSize, paired: .codex, lead: lead)
    let a = clawd.spriteRect.offsetBy(dx: clawd.panel.minX, dy: clawd.panel.minY), b = codex.spriteRect.offsetBy(dx: codex.panel.minX, dy: codex.panel.minY)
    #expect(a.maxX < b.minX && b.minX - a.maxX < 20 && a.minY == b.minY && a.height == b.height)
    #expect(a.minX >= 0 && b.maxX <= 2560)
    #expect(codex.panel.minX + codex.start.x == own.midX)
    let bubble = CGRect(origin: clawd.bubbleOrigin(size: CGSize(width: 300, height: 40), beside: clawd.pairRect), size: CGSize(width: 300, height: 40))
    #expect(!bubble.intersects(clawd.pairRect) && bubble.minX >= 0 && bubble.maxX <= clawd.panel.width)
}

@Test func theCodexSkinHasEveryBodyFrame() throws {
    let url = URL(fileURLWithPath: #filePath).deletingLastPathComponent().deletingLastPathComponent().deletingLastPathComponent()
        .appendingPathComponent("Resources/Skins/codex/skin.json")
    let skin = try Skin.load(from: url)
    #expect(skin.width == 16 && skin.height == 16)
    for name in ["blink", "lookLeft", "lookRight", "worried"] { _ = try skin.rgba(frame: name) }
}

@Test func codexCanDoEveryMoveClawdCan() throws {
    let skins = URL(fileURLWithPath: #filePath).deletingLastPathComponent().deletingLastPathComponent().deletingLastPathComponent()
        .appendingPathComponent("Resources/Skins")
    let clawd = try Skin.load(from: skins.appendingPathComponent("clawd/skin.json")), codex = try Skin.load(from: skins.appendingPathComponent("codex/skin.json"))
    let motions = [ClawdMotions.screenIdle, ClawdMotions.cheer(bounces: 3, duration: 1), ClawdMotions.wait, ClawdMotions.wave(.left),
                   ClawdMotions.wave(.right), ClawdMotions.bow, ClawdMotions.doze, ClawdMotions.startled, ClawdMotions.dance]
    for motion in motions {
        for step in motion.steps { #expect(codex.hasStageFrame(step.frame), "\(step.frame)") }
        // And in a hat wherever Clawd wears one.
        for hat in [Hat.nightcap, .santa] {
            #expect(motion.wearing(hat, available: codex.hasStageFrame) == motion.wearing(hat, available: clawd.hasStageFrame))
        }
    }
}
