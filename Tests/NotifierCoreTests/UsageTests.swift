import Foundation
import Testing
@testable import NotifierCore

// Usage from Claude Code's status line input (spec §5.11).

private func t(_ s: Double) -> Date { Date(timeIntervalSince1970: s) }

private func input(_ rateLimits: String) -> Data {
    Data(#"{"session_id":"s1","model":{"display_name":"Opus"},"rate_limits":\#(rateLimits)}"#.utf8)
}

@Test func aStatusLineInputGivesBothWindows() throws {
    let reading = try #require(UsageReading.parse(statusLineInput: input(
        #"{"five_hour":{"used_percentage":42,"resets_at":1000},"seven_day":{"used_percentage":18.5,"resets_at":9000}}"#), now: t(500)))
    #expect(reading.session == UsageWindow(usedPercentage: 42, resetsAt: t(1000)))
    #expect(reading.weekly == UsageWindow(usedPercentage: 18.5, resetsAt: t(9000)))
    #expect(reading.observedAt == t(500))
}

@Test func aWindowCanBeMissing() throws {
    let reading = try #require(UsageReading.parse(statusLineInput: input(#"{"seven_day":{"used_percentage":7,"resets_at":9000}}"#), now: t(1)))
    #expect(reading.session == nil && reading.weekly?.usedPercentage == 7)
}

@Test func anInputWithoutUsageGivesNothing() {
    #expect(UsageReading.parse(statusLineInput: Data(#"{"session_id":"s1"}"#.utf8), now: t(1)) == nil)
    #expect(UsageReading.parse(statusLineInput: input("{}"), now: t(1)) == nil)
    #expect(UsageReading.parse(statusLineInput: Data("not json".utf8), now: t(1)) == nil)
    #expect(UsageReading.parse(statusLineInput: input(#"{"five_hour":{"used_percentage":"x"}}"#), now: t(1)) == nil)
}

@Test func aWindowPastItsResetIsDropped() {
    let reading = UsageReading(session: UsageWindow(usedPercentage: 90, resetsAt: t(100)),
                               weekly: UsageWindow(usedPercentage: 20, resetsAt: t(900)), observedAt: t(50))
    #expect(reading.current(now: t(99)).session != nil)
    #expect(reading.current(now: t(100)).session == nil)
    #expect(reading.current(now: t(100)).weekly != nil)
}

@Test func levelsFollowTheLowestThresholdAndNinetyFive() {
    #expect(UsageLevel.level(79, thresholds: [80, 100]) == .normal)
    #expect(UsageLevel.level(80, thresholds: [100, 80]) == .warning)
    #expect(UsageLevel.level(95, thresholds: [80]) == .critical)
    #expect(UsageLevel.level(60, thresholds: []) == .normal)
    #expect(UsageLevel.level(96, thresholds: []) == .critical)
}

// MARK: pace (user request 2026-12-04): how much of the window has passed, and the use against it

private let now = t(100_000)
/// A session with 3 of its 5 hours left (pace 40%), a week with half of it left (pace 50%).
private func session(_ used: Double) -> UsageWindow { UsageWindow(usedPercentage: used, resetsAt: t(100_000 + 3 * 3600)) }
private func week(_ used: Double) -> UsageWindow { UsageWindow(usedPercentage: used, resetsAt: t(100_000 + 3.5 * 86400)) }

@Test func paceIsTheShareOfTheWindowThatHasPassed() throws {
    let pace = try #require(UsagePace.of(session(10), kind: .session, now: now))
    #expect(abs(pace.allowance - 40) < 1e-9 && abs(pace.elapsed - 0.4) < 1e-9)
    #expect(abs(try #require(UsagePace.of(week(10), kind: .weekly, now: now)).allowance - 50) < 1e-9)
    #expect(UsagePace.of(UsageWindow(usedPercentage: 10, resetsAt: t(99_000)), kind: .session, now: now) == nil)   // already reset
}

@Test func greenUnderSeventyPercentOfPaceYellowFromSeventyRedFromPace() {
    #expect(UsagePace.of(session(27), kind: .session, now: now)?.status == .comfortable)
    #expect(UsagePace.of(session(28), kind: .session, now: now)?.status == .near)
    #expect(UsagePace.of(session(39.9), kind: .session, now: now)?.status == .near)
    #expect(UsagePace.of(session(40), kind: .session, now: now)?.status == .over)   // exactly at pace is red (user's pick)
    #expect(UsagePace.of(week(50), kind: .weekly, now: now)?.status == .over)
}

@Test func earlyInAWindowPaceCountsAsFifteenPercent() throws {
    // 15 minutes into a session (5%): up to 15% is still allowed, so a few messages don't turn it red.
    let early = UsageWindow(usedPercentage: 10, resetsAt: t(100_000 + 4.75 * 3600))
    let pace = try #require(UsagePace.of(early, kind: .session, now: now))
    #expect(abs(pace.allowance - 15) < 1e-9 && abs(pace.elapsed - 0.05) < 1e-9)
    #expect(pace.status == .comfortable)
    #expect(UsagePace.of(UsageWindow(usedPercentage: 15, resetsAt: early.resetsAt), kind: .session, now: now)?.status == .over)
}

@Test func theMenuBarShowsTheWindowFurtherAlongItsPace() {
    let calm = UsageReading(session: session(20), weekly: week(18), observedAt: now)
    let shown = UsageDisplay.menuBar(calm, mode: .always, now: now)
    #expect(shown?.weekly == false && shown?.percent == 20 && shown?.pace == .comfortable)
    let hotWeek = UsageReading(session: session(20), weekly: week(60), observedAt: now)
    let urgent = UsageDisplay.menuBar(hotWeek, mode: .always, now: now)
    #expect(urgent?.weekly == true && urgent?.percent == 60 && urgent?.pace == .over)
    let tie = UsageReading(session: session(30), weekly: week(40), observedAt: now)   // both yellow: the session
    #expect(UsageDisplay.menuBar(tie, mode: .always, now: now)?.weekly == false)
}

@Test func theMenuBarFallsBackToTheWeekAndHonoursItsMode() {
    let weekOnly = UsageReading(session: UsageWindow(usedPercentage: 99, resetsAt: t(99_000)), weekly: week(30), observedAt: now)
    #expect(UsageDisplay.menuBar(weekOnly, mode: .always, now: now)?.weekly == true)
    #expect(UsageDisplay.menuBar(weekOnly, mode: .whenWarning, now: now) == nil)              // green: hidden
    #expect(UsageDisplay.menuBar(UsageReading(session: session(30), weekly: nil, observedAt: now), mode: .whenWarning, now: now)?.pace == .near)
    #expect(UsageDisplay.menuBar(weekOnly, mode: .off, now: now) == nil)
    #expect(UsageDisplay.menuBar(nil, mode: .always, now: now) == nil)
}

@Test func thresholdsAreWholePercentagesFromOneToAHundred() {
    #expect(UsageThresholds.normalized([100, 80, 80, 0, 150, -3, 50]) == [50, 80, 100])
}

// MARK: folding a session's status line into the saved usage

private func reading(_ session: (Double, Double)?, _ weekly: (Double, Double)?, at: Double) -> UsageReading {
    UsageReading(session: session.map { UsageWindow(usedPercentage: $0.0, resetsAt: t($0.1)) },
                 weekly: weekly.map { UsageWindow(usedPercentage: $0.0, resetsAt: t($0.1)) }, observedAt: t(at))
}

/// The saved usage after each report, `nil` where nothing was written.
private func fold(into saved: UsageReading? = nil, _ reports: [(from: String, UsageReading)]) -> [UsageReading?] {
    var usage = saved.map { StatusLineUsage(reading: $0) }
    return reports.map { from, report in
        guard let next = StatusLineUsage.folding(report, from: from, into: usage, now: report.observedAt) else { return nil }
        usage = next
        return next.reading
    }
}

@Test func usageThatDropsWithinItsWindowIsShown() {
    // A bigger plan took the week from 22% to 11% with the same reset, and Pinch kept showing 22%.
    let saved = reading((0, 1000), (22, 9000), at: 100)
    #expect(fold(into: saved, [("new", reading((1, 1000), (11, 9000), at: 200))]) == [reading((1, 1000), (11, 9000), at: 200)])
    // The session that reported 22% itself, after its next response.
    #expect(fold([("a", reading(nil, (22, 9000), at: 100)), ("a", reading(nil, (11, 9000), at: 200))]).last
            == reading(nil, (11, 9000), at: 200))
}

@Test func aSessionRepeatingItsOldNumbersChangesNothing() {
    let old = { reading((40, 1000), (18, 9000), at: $0) }
    #expect(fold([("a", old(100)), ("b", reading((60, 1000), (20, 9000), at: 200)), ("a", old(300))])
            == [old(100), reading((60, 1000), (20, 9000), at: 200), nil])
    // Also when its old numbers are the higher ones.
    let high = { reading(nil, (22, 9000), at: $0) }
    #expect(fold([("a", high(100)), ("b", reading(nil, (11, 9000), at: 200)), ("a", high(300))]).last == .some(nil))
}

@Test func aSessionFromAnEarlierWindowChangesNothing() {
    let saved = reading((5, 19_000), (20, 9000), at: 1200)
    #expect(fold(into: saved, [("old", reading((90, 1000), nil, at: 1300))]) == [nil])
    #expect(fold([("old", reading((90, 1000), nil, at: 1300))]) == [nil])
    // Its week still counts.
    #expect(fold(into: saved, [("old", reading((90, 1000), (25, 9000), at: 1300))]) == [reading((5, 19_000), (25, 9000), at: 1300)])
}

@Test func onePointLowerIsTheSameNumberRoundedAnotherWay() {
    // `/usage` said 11 for 10.1%.
    let saved = reading((60, 1000), (11, 9000), at: 100)
    #expect(fold(into: saved, [("a", reading((60, 1000), (10.1, 9000), at: 200))]) == [reading((60, 1000), (11, 9000), at: 200)])
    #expect(fold(into: saved, [("a", reading((60, 1000), (9.9, 9000), at: 200))]) == [reading((60, 1000), (9.9, 9000), at: 200)])
}

@Test func aNewWindowTakesTheFreshNumber() {
    let saved = reading((90, 1000), (20, 9000), at: 100)
    let next = reading((5, 19_000), (20, 9000), at: 1200)
    #expect(fold(into: saved, [("a", next)]) == [next])
}

@Test func aMissingWindowKeepsTheSavedOneUntilItResets() {
    let saved = reading((60, 1000), (20, 9000), at: 100)
    #expect(fold(into: saved, [("a", reading(nil, (21, 9000), at: 200))]) == [reading((60, 1000), (21, 9000), at: 200)])
    #expect(fold(into: saved, [("a", reading(nil, (21, 9000), at: 1000))]) == [reading(nil, (21, 9000), at: 1000)])
    #expect(fold([("a", reading((1, 2000), nil, at: 5))]) == [reading((1, 2000), nil, at: 5)])
}

@Test func aSessionIsForgottenOnceItsWindowsReset() {
    let first = StatusLineUsage.folding(reading((40, 1000), (18, 9000), at: 100), from: "a", into: nil, now: t(100))
    let second = StatusLineUsage.folding(reading((1, 19_000), nil, at: 8999), from: "b", into: first, now: t(8999))
    #expect(second.map { Set($0.reports.keys) } == ["a", "b"])
    let third = StatusLineUsage.folding(reading((2, 19_000), nil, at: 9000), from: "b", into: second, now: t(9000))
    #expect(third.map { Set($0.reports.keys) } == ["b"])
}

@Test func theSavedUsageReadsAsAReadingAndFilesFromBeforeLoad() throws {
    let plain = reading((60, 1000), (20, 9000), at: 100)
    let saved = try #require(StatusLineUsage.folding(plain, from: "a", into: nil, now: t(100)))
    let data = try JSONEncoder().encode(saved)
    #expect(try JSONDecoder().decode(UsageReading.self, from: data) == plain)   // how the app reads it
    #expect(try JSONDecoder().decode(StatusLineUsage.self, from: data) == saved)
    #expect(try JSONDecoder().decode(StatusLineUsage.self, from: JSONEncoder().encode(plain)) == StatusLineUsage(reading: plain))
}

@Test func theSessionOfAStatusLineInput() {
    #expect(StatusLineUsage.sessionID(statusLineInput: Data(#"{"session_id":"s1"}"#.utf8)) == "s1")
    #expect(StatusLineUsage.sessionID(statusLineInput: Data(#"{"session_id":4}"#.utf8)) == "")
    #expect(StatusLineUsage.sessionID(statusLineInput: Data("no".utf8)) == "")
}

@Test func impossiblePercentagesAreClamped() throws {
    let wild = try #require(UsageReading.parse(statusLineInput: Data(
        #"{"rate_limits":{"five_hour":{"used_percentage":1e308,"resets_at":1000},"seven_day":{"used_percentage":-4,"resets_at":9000}}}"#.utf8), now: t(1)))
    #expect(wild.session?.usedPercentage == 1000 && wild.weekly?.usedPercentage == 0)
}

// MARK: when a reading was last confirmed, and Claude Code's /usage numbers

@Test func theSameNumbersConfirmTheReadingAtMostEveryFifteenSeconds() {
    let same = { reading((60, 1000), (20, 9000), at: $0) }
    #expect(fold([("a", same(100)), ("a", same(110)), ("a", same(130))]) == [same(100), nil, same(130)])   // no write every few hundred ms
    // An older session's smaller number confirms nothing.
    let old = { reading((40, 1000), (20, 9000), at: $0) }
    #expect(fold([("b", old(50)), ("a", same(100)), ("b", old(130))]).last == .some(nil))
}

@Test func theNewestOfTheStatusLineAndUsageCommandWins() {
    let statusLine = reading((60, 1000), (20, 9000), at: 100)
    let usage = reading((64, 1000), (21, 9000), at: 150)
    #expect(UsageReading.newest(statusLine, usage) == reading((64, 1000), (21, 9000), at: 150))
    #expect(UsageReading.newest(usage, statusLine) == reading((64, 1000), (21, 9000), at: 150))
    // The newer number also when it is lower: usage can drop within a window (a bigger plan).
    #expect(UsageReading.newest(reading((0, 1000), (22, 9000), at: 100), reading((0, 1000), (11, 9000), at: 150))
            == reading((0, 1000), (11, 9000), at: 150))
    // One point lower is the same number rounded another way.
    #expect(UsageReading.newest(reading((0, 1000), (11, 9000), at: 100), reading((0, 1000), (10, 9000), at: 150))
            == reading((0, 1000), (11, 9000), at: 150))
    // A new window takes the newer number; a window that reset before the newer reading is gone.
    #expect(UsageReading.newest(reading((90, 1000), (20, 9000), at: 100), reading((3, 19_000), nil, at: 1200))
            == reading((3, 19_000), (20, 9000), at: 1200))
    #expect(UsageReading.newest(nil, usage) == usage)
    #expect(UsageReading.newest(statusLine, nil) == statusLine)
    #expect(UsageReading.newest(nil, nil) == nil)
}

private let claudeState = """
{"numStartups": 12, "cachedUsageUtilization": {"fetchedAtMs": 1796359324214, "accountUuid": "a",
 "utilization": {"five_hour": {"utilization": 4, "utilization_precise": 3.4, "resets_at": "2026-12-04T05:20:00.848836+00:00", "limit_dollars": null},
                 "seven_day": {"utilization": 15, "utilization_precise": 14.6, "resets_at": "2026-12-07T08:00:00.848859+00:00"},
                 "seven_day_opus": null, "extra_usage": {"is_enabled": false}}}, "projects": {}}
"""

@Test func readsWhatUsageSavedInClaudeState() {
    let r = UsageReading.parse(claudeState: Data(claudeState.utf8))
    // The rounded number is the one claude.ai shows; resets are whole seconds, like the status line's.
    #expect(r == UsageReading(session: UsageWindow(usedPercentage: 4, resetsAt: t(1_796_361_600)),
                              weekly: UsageWindow(usedPercentage: 15, resetsAt: t(1_796_630_400)),
                              observedAt: t(1_796_359_324.214)))
}

@Test func claudeStateWithoutUsableNumbersReadsAsNothing() {
    #expect(UsageReading.parse(claudeState: Data("not json".utf8)) == nil)
    #expect(UsageReading.parse(claudeState: Data(#"{"numStartups": 3}"#.utf8)) == nil)
    #expect(UsageReading.parse(claudeState: Data(#"{"cachedUsageUtilization": {"utilization": {}}}"#.utf8)) == nil)
    // No rounded number: round the precise one. A window that hasn't started has no reset time: skipped.
    let partial = #"{"cachedUsageUtilization": {"fetchedAtMs": 5000, "utilization": {"five_hour": {"utilization": null, "utilization_precise": 3.5, "resets_at": "2026-12-04T05:20:00Z"}, "seven_day": {"utilization": 0, "resets_at": null}}}}"#
    #expect(UsageReading.parse(claudeState: Data(partial.utf8))
            == UsageReading(session: UsageWindow(usedPercentage: 4, resetsAt: t(1_796_361_600)), weekly: nil, observedAt: t(5)))
}
