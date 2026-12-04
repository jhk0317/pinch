import Foundation
import Testing
@testable import NotifierCore

private let iTermEnv: [String: String] = [
    "TERM_PROGRAM": "iTerm.app",
    "ITERM_SESSION_ID": "w0t1p0:6F1C2D3E-0000-4000-8000-ABCDEFABCDEF",
    "TERM_SESSION_ID": "w0t1p0:6F1C2D3E-0000-4000-8000-ABCDEFABCDEF",
    "__CFBundleIdentifier": "com.googlecode.iterm2",
    "CLAUDE_CODE_ENTRYPOINT": "cli",
    "CLAUDE_CODE_SESSION_ATTENDED": "1",
    "HOME": "/Users/j",
]
private let now = Date(timeIntervalSince1970: 1_795_877_716.5)

private func make(_ payload: Data, env: [String: String] = iTermEnv) throws -> HookEvent {
    try HookPayload.makeEvent(payload: payload, environment: env, claudePID: 4242, tty: "/dev/ttys003", now: now)
}

private func json(_ object: [String: Any]) -> Data {
    try! JSONSerialization.data(withJSONObject: object)
}

@Test func mapsStopFields() throws {
    let e = try make(fixture("payload-stop.json"))
    #expect(e.v == 1 && e.ts == now.timeIntervalSince1970)
    #expect(e.event == "Stop" && e.sessionID == "09c7f111-aaaa")
    #expect(e.cwd == "/Users/j/Desktop/eeg-pipeline")
    #expect(e.transcriptPath == "/Users/j/.claude/projects/p/09c7f111.jsonl")
    #expect(e.backgroundTaskCount == 2 && e.sessionCronCount == 0)
}

@Test func mapsEnvironmentToOrigin() throws {
    let o = try make(fixture("payload-stop.json")).origin
    #expect(o.termProgram == "iTerm.app")
    #expect(o.itermSessionID == "w0t1p0:6F1C2D3E-0000-4000-8000-ABCDEFABCDEF")
    #expect(o.termSessionID == "w0t1p0:6F1C2D3E-0000-4000-8000-ABCDEFABCDEF")
    #expect(o.bundleID == "com.googlecode.iterm2")
    #expect(o.entrypoint == "cli" && o.attended == true)
    #expect(o.claudePID == 4242 && o.tty == "/dev/ttys003")
}

@Test(arguments: [("1", true), ("0", false), ("yes", nil)] as [(String, Bool?)])
func attendedParsing(raw: String, expected: Bool?) throws {
    var env = iTermEnv
    env["CLAUDE_CODE_SESSION_ATTENDED"] = raw
    #expect(try make(fixture("payload-stop.json"), env: env).origin.attended == expected)
}

@Test func mapsPermissionRequestAndNotification() throws {
    let p = try make(fixture("payload-permission-request.json"))
    #expect(p.event == "PermissionRequest" && p.toolName == "Bash")
    let n = try make(fixture("payload-notification.json"))
    #expect(n.notificationType == "permission_prompt" && n.message == "Claude needs your permission to use Bash")
}

@Test func countsTaskShapes() throws {
    let base: [String: Any] = ["session_id": "s", "hook_event_name": "Stop"]
    var object = base
    object["background_tasks"] = ["a": 1, "b": 2, "c": 3]
    object["session_crons"] = 4
    var e = try make(json(object))
    #expect(e.backgroundTaskCount == 3 && e.sessionCronCount == 4)
    e = try make(json(base))
    #expect(e.backgroundTaskCount == nil && e.sessionCronCount == nil)
}

@Test func truncatesLongPrompt() throws {
    let long = String(repeating: "가", count: 500)
    let e = try make(json(["session_id": "s", "hook_event_name": "UserPromptSubmit", "prompt": long]))
    #expect(e.prompt?.count == 201)
    #expect(e.prompt?.last == "…")
    let short = try make(json(["session_id": "s", "hook_event_name": "UserPromptSubmit", "prompt": "fix login"]))
    #expect(short.prompt == "fix login")
}

@Test func hugeToolResponseStaysSmall() throws {
    let huge = String(repeating: "x", count: 5_000_000)
    let e = try make(json([
        "session_id": "s", "hook_event_name": "PostToolUse", "tool_name": "Read",
        "tool_input": ["file_path": "/big"], "tool_response": huge,
    ]))
    #expect(try JSONEncoder().encode(e).count < 4096)
}

@Test func rejectsBadInput() {
    #expect(throws: HookPayloadError.notJSON) { try make(Data("nope".utf8)) }
    #expect(throws: HookPayloadError.notJSON) { try make(Data("[1,2]".utf8)) }
    #expect(throws: HookPayloadError.missingField("session_id")) { try make(json(["hook_event_name": "Stop"])) }
    #expect(throws: HookPayloadError.missingField("hook_event_name")) { try make(json(["session_id": "s"])) }
}

@Test func claudePIDPrefersEnvironment() {
    #expect(ProcessInspector.claudePID(environment: ["CLAUDE_PID": "123"], parentPID: 7) == 123)
    #expect(ProcessInspector.claudePID(environment: [:], parentPID: 7) == 7)
    #expect(ProcessInspector.claudePID(environment: ["CLAUDE_PID": "x"], parentPID: 7) == 7)
}

@Test func inspectsOwnProcess() {
    #expect(ProcessInspector.name(of: getpid())?.isEmpty == false)
    #expect(ProcessInspector.parentPID(of: getpid()) != nil)
    #expect(ProcessInspector.parentPID(of: 999_999) == nil)
    _ = ProcessInspector.ttyPath(of: getpid())   // may be nil under the test runner; must not crash
}

@Test func mapsStopHookActive() throws {
    let base: [String: Any] = ["session_id": "s", "hook_event_name": "Stop"]
    var object = base
    object["stop_hook_active"] = true
    #expect(try make(json(object)).stopHookActive == true)
    #expect(try make(json(base)).stopHookActive == nil)
}

@Test func keepsTheFolderTheSessionStartedIn() throws {
    // `cwd` follows Claude's `cd`; CLAUDE_PROJECT_DIR stays where the session started (hooks docs).
    var env = iTermEnv
    env["CLAUDE_PROJECT_DIR"] = "/Users/j"
    let e = try make(json(["session_id": "s", "hook_event_name": "Stop", "cwd": "/Users/j/.claude"]), env: env)
    #expect(e.cwd == "/Users/j/.claude")
    #expect(e.projectDir == "/Users/j")
    #expect(try make(json(["session_id": "s", "hook_event_name": "Stop"])).projectDir == nil)
}
