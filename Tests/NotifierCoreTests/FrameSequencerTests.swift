import Foundation
import Testing
@testable import NotifierCore

/// A stand-in for the layer and the run loop: records the frames shown and holds the pending waits.
@MainActor
private final class Stage {
    var shown: [String] = []
    var pending: [(id: Int, delay: TimeInterval, wake: FrameSequencer.Wake)] = []
    private var nextID = 0

    lazy var sequencer = FrameSequencer(
        show: { [unowned self] in self.shown.append($0) },
        wait: { [unowned self] delay, wake in
            let id = self.nextID
            self.nextID += 1
            self.pending.append((id, delay, wake))
            return { [unowned self] in self.pending.removeAll { $0.id == id } }
        })

    /// Lets the earliest pending wait run out.
    func tick() {
        pending.removeFirst().wake()
    }
}

private let bow = FrameMotion(steps: [MotionStep("blink", 1.1), MotionStep("happy", 0.5)], loops: false)
private let loop = FrameMotion(steps: [MotionStep("a", 0.2), MotionStep("b", 0.3)], loops: true)

@MainActor @Test func aOneShotShowsEachFrameThenCallsItsCompletionOnce() {
    let stage = Stage()
    var done = 0
    stage.sequencer.play(bow) { done += 1 }
    #expect(stage.shown == ["blink"])
    #expect(stage.pending.map { $0.delay } == [1.1])
    stage.tick()
    #expect(stage.shown == ["blink", "happy"])
    #expect(done == 0)
    stage.tick()
    #expect(done == 1)
    #expect(!stage.sequencer.isPlaying)
    #expect(stage.pending.isEmpty)
}

@MainActor @Test func aLoopWrapsAndNeverCompletes() {
    let stage = Stage()
    var done = 0
    stage.sequencer.play(loop) { done += 1 }
    stage.tick()
    stage.tick()
    stage.tick()
    #expect(stage.shown == ["a", "b", "a", "b"])
    #expect(done == 0)
    #expect(stage.sequencer.isPlaying)
    #expect(stage.pending.count == 1)
}

@MainActor @Test func stopDropsTheCompletionAndTheWait() {
    let stage = Stage()
    var done = 0
    stage.sequencer.play(bow) { done += 1 }
    stage.sequencer.stop()
    #expect(done == 0)
    #expect(stage.pending.isEmpty)
    #expect(!stage.sequencer.isPlaying)
}

/// Screens sleeping in the middle of a bow or dance must not strand whatever waits for it to end
/// (it would leave the command queue stuck and the menu-bar Clawd hidden).
@MainActor @Test func goingDarkFinishesAOneShotAndRunsItsCompletion() {
    let stage = Stage()
    var done = 0
    stage.sequencer.play(bow) { done += 1 }
    stage.sequencer.isDark = true
    #expect(done == 1)
    #expect(stage.shown.last == "happy")
    #expect(stage.pending.isEmpty)
    #expect(!stage.sequencer.isPlaying)
}

@MainActor @Test func goingDarkStopsALoopWhereItIs() {
    let stage = Stage()
    stage.sequencer.play(loop)
    stage.tick()
    stage.sequencer.isDark = true
    #expect(stage.shown == ["a", "b"])
    #expect(stage.pending.isEmpty)
    #expect(!stage.sequencer.isPlaying)
}

/// An alert that lands while the screens sleep must not start a loop that runs all night.
@MainActor @Test func inTheDarkAMotionShowsOneFrameAndNeverWakes() {
    let stage = Stage()
    var done = 0
    stage.sequencer.isDark = true
    stage.sequencer.play(loop)
    #expect(stage.shown == ["a"])
    #expect(stage.pending.isEmpty)
    stage.sequencer.play(bow) { done += 1 }
    #expect(stage.shown.last == "happy")
    #expect(done == 1)
    #expect(stage.pending.isEmpty)
}

@MainActor @Test func lightAgainLetsMotionsRun() {
    let stage = Stage()
    stage.sequencer.isDark = true
    stage.sequencer.isDark = false
    stage.sequencer.play(loop)
    #expect(stage.pending.count == 1)
    #expect(stage.sequencer.isPlaying)
}

/// A new alert cuts a dance short instead of waiting for it.
@MainActor @Test func finishEndsAOneShotEarlyAndRunsItsCompletionOnce() {
    let stage = Stage()
    var done = 0
    stage.sequencer.play(bow) { done += 1 }
    stage.sequencer.finish()
    stage.sequencer.finish()
    #expect(done == 1)
    #expect(stage.shown == ["blink", "happy"])
    #expect(stage.pending.isEmpty)
}

@MainActor @Test func aCompletionMayStartTheNextMotion() {
    let stage = Stage()
    stage.sequencer.play(bow) { stage.sequencer.play(loop) }
    stage.sequencer.finish()
    #expect(stage.sequencer.isPlaying)
    #expect(stage.shown.last == "a")
    #expect(stage.pending.count == 1)
}

@MainActor @Test func holdShowsOneFrameAndStops() {
    let stage = Stage()
    stage.sequencer.play(loop)
    stage.sequencer.hold("worried")
    #expect(stage.shown.last == "worried")
    #expect(stage.pending.isEmpty)
    #expect(!stage.sequencer.isPlaying)
}
