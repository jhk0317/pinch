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

@Test func theMenuBarShowsTheSessionUnlessTheWeekIsMoreUrgent() {
    let both = UsageReading(session: UsageWindow(usedPercentage: 42.4, resetsAt: t(1000)),
                            weekly: UsageWindow(usedPercentage: 85, resetsAt: t(9000)), observedAt: t(1))
    let calm = UsageReading(session: UsageWindow(usedPercentage: 42.4, resetsAt: t(1000)),
                            weekly: UsageWindow(usedPercentage: 18, resetsAt: t(9000)), observedAt: t(1))
    let shown = UsageDisplay.menuBar(calm, sessionThresholds: [80], weeklyThresholds: [80], mode: .always, now: t(2))
    #expect(shown?.weekly == false && shown?.percent == 42 && shown?.level == .normal)
    let urgent = UsageDisplay.menuBar(both, sessionThresholds: [80], weeklyThresholds: [80], mode: .always, now: t(2))
    #expect(urgent?.weekly == true && urgent?.percent == 85 && urgent?.level == .warning)
}

@Test func theMenuBarFallsBackToTheWeekAndHonoursItsMode() {
    let weekOnly = UsageReading(session: UsageWindow(usedPercentage: 99, resetsAt: t(10)),
                                weekly: UsageWindow(usedPercentage: 30, resetsAt: t(9000)), observedAt: t(1))
    #expect(UsageDisplay.menuBar(weekOnly, sessionThresholds: [80], weeklyThresholds: [80], mode: .always, now: t(20))?.weekly == true)
    #expect(UsageDisplay.menuBar(weekOnly, sessionThresholds: [80], weeklyThresholds: [80], mode: .whenWarning, now: t(20)) == nil)
    #expect(UsageDisplay.menuBar(weekOnly, sessionThresholds: [80], weeklyThresholds: [80], mode: .whenWarning, now: t(5))?.percent == 99)
    #expect(UsageDisplay.menuBar(weekOnly, sessionThresholds: [80], weeklyThresholds: [80], mode: .off, now: t(5)) == nil)
    #expect(UsageDisplay.menuBar(nil, sessionThresholds: [80], weeklyThresholds: [80], mode: .always, now: t(5)) == nil)
}

@Test func thresholdsAreWholePercentagesFromOneToAHundred() {
    #expect(UsageThresholds.normalized([100, 80, 80, 0, 150, -3, 50]) == [50, 80, 100])
}
