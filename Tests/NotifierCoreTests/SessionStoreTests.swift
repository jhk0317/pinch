import Foundation
import Testing
@testable import NotifierCore

private let grace: TimeInterval = 5
private let cli = Origin(entrypoint: "cli", attended: true, claudePID: 100)

private func ev(
    _ name: String, _ id: String = "s1", ts: Double = 1000, cwd: String? = "/Users/j/Desktop/eeg-pipeline",
    prompt: String? = nil, type: String? = nil, tool: String? = nil, bg: Int? = nil, cron: Int? = nil,
    origin: Origin = cli
) -> HookEvent {
    HookEvent(ts: ts, event: name, sessionID: id, cwd: cwd, prompt: prompt, notificationType: type,
              toolName: tool, backgroundTaskCount: bg, sessionCronCount: cron, origin: origin)
}

private func date(_ ts: Double) -> Date { Date(timeIntervalSince1970: ts) }

/// A store whose session s1 is in `state`, reached through real events.
private func store(in state: SessionState) -> SessionStore {
    var s = SessionStore()
    _ = s.apply(ev("SessionStart", ts: 1), waitingGrace: grace)
    switch state {
    case .idle: break
    case .working: _ = s.apply(ev("UserPromptSubmit", ts: 2, prompt: "go"), waitingGrace: grace)
    case .done: _ = s.apply(ev("Stop", ts: 2, bg: 0, cron: 0), waitingGrace: grace)
    case .waiting: _ = s.apply(ev("PermissionRequest", ts: 2, tool: "Bash"), waitingGrace: grace)
    case .backgroundWait: _ = s.apply(ev("Stop", ts: 2, bg: 1, cron: 0), waitingGrace: grace)
    case .looping: _ = s.apply(ev("Stop", ts: 2, bg: 0, cron: 1), waitingGrace: grace)
    }
    #expect(s.sessions["s1"]?.state == state)
    return s
}

// MARK: transition table

@Test func sessionStartCreatesIdle() {
    var s = SessionStore()
    #expect(s.apply(ev("SessionStart"), waitingGrace: grace) == [])
    #expect(s.sessions["s1"]?.state == .idle)
    #expect(s.sessions["s1"]?.cwd == "/Users/j/Desktop/eeg-pipeline")
}

@Test func sessionStartKeepsStateOfKnownSession() {
    var s = store(in: .working)
    #expect(s.apply(ev("SessionStart", ts: 3), waitingGrace: grace) == [])
    #expect(s.sessions["s1"]?.state == .working)
}

@Test func promptSubmitStartsWork() {
    var s = store(in: .done)
    #expect(s.apply(ev("UserPromptSubmit", ts: 3, prompt: "fix login"), waitingGrace: grace) == [.retract(sessionID: "s1")])
    #expect(s.sessions["s1"]?.state == .working)
    #expect(s.sessions["s1"]?.lastPrompt == "fix login")
}

@Test func taskNotificationResumeKeepsLastPrompt() {
    var s = store(in: .backgroundWait)
    _ = s.apply(ev("UserPromptSubmit", ts: 1.5, prompt: "build it"), waitingGrace: grace)
    _ = s.apply(ev("Stop", ts: 2, bg: 1, cron: 0), waitingGrace: grace)
    let fx = s.apply(ev("UserPromptSubmit", ts: 3, prompt: "<task-notification>\n<task-id>b1</task-id>"), waitingGrace: grace)
    #expect(fx == [.retract(sessionID: "s1")])
    #expect(s.sessions["s1"]?.state == .working)
    #expect(s.sessions["s1"]?.lastPrompt == "build it")
}

@Test func stopWithBackgroundTasksWaitsQuietly() {
    var s = store(in: .working)
    #expect(s.apply(ev("Stop", ts: 3, bg: 2, cron: 0), waitingGrace: grace) == [.retract(sessionID: "s1")])
    #expect(s.sessions["s1"]?.state == .backgroundWait)
}

@Test func stopWithCronsLoopsQuietly() {
    var s = store(in: .working)
    #expect(s.apply(ev("Stop", ts: 3, bg: 0, cron: 1), waitingGrace: grace) == [.retract(sessionID: "s1")])
    #expect(s.sessions["s1"]?.state == .looping)
}

@Test(arguments: [(Int?(0), Int?(0)), (nil, nil)])
func stopRaisesDone(bg: Int?, cron: Int?) {
    var s = store(in: .working)
    #expect(s.apply(ev("Stop", ts: 3, bg: bg, cron: cron), waitingGrace: grace) == [.raise(sessionID: "s1", kind: .done, at: date(3))])
    #expect(s.sessions["s1"]?.state == .done)
}

@Test func permissionRequestFromCLIWaitsForThePrompt() {
    // CLI sessions get Notification(permission_prompt) only while the prompt is still open (~6 s),
    // so a quick approval never alerts and a long approved tool never looks like a wait (final review I2).
    var s = store(in: .working)
    #expect(s.apply(ev("PermissionRequest", ts: 3, tool: "Bash"), waitingGrace: grace) == [])
    #expect(s.sessions["s1"]?.state == .waiting)
    #expect(s.sessions["s1"]?.waitingDetail == "Bash")
    #expect(s.apply(ev("Notification", ts: 9, type: "permission_prompt"), waitingGrace: grace)
            == [.raise(sessionID: "s1", kind: .waiting, at: date(9))])
}

@Test(arguments: ["claude-vscode", "claude-desktop"])
func permissionRequestFromIDEAndDesktopUsesGrace(entrypoint: String) {
    var s = SessionStore()
    let origin = Origin(entrypoint: entrypoint, claudePID: 100)
    _ = s.apply(ev("UserPromptSubmit", ts: 1, origin: origin), waitingGrace: grace)
    #expect(s.apply(ev("PermissionRequest", ts: 3, tool: "Bash", origin: origin), waitingGrace: grace)
            == [.raise(sessionID: "s1", kind: .waiting, at: date(8))])
}

@Test(arguments: ["elicitation_dialog", "elicitation_url_dialog"])
func elicitationRaisesAfterGrace(type: String) {
    var s = store(in: .working)
    #expect(s.apply(ev("Notification", ts: 3, type: type), waitingGrace: grace)
            == [.raise(sessionID: "s1", kind: .waiting, at: date(8))])
    #expect(s.sessions["s1"]?.state == .waiting)
}

@Test func permissionPromptAlwaysRaisesNow() {
    var s = store(in: .working)
    #expect(s.apply(ev("Notification", ts: 3, type: "permission_prompt"), waitingGrace: grace)
            == [.raise(sessionID: "s1", kind: .waiting, at: date(3))])
    #expect(s.apply(ev("Notification", ts: 4, type: "permission_prompt"), waitingGrace: grace)
            == [.raise(sessionID: "s1", kind: .waiting, at: date(4))])
    #expect(s.sessions["s1"]?.state == .waiting)
}

@Test(arguments: ["idle_prompt", "auth_success", "agent_completed"])
func otherNotificationsAreIgnored(type: String) {
    var s = store(in: .done)
    #expect(s.apply(ev("Notification", ts: 3, type: type), waitingGrace: grace) == [])
    #expect(s.sessions["s1"]?.state == .done)
}

@Test(arguments: ["PostToolUse", "PostToolUseFailure"],
      [SessionState.waiting, .done, .backgroundWait, .looping, .idle])
func postToolUseMeansWorking(event: String, from: SessionState) {
    var s = store(in: from)
    #expect(s.apply(ev(event, ts: 3, tool: "Bash"), waitingGrace: grace) == [.retract(sessionID: "s1")])
    #expect(s.sessions["s1"]?.state == .working)
}

@Test(arguments: [SessionState.done, .backgroundWait, .looping, .idle])
func preToolUseMeansSelfResume(from: SessionState) {
    var s = store(in: from)
    #expect(s.apply(ev("PreToolUse", ts: 3, tool: "Read"), waitingGrace: grace) == [.retract(sessionID: "s1")])
    #expect(s.sessions["s1"]?.state == .working)
}

@Test func preToolUseDoesNotClearWaiting() {
    var s = store(in: .waiting)
    #expect(s.apply(ev("PreToolUse", ts: 3, tool: "Read"), waitingGrace: grace) == [])
    #expect(s.sessions["s1"]?.state == .waiting)
}

@Test func toolEventsWhileWorkingAreQuiet() {
    var s = store(in: .working)
    #expect(s.apply(ev("PreToolUse", ts: 3), waitingGrace: grace) == [])
    #expect(s.apply(ev("PostToolUse", ts: 4), waitingGrace: grace) == [])
}

@Test func sessionEndRemoves() {
    var s = store(in: .done)
    #expect(s.apply(ev("SessionEnd", ts: 3), waitingGrace: grace) == [.retract(sessionID: "s1")])
    #expect(s.sessions["s1"] == nil)
}

@Test func nonInteractiveIsIgnored() {
    var s = SessionStore()
    let headless = Origin(entrypoint: "sdk-cli", attended: false)
    #expect(s.apply(ev("SessionStart", origin: headless), waitingGrace: grace) == [])
    #expect(s.apply(ev("Stop", origin: headless), waitingGrace: grace) == [])
    #expect(s.sessions.isEmpty)
}

@Test func unknownEventIsIgnored() {
    var s = SessionStore()
    #expect(s.apply(ev("SubagentStop"), waitingGrace: grace) == [])
    #expect(s.sessions.isEmpty)
}

// MARK: robustness

@Test func unknownSessionIsUpserted() {
    var s = SessionStore()
    #expect(s.apply(ev("Stop", "late", ts: 5), waitingGrace: grace) == [.raise(sessionID: "late", kind: .done, at: date(5))])
    #expect(s.sessions["late"]?.state == .done)
}

@Test func burstAfterStop() {
    var s = store(in: .working)
    var effects = s.apply(ev("Stop", ts: 3, bg: 0, cron: 0), waitingGrace: grace)
    for i in 0..<500 { effects += s.apply(ev("PreToolUse", ts: 4 + Double(i) * 0.01), waitingGrace: grace) }
    #expect(effects == [.raise(sessionID: "s1", kind: .done, at: date(3)), .retract(sessionID: "s1")])
    #expect(s.sessions["s1"]?.state == .working)
}

@Test func latestEventUpdatesCwdAndTime() {
    var s = store(in: .working)
    _ = s.apply(ev("PostToolUse", ts: 9, cwd: "/new/place"), waitingGrace: grace)
    _ = s.apply(ev("PostToolUse", ts: 10, cwd: nil), waitingGrace: grace)
    #expect(s.sessions["s1"]?.cwd == "/new/place")
    #expect(s.sessions["s1"]?.lastEventAt == date(10))
}

@Test func keepsLatestTranscriptPath() {
    var s = SessionStore()
    var e = ev("UserPromptSubmit", ts: 1)
    e.transcriptPath = "/t/a.jsonl"
    _ = s.apply(e, waitingGrace: grace)
    var later = ev("PostToolUse", ts: 2)
    later.transcriptPath = nil
    _ = s.apply(later, waitingGrace: grace)
    #expect(s.sessions["s1"]?.transcriptPath == "/t/a.jsonl")
}

// MARK: naming and ordering

@Test func displayNameUsesFolder() {
    var s = SessionStore()
    _ = s.apply(ev("SessionStart", cwd: "/Users/j/Desktop/내 프로젝트"), waitingGrace: grace)
    #expect(s.displayName(for: "s1") == "내 프로젝트")
}

@Test func setAITitleReportsAChange() {
    var s = SessionStore()
    _ = s.apply(ev("UserPromptSubmit", cwd: "/a/api", prompt: "fix login"), waitingGrace: grace)
    let first = s.setAITitle("Login bug", for: "s1")
    let same = s.setAITitle(" Login  bug ", for: "s1")   // same once flattened
    let blank = s.setAITitle("  ", for: "s1")
    let unknown = s.setAITitle("Login bug", for: "nobody")
    #expect(first && !same && !blank && !unknown)
    #expect(s.displayName(for: "s1") == "api · Login bug")
}

@Test func duplicateNamesGetPromptSuffix() {
    var s = SessionStore()
    _ = s.apply(ev("UserPromptSubmit", "a", cwd: "/a/api", prompt: "fix login"), waitingGrace: grace)
    _ = s.apply(ev("UserPromptSubmit", "b", cwd: "/b/api", prompt: "write docs for the whole public API"), waitingGrace: grace)
    _ = s.apply(ev("SessionStart", "c", cwd: "/c/api"), waitingGrace: grace)
    _ = s.apply(ev("SessionStart", "d", cwd: "/d/web"), waitingGrace: grace)
    #expect(s.displayName(for: "a") == "api · fix login")
    #expect(s.displayName(for: "b") == "api · write docs for the w…")
    #expect(s.displayName(for: "b", maxLength: 30) == "api · write docs for the whole publi…")
    #expect(s.displayName(for: "c") == "api")
    #expect(s.displayName(for: "d") == "web")
}

/// Without a length a name is the menu's: short whatever the bubble's length is (Settings › Session name length),
/// because 1.0.2's long names pushed the menu past 600 pt.
@Test func menuNamesStayShort() {
    #expect(SessionStore.menuNameLength == NameLength.short.characters)
}

@Test func orderedForMenu() {
    var s = SessionStore()
    _ = s.apply(ev("UserPromptSubmit", "idle", ts: 1), waitingGrace: grace)
    _ = s.markInterrupted("idle", now: date(1))
    _ = s.apply(ev("Stop", "loop", ts: 2, bg: 0, cron: 1), waitingGrace: grace)
    _ = s.apply(ev("Stop", "bg", ts: 3, bg: 1, cron: 0), waitingGrace: grace)
    _ = s.apply(ev("UserPromptSubmit", "work", ts: 4), waitingGrace: grace)
    _ = s.apply(ev("Stop", "doneOld", ts: 5), waitingGrace: grace)
    _ = s.apply(ev("PermissionRequest", "wait", ts: 6), waitingGrace: grace)
    _ = s.apply(ev("Stop", "doneNew", ts: 7), waitingGrace: grace)
    #expect(s.orderedForMenu.map(\.id) == ["doneNew", "wait", "doneOld", "work", "bg", "loop", "idle"])
}

// MARK: pruning and interrupts

@Test func pruneDeadProcess() {
    var s = store(in: .working)
    _ = s.apply(ev("SessionStart", "nopid", origin: Origin(entrypoint: "cli")), waitingGrace: grace)
    #expect(s.prune(now: date(10), isAlive: { _ in false }) == [.retract(sessionID: "s1")])
    #expect(s.sessions["s1"] == nil)
    #expect(s.sessions["nopid"] != nil)
}

@Test func unacknowledgedDoneSurvivesItsProcess() {
    // The Desktop app may end its claude process after each turn; the alert must stay until checked.
    var s = store(in: .done)
    #expect(s.prune(now: date(10), isAlive: { _ in false }) == [])
    #expect(s.sessions["s1"]?.state == .done)
    _ = s.acknowledge("s1", now: date(11))
    #expect(s.prune(now: date(12), isAlive: { _ in false }) == [.retract(sessionID: "s1")])
}

@Test func acknowledgingDoneMakesItIdle() {
    var s = store(in: .done)
    #expect(s.acknowledge("s1", now: date(20)) == [.retract(sessionID: "s1")])
    #expect(s.sessions["s1"]?.state == .idle && s.sessions["s1"]?.stateSince == date(20))
    var w = store(in: .waiting)
    #expect(w.acknowledge("s1", now: date(20)) == [])
    #expect(w.sessions["s1"]?.state == .waiting)
    var none = SessionStore()
    #expect(none.acknowledge("nope", now: date(20)) == [])
}

@Test func pruneIdle() {
    var s = store(in: .idle)
    #expect(s.prune(now: date(1 + 3600), isAlive: { _ in true }) == [])
    #expect(s.prune(now: date(1 + 86_401), isAlive: { _ in true }) == [.retract(sessionID: "s1")])
    #expect(s.sessions.isEmpty)
}

@Test(arguments: [SessionState.working, .waiting])
func markInterruptedEndsWorkOrWait(from: SessionState) {
    var s = store(in: from)
    #expect(s.markInterrupted("s1", now: date(50)) == [.retract(sessionID: "s1")])
    #expect(s.sessions["s1"]?.state == .idle)
}

@Test(arguments: [SessionState.done, .idle, .backgroundWait, .looping])
func markInterruptedLeavesOtherStates(from: SessionState) {
    var s = store(in: from)
    #expect(s.markInterrupted("s1", now: date(50)) == [])
    #expect(s.sessions["s1"]?.state == from)
}

@Test func spareSessionsStayOutOfTheMenuUntilUsed() {
    var s = SessionStore()
    let spare = Origin(entrypoint: "cli", attended: false, claudePID: 7)
    _ = s.apply(ev("SessionStart", "spare", origin: spare), waitingGrace: grace)
    #expect(s.sessions["spare"] != nil)
    #expect(s.orderedForMenu.isEmpty)
    _ = s.apply(ev("UserPromptSubmit", "spare", ts: 2, prompt: "hi", origin: spare), waitingGrace: grace)
    #expect(s.orderedForMenu.map(\.id) == ["spare"])
}

@Test func transcriptProbe() {
    let interrupted = """
    {"type":"assistant","message":{"content":"1\\n2\\n3"}}
    {"type":"user","message":{"content":[{"type":"text","text":"[Request interrupted by user]"}]}}
    """
    let resumed = interrupted + "\n" + #"{"type":"assistant","message":{"content":"ok"}}"#
    #expect(TranscriptProbe.wasInterrupted(tail: interrupted))
    #expect(!TranscriptProbe.wasInterrupted(tail: resumed))
    #expect(!TranscriptProbe.wasInterrupted(tail: ""))
    // Real transcripts write meta entries after the marker (docs/verification.md).
    let withMeta = interrupted + "\n" + #"{"type":"api-request-blob","message":{"content":[{"type":"text","text":"x"}]}}"#
        + "\n" + #"{"type":"file-history-snapshot","snapshot":{}}"#
    #expect(TranscriptProbe.wasInterrupted(tail: withMeta))
    let denied = #"{"type":"user","message":{"content":[{"type":"text","text":"[Request interrupted by user for tool use]"}]}}"#
    #expect(TranscriptProbe.wasInterrupted(tail: "partial line without start\n" + denied))
}

@Test func stopFromAStopHookLoopWaitsBeforeAlerting() {
    // A blocking Stop hook makes Claude continue; only its Stops carry stop_hook_active.
    var s = store(in: .working)
    var e = ev("Stop", ts: 3, bg: 0, cron: 0)
    e.stopHookActive = true
    #expect(s.apply(e, waitingGrace: grace) == [.raise(sessionID: "s1", kind: .done, at: date(3 + SessionStore.stopHookDelay))])
    var plain = store(in: .working)
    #expect(plain.apply(ev("Stop", ts: 3, bg: 0, cron: 0), waitingGrace: grace) == [.raise(sessionID: "s1", kind: .done, at: date(3))])
}

@Test func aSessionKeepsItsNameWhenClaudeChangesFolder() {
    // Claude ran `cd ~/.claude` in a session started in ~: the alert must still say "j", not ".claude".
    var s = SessionStore()
    var start = ev("SessionStart", ts: 1, cwd: "/Users/j")
    start.projectDir = "/Users/j"
    _ = s.apply(start, waitingGrace: grace)
    var stop = ev("Stop", ts: 2, cwd: "/Users/j/.claude", bg: 0, cron: 0)
    stop.projectDir = "/Users/j"
    _ = s.apply(stop, waitingGrace: grace)
    #expect(s.sessions["s1"]?.cwd == "/Users/j")
    #expect(s.displayName(for: "s1") == "j")
    // An event from an older helper (no project folder) still names the session by cwd.
    _ = s.apply(ev("UserPromptSubmit", "s2", ts: 3, cwd: "/Users/j/Desktop/eeg-pipeline", prompt: "go"), waitingGrace: grace)
    #expect(s.sessions["s2"]?.cwd == "/Users/j/Desktop/eeg-pipeline")
}

// MARK: a session Claude Code moved into another one (parked into a background job, forked on resume)

@Test func transcriptProbeFindsTheSessionItContinuedIn() {
    let moved = """
    {"type":"assistant","message":{"content":"ok"}}
    {"type":"system","subtype":"turn_duration"}
    {"type":"continued-in","timestamp":"2026-12-04T04:56:39.191Z","sessionId":"old","continuedInSessionId":"new-id"}
    """
    #expect(TranscriptProbe.continuedIn(tail: moved) == "new-id")
    // Resumed again afterwards: the conversation is back in this session.
    #expect(TranscriptProbe.continuedIn(tail: moved + "\n{\"type\":\"user\",\"message\":{\"content\":\"hi\"}}") == nil)
    #expect(TranscriptProbe.continuedIn(tail: "{\"type\":\"assistant\"}\nnot json\n") == nil)
    #expect(TranscriptProbe.continuedIn(tail: "{\"type\":\"continued-in\"}") == nil)   // no target named
}

@Test func aContinuedSessionLeavesTheMenu() {
    var s = store(in: .backgroundWait)
    #expect(s.markContinued("s1") == [.retract(sessionID: "s1")])
    #expect(s.sessions["s1"] == nil)
    #expect(s.markContinued("s1") == [])
}
