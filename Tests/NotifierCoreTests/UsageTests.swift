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

// MARK: merging a status line's reading into the saved one

private func reading(_ session: (Double, Double)?, _ weekly: (Double, Double)?, at: Double) -> UsageReading {
    UsageReading(session: session.map { UsageWindow(usedPercentage: $0.0, resetsAt: t($0.1)) },
                 weekly: weekly.map { UsageWindow(usedPercentage: $0.0, resetsAt: t($0.1)) }, observedAt: t(at))
}

@Test func aStaleSessionCannotLowerTheSavedUsage() {
    let saved = reading((60, 1000), (20, 9000), at: 100)
    let stale = reading((40, 1000), (18, 9000), at: 200)
    #expect(stale.merged(into: saved, now: t(200)) == nil)   // nothing new: no write, the time stays
    let fresher = reading((65, 1000), (18, 9000), at: 300)
    #expect(fresher.merged(into: saved, now: t(300)) == reading((65, 1000), (20, 9000), at: 300))
}


@Test func aNewWindowTakesTheFreshNumber() {
    let saved = reading((90, 1000), (20, 9000), at: 100)
    let next = reading((5, 19_000), (20, 9000), at: 1200)
    #expect(next.merged(into: saved, now: t(1200)) == reading((5, 19_000), (20, 9000), at: 1200))
}

@Test func aMissingWindowKeepsTheSavedOneUntilItResets() {
    let saved = reading((60, 1000), (20, 9000), at: 100)
    let weekOnly = reading(nil, (21, 9000), at: 200)
    #expect(weekOnly.merged(into: saved, now: t(200)) == reading((60, 1000), (21, 9000), at: 200))
    #expect(weekOnly.merged(into: saved, now: t(1000)) == reading(nil, (21, 9000), at: 1000))
    #expect(reading((1, 2000), nil, at: 5).merged(into: nil, now: t(5)) == reading((1, 2000), nil, at: 5))
}

@Test func impossiblePercentagesAreClamped() throws {
    let wild = try #require(UsageReading.parse(statusLineInput: Data(
        #"{"rate_limits":{"five_hour":{"used_percentage":1e308,"resets_at":1000},"seven_day":{"used_percentage":-4,"resets_at":9000}}}"#.utf8), now: t(1)))
    #expect(wild.session?.usedPercentage == 1000 && wild.weekly?.usedPercentage == 0)
}

// MARK: when a reading was last confirmed, and Claude Code's /usage numbers

@Test func theSameNumbersConfirmTheReadingAtMostEveryFifteenSeconds() {
    let saved = reading((60, 1000), (20, 9000), at: 100)
    let same = reading((60, 1000), (20, 9000), at: 0)
    #expect(same.merged(into: saved, now: t(110)) == nil)                        // no write every few hundred ms
    #expect(same.merged(into: saved, now: t(130)) == reading((60, 1000), (20, 9000), at: 130))
    // An older session's smaller number confirms nothing.
    #expect(reading((40, 1000), (20, 9000), at: 0).merged(into: saved, now: t(130)) == nil)
}

@Test func theNewestOfTheStatusLineAndUsageCommandWins() {
    let statusLine = reading((60, 1000), (20, 9000), at: 100)
    let usage = reading((64, 1000), (21, 9000), at: 150)
    #expect(UsageReading.newest(statusLine, usage) == reading((64, 1000), (21, 9000), at: 150))
    #expect(UsageReading.newest(usage, statusLine) == reading((64, 1000), (21, 9000), at: 150))
    // Within a window usage only grows, so an older higher number stays; the time is the newest.
    #expect(UsageReading.newest(reading((70, 1000), (20, 9000), at: 100), reading((64, 1000), (20, 9000), at: 150))
            == reading((70, 1000), (20, 9000), at: 150))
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
