import Foundation
import Testing
@testable import NotifierCore

private func t(_ s: Double) -> Date { Date(timeIntervalSince1970: s) }
private let nobody: @Sendable (String) -> Bool = { _ in false }
private let prefs = AppPreferences()

private func raise(_ id: String, _ kind: AlertKind = .done, at: Double) -> StoreEffect {
    .raise(sessionID: id, kind: kind, at: t(at))
}
private func line(_ id: String, _ kind: AlertKind = .done, at: Double) -> AttentionLine {
    AttentionLine(sessionID: id, kind: kind, raisedAt: t(at))
}

@Test func doneRaiseJumpsOutWithSound() {
    var a = AttentionCenter()
    #expect(a.handle([raise("s1", at: 100)], prefs: prefs, now: t(100), isLookingAt: nobody)
            == [.jumpOut(lines: [line("s1", at: 100)], overflow: 0, sound: .done)])
    #expect(a.isOut && a.badgeCount == 1 && a.newestLine?.sessionID == "s1")
}

@Test func raiseWhileLookingIsDropped() {
    var a = AttentionCenter()
    #expect(a.handle([raise("s1", at: 100)], prefs: prefs, now: t(100), isLookingAt: { $0 == "s1" }) == [])
    #expect(a.lines.isEmpty && !a.isOut)
}

@Test func waitingGraceHoldsUntilDue() {
    var a = AttentionCenter()
    #expect(a.handle([raise("s1", .waiting, at: 105)], prefs: prefs, now: t(100), isLookingAt: nobody) == [])
    #expect(a.tick(prefs: prefs, now: t(104), isLookingAt: nobody) == [])
    #expect(a.tick(prefs: prefs, now: t(105), isLookingAt: nobody)
            == [.jumpOut(lines: [line("s1", .waiting, at: 105)], overflow: 0, sound: .waiting)])
}

@Test func approvalWithinGraceNeverAlerts() {
    var a = AttentionCenter()
    _ = a.handle([raise("s1", .waiting, at: 105)], prefs: prefs, now: t(100), isLookingAt: nobody)
    #expect(a.handle([.retract(sessionID: "s1")], prefs: prefs, now: t(102), isLookingAt: nobody) == [])
    #expect(a.tick(prefs: prefs, now: t(110), isLookingAt: nobody) == [])
    #expect(a.lines.isEmpty)
}

@Test func dueRaiseWhileLookingIsDropped() {
    var a = AttentionCenter()
    _ = a.handle([raise("s1", .waiting, at: 105)], prefs: prefs, now: t(100), isLookingAt: nobody)
    #expect(a.tick(prefs: prefs, now: t(106), isLookingAt: { _ in true }) == [])
    #expect(a.lines.isEmpty)
}

@Test func secondLineWhileOutHops() {
    var a = AttentionCenter()
    _ = a.handle([raise("s1", at: 100)], prefs: prefs, now: t(100), isLookingAt: nobody)
    #expect(a.handle([raise("s2", .waiting, at: 101)], prefs: prefs, now: t(101), isLookingAt: nobody)
            == [.update(lines: [line("s1", at: 100), line("s2", .waiting, at: 101)], overflow: 0, hop: true, sound: .waiting)])
}

@Test func newerRaiseReplacesLine() {
    var a = AttentionCenter()
    _ = a.handle([raise("s1", .waiting, at: 100)], prefs: prefs, now: t(100), isLookingAt: nobody)
    _ = a.handle([raise("s1", .done, at: 101)], prefs: prefs, now: t(101), isLookingAt: nobody)
    #expect(a.lines == [line("s1", .done, at: 101)])
}

@Test func acknowledgeLastLineReturns() {
    var a = AttentionCenter()
    _ = a.handle([raise("s1", at: 100)], prefs: prefs, now: t(100), isLookingAt: nobody)
    #expect(a.acknowledge(sessionID: "s1", prefs: prefs, now: t(102)) == [.returnToMenuBar(.acknowledged)])
    #expect(!a.isOut && a.badgeCount == 0)
}

@Test func retractOneOfTwoUpdatesWithoutHop() {
    var a = AttentionCenter()
    _ = a.handle([raise("s1", at: 100), raise("s2", at: 100)], prefs: prefs, now: t(100), isLookingAt: nobody)
    #expect(a.handle([.retract(sessionID: "s1")], prefs: prefs, now: t(101), isLookingAt: nobody)
            == [.update(lines: [line("s2", at: 100)], overflow: 0, hop: false, sound: nil)])
}

@Test func retractUnknownIsNoOp() {
    var a = AttentionCenter()
    #expect(a.handle([.retract(sessionID: "nope")], prefs: prefs, now: t(100), isLookingAt: nobody) == [])
}

@Test func rebouncesSilentlyEveryInterval() {
    var a = AttentionCenter()
    _ = a.handle([raise("s1", at: 100)], prefs: prefs, now: t(100), isLookingAt: nobody)
    #expect(a.tick(prefs: prefs, now: t(119), isLookingAt: nobody) == [])
    #expect(a.tick(prefs: prefs, now: t(120), isLookingAt: nobody) == [.rebounce(sound: nil)])
    #expect(a.tick(prefs: prefs, now: t(130), isLookingAt: nobody) == [])
    #expect(a.tick(prefs: prefs, now: t(140), isLookingAt: nobody) == [.rebounce(sound: nil)])
}

@Test func rebounceReplaysTheNewestSoundWhenEnabled() {
    var p = prefs
    p.soundOnRebounce = true
    var a = AttentionCenter()
    _ = a.handle([raise("s1", at: 100), raise("s2", .waiting, at: 100)], prefs: p, now: t(100), isLookingAt: nobody)
    #expect(a.tick(prefs: p, now: t(120), isLookingAt: nobody) == [.rebounce(sound: .waiting)])
}

@Test func rebounceStaysSilentWhenSoundIsOffOrSnoozed() {
    var muted = prefs
    muted.soundOnRebounce = true
    muted.soundEnabled = false
    var a = AttentionCenter()
    _ = a.handle([raise("s1", at: 100)], prefs: muted, now: t(100), isLookingAt: nobody)
    #expect(a.tick(prefs: muted, now: t(120), isLookingAt: nobody) == [.rebounce(sound: nil)])

    var snoozed = prefs
    snoozed.soundOnRebounce = true
    snoozed.snoozeMode = .soundOnly
    snoozed.snoozeUntil = t(1000)
    var b = AttentionCenter()
    _ = b.handle([raise("s1", at: 100)], prefs: snoozed, now: t(100), isLookingAt: nobody)
    #expect(b.tick(prefs: snoozed, now: t(120), isLookingAt: nobody) == [.rebounce(sound: nil)])
}

@Test func notifyOnceReturnsButKeepsBadge() {
    var p = prefs
    p.alertMode = .notifyOnce
    var a = AttentionCenter()
    _ = a.handle([raise("s1", at: 100)], prefs: p, now: t(100), isLookingAt: nobody)
    #expect(a.tick(prefs: p, now: t(104.9), isLookingAt: nobody) == [])
    #expect(a.tick(prefs: p, now: t(105), isLookingAt: nobody) == [.returnToMenuBar(.timedOut)])
    #expect(!a.isOut && a.badgeCount == 1)
    #expect(a.tick(prefs: p, now: t(200), isLookingAt: nobody) == [])
}

@Test func focusAutoAcknowledges() {
    var a = AttentionCenter()
    _ = a.handle([raise("s1", at: 100), raise("s2", at: 100)], prefs: prefs, now: t(100), isLookingAt: nobody)
    #expect(a.tick(prefs: prefs, now: t(101), isLookingAt: { $0 == "s1" })
            == [.update(lines: [line("s2", at: 100)], overflow: 0, hop: false, sound: nil)])
    #expect(a.tick(prefs: prefs, now: t(102), isLookingAt: { $0 == "s2" }) == [.returnToMenuBar(.acknowledged)])
}

@Test func soundDisabledMeansNoSound() {
    var p = prefs
    p.soundEnabled = false
    var a = AttentionCenter()
    #expect(a.handle([raise("s1", at: 100)], prefs: p, now: t(100), isLookingAt: nobody)
            == [.jumpOut(lines: [line("s1", at: 100)], overflow: 0, sound: nil)])
}

@Test func snoozeSoundOnlyJumpsSilently() {
    var p = prefs
    p.snoozeMode = .soundOnly
    p.snoozeUntil = t(1000)
    var a = AttentionCenter()
    #expect(a.handle([raise("s1", at: 100)], prefs: p, now: t(100), isLookingAt: nobody)
            == [.jumpOut(lines: [line("s1", at: 100)], overflow: 0, sound: nil)])
}

@Test func snoozeSoundAndJumpAccumulatesThenRemindsOnce() {
    var p = prefs
    p.snoozeMode = .soundAndJump
    p.snoozeUntil = t(1000)
    var a = AttentionCenter()
    #expect(a.handle([raise("s1", at: 100)], prefs: p, now: t(100), isLookingAt: nobody) == [])
    #expect(a.handle([raise("s2", at: 200)], prefs: p, now: t(200), isLookingAt: nobody) == [])
    #expect(a.badgeCount == 2 && !a.isOut)
    #expect(a.tick(prefs: p, now: t(999), isLookingAt: nobody) == [])
    #expect(a.tick(prefs: p, now: t(1000), isLookingAt: nobody)
            == [.jumpOut(lines: [line("s1", at: 100), line("s2", at: 200)], overflow: 0, sound: .done)])
    #expect(a.tick(prefs: p, now: t(1001), isLookingAt: nobody) == [])
}

@Test func endingSnoozeEarlyAlsoReminds() {
    var p = prefs
    p.snoozeMode = .soundAndJump
    p.snoozeUntil = t(1000)
    var a = AttentionCenter()
    _ = a.handle([raise("s1", at: 100)], prefs: p, now: t(100), isLookingAt: nobody)
    p.snoozeMode = nil
    p.snoozeUntil = nil
    #expect(a.tick(prefs: p, now: t(300), isLookingAt: nobody)
            == [.jumpOut(lines: [line("s1", at: 100)], overflow: 0, sound: .done)])
}

@Test func snoozeStartedWhileOutReturns() {
    var a = AttentionCenter()
    _ = a.handle([raise("s1", at: 100)], prefs: prefs, now: t(100), isLookingAt: nobody)
    var p = prefs
    p.snoozeMode = .soundAndJump
    p.snoozeUntil = t(1000)
    #expect(a.tick(prefs: p, now: t(101), isLookingAt: nobody) == [.returnToMenuBar(.heldBack)])
    #expect(a.tick(prefs: p, now: t(150), isLookingAt: nobody) == [])
    #expect(a.badgeCount == 1)
}

@Test func quietCatchUpAddsLinesWithoutCommands() {
    var a = AttentionCenter()
    #expect(a.handle([raise("s1", at: 10), raise("s2", at: 20)], prefs: prefs, now: t(500), quiet: true, isLookingAt: nobody) == [])
    #expect(a.badgeCount == 2 && !a.isOut)
    #expect(a.tick(prefs: prefs, now: t(600), isLookingAt: nobody) == [])
}

@Test func overflowShowsNewestFive() {
    var a = AttentionCenter()
    let effects = (1...7).map { raise("s\($0)", at: Double($0)) }
    _ = a.handle(effects, prefs: prefs, now: t(10), isLookingAt: nobody)
    #expect(a.visibleLines.map(\.sessionID) == ["s3", "s4", "s5", "s6", "s7"])
    #expect(a.overflow == 2 && a.badgeCount == 7)
}

@Test func snapshotRoundTripsWithoutOverlayState() throws {
    var store = SessionStore()
    _ = store.apply(HookEvent(ts: 1, event: "Stop", sessionID: "s1", cwd: "/a", origin: Origin(entrypoint: "cli")), waitingGrace: 5)
    var a = AttentionCenter()
    _ = a.handle([raise("s1", at: 1), raise("s2", .waiting, at: 50)], prefs: prefs, now: t(2), isLookingAt: nobody)
    #expect(a.isOut)
    let url = FileManager.default.temporaryDirectory.appendingPathComponent("snap-\(UUID().uuidString).json")
    try Snapshot(store: store, attention: a).save(to: url)
    let loaded = try #require(Snapshot.load(from: url))
    #expect(loaded.store == store)
    #expect(loaded.attention.lines == a.lines)
    #expect(!loaded.attention.isOut)
    var restored = loaded.attention
    #expect(restored.tick(prefs: prefs, now: t(50), isLookingAt: nobody)
            == [.jumpOut(lines: [line("s1", at: 1), line("s2", .waiting, at: 50)], overflow: 0, sound: .waiting)])
}

@Test func snapshotGarbageIsNil() throws {
    let url = FileManager.default.temporaryDirectory.appendingPathComponent("snap-\(UUID().uuidString).json")
    try Data("garbage".utf8).write(to: url)
    #expect(Snapshot.load(from: url) == nil)
    #expect(Snapshot.load(from: url.appendingPathExtension("missing")) == nil)
}

@Test func repeatedRaiseOfTheSameKindDoesNotAlertAgain() {
    var a = AttentionCenter()
    _ = a.handle([raise("s1", .waiting, at: 100)], prefs: prefs, now: t(100), isLookingAt: nobody)
    #expect(a.handle([raise("s1", .waiting, at: 101)], prefs: prefs, now: t(101), isLookingAt: nobody) == [])
    #expect(a.lines == [line("s1", .waiting, at: 100)])
    _ = a.handle([raise("s2", .waiting, at: 105)], prefs: prefs, now: t(100), isLookingAt: nobody)
    _ = a.handle([raise("s2", .waiting, at: 102)], prefs: prefs, now: t(102), isLookingAt: nobody)
    #expect(a.tick(prefs: prefs, now: t(106), isLookingAt: nobody) == [])
}

@Test func acknowledgementsAreReported() {
    var a = AttentionCenter()
    _ = a.handle([raise("s1", at: 100), raise("s2", at: 100), raise("s3", at: 100)], prefs: prefs, now: t(100), isLookingAt: nobody)
    _ = a.acknowledge(sessionID: "s1", prefs: prefs, now: t(101))
    _ = a.tick(prefs: prefs, now: t(102), isLookingAt: { $0 == "s2" })
    _ = a.handle([raise("s4", at: 103)], prefs: prefs, now: t(103), isLookingAt: { $0 == "s4" })
    #expect(a.takeAcknowledged() == ["s1", "s2", "s4"])
    #expect(a.takeAcknowledged().isEmpty)
    #expect(a.hasPendingWork)
}

@Test func sharingWithBothStaysSilentAndStill() {
    var a = AttentionCenter()
    #expect(a.handle([raise("s1", at: 100)], prefs: prefs, now: t(100), sharing: true, isLookingAt: nobody) == [])
    #expect(a.badgeCount == 1 && !a.isOut)
}

@Test func sharingWithNoJumpOnlyPlaysTheSound() {
    var p = prefs
    p.sharingQuietMode = .noJump
    var a = AttentionCenter()
    #expect(a.handle([raise("s1", .waiting, at: 100)], prefs: p, now: t(100), sharing: true, isLookingAt: nobody) == [.sound(.waiting)])
    #expect(!a.isOut)
}

@Test func sharingWithMuteOnlyJumpsSilently() {
    var p = prefs
    p.sharingQuietMode = .muteSound
    var a = AttentionCenter()
    #expect(a.handle([raise("s1", at: 100)], prefs: p, now: t(100), sharing: true, isLookingAt: nobody)
            == [.jumpOut(lines: [line("s1", at: 100)], overflow: 0, sound: nil)])
}

@Test func sharingStartSendsClawdBackAndSharingEndReminds() {
    var a = AttentionCenter()
    _ = a.handle([raise("s1", at: 100)], prefs: prefs, now: t(100), isLookingAt: nobody)
    #expect(a.tick(prefs: prefs, now: t(101), sharing: true, isLookingAt: nobody) == [.returnToMenuBar(.heldBack)])
    #expect(a.tick(prefs: prefs, now: t(150), sharing: true, isLookingAt: nobody) == [])
    #expect(a.tick(prefs: prefs, now: t(151), sharing: false, isLookingAt: nobody)
            == [.jumpOut(lines: [line("s1", at: 100)], overflow: 0, sound: .done)])
}

@Test func sharingIgnoredWhenTheFeatureIsOff() {
    var p = prefs
    p.quietWhileSharing = false
    var a = AttentionCenter()
    #expect(a.handle([raise("s1", at: 100)], prefs: p, now: t(100), sharing: true, isLookingAt: nobody)
            == [.jumpOut(lines: [line("s1", at: 100)], overflow: 0, sound: .done)])
}

@Test func snoozeJumpOnlyStillPlaysNothing() {
    var p = prefs
    p.snoozeMode = .soundAndJump
    p.snoozeUntil = t(1000)
    var a = AttentionCenter()
    #expect(a.handle([raise("s1", at: 100)], prefs: p, now: t(100), isLookingAt: nobody) == [])
}

@Test func snapshotRemembersTheLastEvent() throws {
    let url = FileManager.default.temporaryDirectory.appendingPathComponent("snap-\(UUID().uuidString).json")
    var snapshot = Snapshot(store: SessionStore(), attention: AttentionCenter())
    snapshot.lastEventAt = t(123)
    try snapshot.save(to: url)
    #expect(Snapshot.load(from: url)?.lastEventAt == t(123))
    try Data(#"{"store":{"sessions":{}},"attention":{"lines":[],"scheduled":[]}}"#.utf8).write(to: url)
    #expect(Snapshot.load(from: url)?.lastEventAt == nil)
}

// MARK: updates (spec §5.10)

/// The state file an earlier version wrote must still load after an update, or the menu would forget
/// the open sessions and their alerts. The fixture has 0.1.0's format.
@Test func aStateFileFromVersion010StillLoads() throws {
    let url = FileManager.default.temporaryDirectory.appendingPathComponent("snap-\(UUID().uuidString).json")
    try fixture("state-v0.1.0.json").write(to: url)
    let loaded = try #require(Snapshot.load(from: url))
    #expect(loaded.store.sessions["s1"]?.state == .done)
    #expect(loaded.store.sessions["s1"]?.origin.claudePID == 4242)
    #expect(loaded.store.sessions["s2"]?.state == .waiting)
    #expect(loaded.attention.lines.map(\.sessionID) == ["s1"])
    #expect(loaded.attention.hasPendingWork && loaded.lastEventAt != nil)
}

/// Alerts the user hadn't checked when Pinch relaunched for an update come back out, without
/// sounding again; then they rebounce as before.
@Test func afterAnUpdateRelaunchUncheckedAlertsComeBackOutSilently() throws {
    var before = AttentionCenter()
    _ = before.handle([raise("s1", at: 1)], prefs: prefs, now: t(1), isLookingAt: nobody)
    var restored = try JSONDecoder().decode(AttentionCenter.self, from: JSONEncoder().encode(before))
    #expect(!restored.isOut)
    #expect(restored.resume(prefs: prefs, now: t(60)) == [.jumpOut(lines: [line("s1", at: 1)], overflow: 0, sound: nil)])
    #expect(restored.isOut)
    #expect(restored.tick(prefs: prefs, now: t(60 + prefs.rebounceInterval), isLookingAt: nobody) == [.rebounce(sound: nil)])
}

@Test func resumeDoesNothingWithoutAlertsOrWhileClawdIsOut() {
    var empty = AttentionCenter()
    #expect(empty.resume(prefs: prefs, now: t(60)) == [])
    var out = AttentionCenter()
    _ = out.handle([raise("s1", at: 1)], prefs: prefs, now: t(1), isLookingAt: nobody)
    #expect(out.resume(prefs: prefs, now: t(60)) == [])
}

@Test func resumedAlertsWaitForASnoozeToEnd() throws {
    var before = AttentionCenter()
    _ = before.handle([raise("s1", at: 1)], prefs: prefs, now: t(1), isLookingAt: nobody)
    var restored = try JSONDecoder().decode(AttentionCenter.self, from: JSONEncoder().encode(before))
    var snoozed = prefs
    snoozed.snoozeMode = .soundAndJump
    snoozed.snoozeUntil = t(100)
    #expect(restored.resume(prefs: snoozed, now: t(60)) == [])
    #expect(!restored.isOut)
    #expect(restored.tick(prefs: prefs, now: t(101), isLookingAt: nobody)
            == [.jumpOut(lines: [line("s1", at: 1)], overflow: 0, sound: .done)])
}
