import Foundation
import Testing
@testable import NotifierCore

private let t0 = Date(timeIntervalSince1970: 1_000_000)
private func line(_ id: String, _ kind: AlertKind, _ at: TimeInterval) -> AttentionLine {
    AttentionLine(sessionID: id, kind: kind, raisedAt: t0.addingTimeInterval(at))
}

// MARK: resting mood (spec §5.9, 1 / 3 / 6)

@Test func restingIsContentForFinishedSessions() {
    #expect(ClawdMood.resting(lines: [line("a", .done, 0)], now: t0.addingTimeInterval(30)) == .content)
}

@Test func anyWaitingLineKeepsClawdTapping() {
    let lines = [line("a", .waiting, 0), line("b", .done, 5)]
    #expect(ClawdMood.resting(lines: lines, now: t0.addingTimeInterval(30)) == .waiting)
}

@Test func tenMinutesWithoutANewAlertDozes() {
    let lines = [line("a", .waiting, 0)]
    #expect(ClawdMood.resting(lines: lines, now: t0.addingTimeInterval(599)) == .waiting)
    #expect(ClawdMood.resting(lines: lines, now: t0.addingTimeInterval(600)) == .dozing)
}

@Test func aNewAlertWakesClawd() {
    let lines = [line("a", .done, 0), line("b", .done, 650)]
    #expect(ClawdMood.resting(lines: lines, now: t0.addingTimeInterval(700)) == .content)
}

// MARK: farewell (5 / 7)

@Test func farewellDancesWhenEverythingIsDone() {
    #expect(ClawdMood.farewell(reason: .acknowledged, clicked: true, anyoneWorking: false) == .dance)
    #expect(ClawdMood.farewell(reason: .acknowledged, clicked: false, anyoneWorking: false) == .dance)
}

@Test func farewellBowsAfterAClickWhileOthersStillWork() {
    #expect(ClawdMood.farewell(reason: .acknowledged, clicked: true, anyoneWorking: true) == .bow)
    #expect(ClawdMood.farewell(reason: .acknowledged, clicked: false, anyoneWorking: true) == .leap)
}

@Test func heldBackOrTimedOutJustLeaps() {
    // Snooze, screen sharing and notify-once aren't a "you checked everything" moment.
    for reason in [ReturnReason.heldBack, .timedOut] {
        #expect(ClawdMood.farewell(reason: reason, clicked: false, anyoneWorking: false) == .leap)
    }
}

// MARK: hats (8)

private func date(_ month: Int, _ day: Int, _ hour: Int, _ minute: Int = 0) -> Date {
    var c = DateComponents()
    (c.year, c.month, c.day, c.hour, c.minute) = (2026, month, day, hour, minute)
    var calendar = Calendar(identifier: .gregorian)
    calendar.timeZone = TimeZone(identifier: "Asia/Seoul")!
    return calendar.date(from: c)!
}

private var seoul: Calendar {
    var calendar = Calendar(identifier: .gregorian)
    calendar.timeZone = TimeZone(identifier: "Asia/Seoul")!
    return calendar
}

@Test func nightcapFromElevenAtNightUntilFive() {
    #expect(ClawdMood.hat(at: date(11, 30, 22, 59), calendar: seoul) == nil)
    #expect(ClawdMood.hat(at: date(11, 30, 23, 0), calendar: seoul) == .nightcap)
    #expect(ClawdMood.hat(at: date(11, 29, 4, 59), calendar: seoul) == .nightcap)
    #expect(ClawdMood.hat(at: date(11, 29, 5, 0), calendar: seoul) == nil)
}

@Test func santaAllDecemberEvenAtNight() {
    #expect(ClawdMood.hat(at: date(12, 1, 14), calendar: seoul) == .santa)
    #expect(ClawdMood.hat(at: date(12, 31, 23, 30), calendar: seoul) == .santa)
    #expect(ClawdMood.hat(at: date(1, 1, 0, 30), calendar: seoul) == .nightcap)
}

// MARK: gaze (4)

@Test func clawdLooksTowardThePointer() {
    #expect(ClawdMood.gaze(pointerX: 90, spriteMidX: 100) == .left)
    #expect(ClawdMood.gaze(pointerX: 110, spriteMidX: 100) == .right)
}

// MARK: motions

@Test func menuBarIdleStaysCheap() {
    // Always on in the menu bar: at most ~0.7 frame changes per second.
    let idle = ClawdMotions.menuIdle
    #expect(idle.loops)
    #expect(Double(idle.steps.count) / idle.duration <= 0.7)
    #expect(Set(idle.steps.map(\.frame)) == ["idle", "blink", "lookLeft", "lookRight"])
}

@Test func screenIdleFollowsTheMockupTiming() {
    let steps = ClawdMotions.screenIdle.steps
    #expect(steps.map(\.frame) == ["idle", "blink", "idle", "lookLeft", "idle", "lookRight", "idle", "blink", "idle", "blink", "idle"])
    #expect(steps.map(\.duration) == [1.4, 0.14, 0.9, 0.7, 0.3, 0.7, 0.9, 0.12, 0.16, 0.12, 1.2])
}

@Test func cheerRaisesArmsOnEveryRiseOfTheBounce() {
    let cheer = ClawdMotions.cheer(bounces: 4, duration: 1.9)
    #expect(cheer.steps.prefix(8).map(\.frame) == Array(repeating: ["cheerUp", "cheerDown"], count: 4).flatMap { $0 })
    #expect(abs(cheer.steps.prefix(8).reduce(0) { $0 + $1.duration } - 1.9) < 1e-9)
    #expect(cheer.steps.last?.frame == "happy")
    #expect(!cheer.loops)
}

@Test func waitTapsThreeTimesThenGlances() {
    let wait = ClawdMotions.wait
    #expect(wait.loops)
    #expect(wait.steps.map(\.frame) == Array(repeating: ["waitA", "waitB", "waitC", "waitD"], count: 3).flatMap { $0 } + ["waitLook"])
}

@Test func danceEndsWithARisingHeart() {
    let frames = ClawdMotions.dance.steps.map(\.frame)
    #expect(frames == ["danceB", "danceA", "danceB", "danceA", "danceB", "danceHeart1", "danceHeart2", "danceHeart3", "danceEnd"])
}

@Test func restingMotionMatchesTheMood() {
    #expect(ClawdMotions.resting(.content) == ClawdMotions.screenIdle)
    #expect(ClawdMotions.resting(.waiting) == ClawdMotions.wait)
    #expect(ClawdMotions.resting(.dozing) == ClawdMotions.doze)
    #expect(ClawdMotions.wave(.left).steps.map(\.frame) == ["waveLeftB", "waveLeftA"])
}

@Test func aHatIsWornForAWholeMotionOrNotAtAll() {
    // Swapping the hat on and off inside one motion would flicker.
    let available: Set<String> = ["idle@santa", "blink@santa", "lookLeft@santa", "lookRight@santa"]
    let idle = ClawdMotions.screenIdle.wearing(.santa) { available.contains($0) }
    #expect(idle.steps.allSatisfy { $0.frame.hasSuffix("@santa") })
    let wait = ClawdMotions.wait.wearing(.santa) { available.contains($0) }
    #expect(wait == ClawdMotions.wait)
    #expect(ClawdMotions.screenIdle.wearing(nil) { _ in true } == ClawdMotions.screenIdle)
}

@Test func motionFrameAtLoopsAndHolds() {
    let m = FrameMotion(steps: [MotionStep("a", 1), MotionStep("b", 1)], loops: true)
    #expect(m.frame(at: 0.5) == "a" && m.frame(at: 1.5) == "b" && m.frame(at: 2.5) == "a")
    let once = FrameMotion(steps: [MotionStep("a", 1), MotionStep("b", 1)], loops: false)
    #expect(once.frame(at: 5) == "b")
}

// MARK: new alerts cut a bow or dance short (review finding: sound held back by a dance)

@Test func jumpsHopsAndSoundsAreNewAlerts() {
    #expect(PresentationCommand.jumpOut(lines: [], overflow: 0, sound: nil).isNewAlert)
    #expect(PresentationCommand.update(lines: [], overflow: 0, hop: true, sound: nil).isNewAlert)
    #expect(PresentationCommand.update(lines: [], overflow: 0, hop: false, sound: .done).isNewAlert)
    #expect(PresentationCommand.sound(.waiting).isNewAlert)
}

@Test func refreshesRemindersAndReturnsAreNotNewAlerts() {
    #expect(!PresentationCommand.update(lines: [], overflow: 0, hop: false, sound: nil).isNewAlert)
    #expect(!PresentationCommand.rebounce(sound: .waiting).isNewAlert)
    #expect(!PresentationCommand.returnToMenuBar(.acknowledged).isNewAlert)
}
