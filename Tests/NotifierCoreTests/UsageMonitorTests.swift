import Foundation
import Testing
@testable import NotifierCore

// Clawd hops and leaves on its own each time a threshold the user set is crossed (spec §5.11).

private func t(_ s: Double) -> Date { Date(timeIntervalSince1970: s) }
private let both = [80, 100]

private func reading(session: Double? = nil, sessionReset: Double = 18_000, weekly: Double? = nil,
                     weeklyReset: Double = 600_000, at: Double = 100) -> UsageReading {
    UsageReading(session: session.map { UsageWindow(usedPercentage: $0, resetsAt: t(sessionReset)) },
                 weekly: weekly.map { UsageWindow(usedPercentage: $0, resetsAt: t(weeklyReset)) },
                 observedAt: t(at))
}

private func crossed(_ kind: UsageWindowKind, _ threshold: Int, _ percent: Int, resets: Double) -> UsageNotice {
    UsageNotice(kind: kind, event: .crossed(threshold: threshold, percent: percent), resetsAt: t(resets))
}

@Test func crossingAThresholdAlertsOnce() {
    var monitor = UsageMonitor()
    #expect(monitor.observe(reading(session: 50), session: both, weekly: both) == [])
    #expect(monitor.observe(reading(session: 81), session: both, weekly: both) == [crossed(.session, 80, 81, resets: 18_000)])
    #expect(monitor.observe(reading(session: 90), session: both, weekly: both) == [])
    #expect(monitor.observe(reading(session: 100), session: both, weekly: both) == [crossed(.session, 100, 100, resets: 18_000)])
}

@Test func crossingSeveralThresholdsAtOnceAlertsTheHighestOnly() {
    var monitor = UsageMonitor()
    #expect(monitor.observe(reading(session: 92.7), session: [50, 80, 90], weekly: []) == [crossed(.session, 90, 92, resets: 18_000)])
    #expect(monitor.observe(reading(session: 94), session: [50, 80, 90], weekly: []) == [])
}

@Test func aNewWindowAlertsAgain() {
    var monitor = UsageMonitor()
    _ = monitor.observe(reading(session: 85), session: both, weekly: both)
    #expect(monitor.observe(reading(session: 86, sessionReset: 36_000, at: 18_100), session: both, weekly: both)
            == [crossed(.session, 80, 86, resets: 36_000)])
}

@Test func secondsOfJitterInTheResetTimeAreTheSameWindow() {
    var monitor = UsageMonitor()
    _ = monitor.observe(reading(session: 85), session: both, weekly: both)
    #expect(monitor.observe(reading(session: 87, sessionReset: 18_060), session: both, weekly: both) == [])
}

@Test func aMuchEarlierResetIsANewWindowToo() {
    var monitor = UsageMonitor()
    _ = monitor.observe(reading(session: 85), session: both, weekly: both)
    #expect(monitor.observe(reading(session: 100, sessionReset: 5_000), session: both, weekly: both)
            == [crossed(.session, 100, 100, resets: 5_000)])
    // ...and its limit comes back at that window's own reset time.
    #expect(monitor.tick(now: t(5_000), limitBack: true) == [UsageNotice(kind: .session, event: .limitBack, resetsAt: nil)])
}

@Test func theWeekIsWatchedOnItsOwn() {
    var monitor = UsageMonitor()
    #expect(monitor.observe(reading(session: 10, weekly: 80), session: both, weekly: [80]) == [crossed(.weekly, 80, 80, resets: 600_000)])
    #expect(monitor.observe(reading(session: 85, weekly: 82), session: both, weekly: [80]) == [crossed(.session, 80, 85, resets: 18_000)])
}

@Test func emptyThresholdsNeverAlert() {
    var monitor = UsageMonitor()
    #expect(monitor.observe(reading(session: 100, weekly: 100), session: [], weekly: []) == [])
}

@Test func aReachedLimitAnnouncesItsReturnOnce() {
    var monitor = UsageMonitor()
    _ = monitor.observe(reading(session: 100), session: [], weekly: [])
    #expect(monitor.tick(now: t(17_999), limitBack: true) == [])
    #expect(monitor.tick(now: t(18_000), limitBack: true) == [UsageNotice(kind: .session, event: .limitBack, resetsAt: nil)])
    #expect(monitor.tick(now: t(18_001), limitBack: true) == [])
}

@Test func noReturnNoticeWhenOffNeverReachedOrLongPast() {
    var off = UsageMonitor()
    _ = off.observe(reading(session: 100), session: both, weekly: both)
    #expect(off.tick(now: t(18_000), limitBack: false) == [])
    #expect(off.tick(now: t(18_001), limitBack: true) == [])
    var neverReached = UsageMonitor()
    _ = neverReached.observe(reading(session: 99), session: both, weekly: both)
    #expect(neverReached.tick(now: t(18_000), limitBack: true) == [])
    var late = UsageMonitor()
    _ = late.observe(reading(session: 100), session: both, weekly: both)
    #expect(late.tick(now: t(18_000 + UsageMonitor.liftNoticeWindow), limitBack: true) == [])
}

@Test func noticesJumpTogetherWithOneSound() {
    let prefs = AppPreferences()
    let warn = crossed(.session, 80, 81, resets: 18_000)
    let week = crossed(.weekly, 80, 80, resets: 600_000)
    let back = UsageNotice(kind: .weekly, event: .limitBack, resetsAt: nil)
    #expect(UsageMonitor.commands(for: [warn, week], prefs: prefs, now: t(1), sharing: false) == [.notice([warn, week], sound: .waiting)])
    #expect(UsageMonitor.commands(for: [back], prefs: prefs, now: t(1), sharing: false) == [.notice([back], sound: .done)])
    #expect(UsageMonitor.commands(for: [back, warn], prefs: prefs, now: t(1), sharing: false) == [.notice([back, warn], sound: .waiting)])
    #expect(UsageMonitor.commands(for: [], prefs: prefs, now: t(1), sharing: false) == [])
    #expect(PresentationCommand.notice([warn], sound: nil).isNewAlert)
}

@Test func noticesFollowSnoozeSoundSettingsAndScreenSharing() {
    let warn = crossed(.session, 80, 81, resets: 18_000)
    var quiet = AppPreferences()
    quiet.snoozeMode = .soundAndJump
    quiet.snoozeUntil = t(100)
    #expect(UsageMonitor.commands(for: [warn], prefs: quiet, now: t(1), sharing: false) == [])
    quiet.snoozeMode = .soundOnly
    #expect(UsageMonitor.commands(for: [warn], prefs: quiet, now: t(1), sharing: false) == [.notice([warn], sound: nil)])
    var sharing = AppPreferences()
    sharing.sharingQuietMode = .noJump
    #expect(UsageMonitor.commands(for: [warn], prefs: sharing, now: t(1), sharing: true) == [.sound(.waiting)])
    var silent = AppPreferences()
    silent.soundEnabled = false
    #expect(UsageMonitor.commands(for: [warn], prefs: silent, now: t(1), sharing: false) == [.notice([warn], sound: nil)])
}

@Test func whatWasAlertedSurvivesARelaunch() throws {
    var monitor = UsageMonitor()
    _ = monitor.observe(reading(session: 85), session: both, weekly: both)
    let url = FileManager.default.temporaryDirectory.appendingPathComponent("snap-\(UUID().uuidString).json")
    try Snapshot(store: SessionStore(), attention: AttentionCenter(), usage: monitor).save(to: url)
    var loaded = try #require(Snapshot.load(from: url)).usage
    #expect(loaded == monitor)
    #expect(loaded.observe(reading(session: 86), session: both, weekly: both) == [])
}

@Test func aStateFileWithoutUsageStartsWithNothingAlerted() throws {
    let url = FileManager.default.temporaryDirectory.appendingPathComponent("snap-\(UUID().uuidString).json")
    try fixture("state-v0.1.0.json").write(to: url)
    #expect(try #require(Snapshot.load(from: url)).usage == UsageMonitor())
}
