import Foundation
import Testing
@testable import NotifierCore

// Spec §3 "끝나지 않는 작업" (2026-12-07): a session with a dev server in the background never alerted,
// because every turn ended with that task still running.

private let cli = Origin(entrypoint: "cli", attended: true, claudePID: 100)

private func stop(_ ts: Double, ids: [String]?, count: Int? = nil, cron: Int = 0) -> HookEvent {
    HookEvent(ts: ts, event: "Stop", sessionID: "s1", cwd: "/Users/j/Desktop/profile_web",
              backgroundTaskCount: count ?? ids?.count ?? 0, backgroundTaskIDs: ids, sessionCronCount: cron, origin: cli)
}

private func prompt(_ ts: Double, _ text: String = "go") -> HookEvent {
    HookEvent(ts: ts, event: "UserPromptSubmit", sessionID: "s1", cwd: "/Users/j/Desktop/profile_web", prompt: text, origin: cli)
}

private func date(_ ts: Double) -> Date { Date(timeIntervalSince1970: ts) }
private func alive(_ pid: Int32) -> Bool { true }

@Test func stopWithOnlyLastTurnsTasksAlerts() {
    var s = SessionStore()
    _ = s.apply(prompt(1000), waitingGrace: 5)
    _ = s.apply(stop(1010, ids: ["S"]), waitingGrace: 5)
    #expect(s.sessions["s1"]?.state == .backgroundWait)
    _ = s.apply(prompt(1100), waitingGrace: 5)
    #expect(s.apply(stop(1110, ids: ["S"]), waitingGrace: 5) == [.raise(sessionID: "s1", kind: .done, at: date(1110))])
    #expect(s.sessions["s1"]?.state == .done)
}

@Test func taskStartedThisTurnStillWaits() {
    var s = SessionStore()
    _ = s.apply(prompt(1000), waitingGrace: 5)
    _ = s.apply(stop(1010, ids: ["S"]), waitingGrace: 5)
    _ = s.apply(prompt(1100), waitingGrace: 5)
    _ = s.apply(stop(1110, ids: ["S", "T"]), waitingGrace: 5)
    #expect(s.sessions["s1"]?.state == .backgroundWait)
    _ = s.apply(prompt(1200, "<task-notification>T done</task-notification>"), waitingGrace: 5)
    #expect(s.apply(stop(1210, ids: ["S"]), waitingGrace: 5) == [.raise(sessionID: "s1", kind: .done, at: date(1210))])
}

@Test func stopWithoutTaskIDsWaits() {
    var s = SessionStore()
    _ = s.apply(stop(1010, ids: nil, count: 1), waitingGrace: 5)
    _ = s.apply(stop(1020, ids: nil, count: 1), waitingGrace: 5)
    #expect(s.sessions["s1"]?.state == .backgroundWait)
}

@Test func loopWithCarriedOverTaskKeepsLooping() {
    var s = SessionStore()
    _ = s.apply(stop(1010, ids: ["S"], cron: 1), waitingGrace: 5)
    #expect(s.sessions["s1"]?.state == .looping)
    #expect(s.settleBackgroundWaits(now: date(1200), isAlive: alive) == [])
    #expect(s.apply(stop(1020, ids: ["S"], cron: 1), waitingGrace: 5).allSatisfy { if case .raise = $0 { false } else { true } })
    #expect(s.sessions["s1"]?.state == .looping)
}

@Test func quietBackgroundWaitSettlesAfterTwoMinutes() {
    var s = SessionStore()
    _ = s.apply(stop(1010, ids: ["T"]), waitingGrace: 5)
    #expect(s.settleBackgroundWaits(now: date(1129), isAlive: alive) == [])
    #expect(s.sessions["s1"]?.state == .backgroundWait)
    #expect(s.settleBackgroundWaits(now: date(1130), isAlive: alive) == [.raise(sessionID: "s1", kind: .done, at: date(1130))])
    #expect(s.sessions["s1"]?.state == .done)
    #expect(s.sessions["s1"]?.stateSince == date(1130))
    #expect(s.settleBackgroundWaits(now: date(2000), isAlive: alive) == [])
}

@Test func settleLeavesOtherStatesAlone() {
    var s = SessionStore()
    _ = s.apply(prompt(1000), waitingGrace: 5)
    #expect(s.settleBackgroundWaits(now: date(5000), isAlive: alive) == [])
    #expect(s.sessions["s1"]?.state == .working)
}

@Test func taskIDsSurviveAStateFileRoundTrip() throws {
    var s = SessionStore()
    _ = s.apply(prompt(1000), waitingGrace: 5)
    _ = s.apply(stop(1010, ids: ["S"]), waitingGrace: 5)
    _ = s.apply(prompt(1100), waitingGrace: 5)
    var restored = try JSONDecoder().decode(SessionStore.self, from: JSONEncoder().encode(s))
    #expect(restored.apply(stop(1110, ids: ["S"]), waitingGrace: 5) == [.raise(sessionID: "s1", kind: .done, at: date(1110))])
}

// Final review, 2026-12-07: the baseline is the tasks running when the user last typed a prompt, so a
// turn Claude starts by itself (a finished task waking it) can't make a still-awaited task look old.
@Test func parallelTasksKeepWaitingAfterASelfResume() {
    var s = SessionStore()
    _ = s.apply(prompt(1000), waitingGrace: 5)
    _ = s.apply(stop(1010, ids: ["U", "E"]), waitingGrace: 5)
    _ = s.apply(prompt(1030, "<task-notification>U done</task-notification>"), waitingGrace: 5)
    #expect(s.apply(stop(1040, ids: ["E"]), waitingGrace: 5) == [.retract(sessionID: "s1")])
    #expect(s.sessions["s1"]?.state == .backgroundWait)
    _ = s.apply(prompt(1100, "<task-notification>E done</task-notification>"), waitingGrace: 5)
    #expect(s.apply(stop(1110, ids: []), waitingGrace: 5) == [.raise(sessionID: "s1", kind: .done, at: date(1110))])
}

@Test func monitorWakeUpsKeepWaiting() {
    var s = SessionStore()
    _ = s.apply(prompt(1000), waitingGrace: 5)
    _ = s.apply(stop(1010, ids: ["M"]), waitingGrace: 5)
    _ = s.apply(prompt(1050, "<task-notification>M fired</task-notification>"), waitingGrace: 5)
    _ = s.apply(stop(1060, ids: ["M"]), waitingGrace: 5)
    #expect(s.sessions["s1"]?.state == .backgroundWait)
}

@Test func settleSkipsSessionsWhoseProcessDied() {
    var s = SessionStore()
    _ = s.apply(stop(1010, ids: ["T"]), waitingGrace: 5)
    #expect(s.settleBackgroundWaits(now: date(1200), isAlive: { _ in false }) == [])
    #expect(s.sessions["s1"]?.state == .backgroundWait)
}
