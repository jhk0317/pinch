import Foundation
import Testing
@testable import NotifierCore

// The mark at the left of a session row in the menu (spec §5.5, 2026-12-07).

private func close(_ a: [Double], _ b: [Double]) -> Bool {
    a.count == b.count && zip(a, b).allSatisfy { abs($0 - $1) < 1e-9 }
}

@Test func markerForEachState() {
    #expect(SessionMarker(.done) == .waitingOnYou)
    #expect(SessionMarker(.waiting) == .waitingOnYou)
    #expect(SessionMarker(.working) == .working)
    #expect(SessionMarker(.idle) == SessionMarker.none)
    #expect(SessionMarker(.backgroundWait) == SessionMarker.none)
    #expect(SessionMarker(.looping) == SessionMarker.none)
}

@Test func dotsRestAtStart() {
    #expect(TypingDots.lifts(at: 0) == [0, 0, 0])
}

@Test func firstDotPeaksFirst() {
    let lifts = TypingDots.lifts(at: 0.33)
    #expect(abs(lifts[0] - 3) < 1e-9)
    #expect(lifts[0] > lifts[1] && lifts[1] > lifts[2] && lifts[2] > 0)
}

@Test func dotsPeakInTurn() {
    #expect(abs(TypingDots.lifts(at: 0.48)[1] - 3) < 1e-9)
    #expect(abs(TypingDots.lifts(at: 0.63)[2] - 3) < 1e-9)
}

@Test func repeatsEveryPeriod() {
    for t in stride(from: -2.4, through: 2.4, by: 0.05) {
        #expect(close(TypingDots.lifts(at: t), TypingDots.lifts(at: t + 1.2)), "t = \(t)")
        #expect(close(TypingDots.lifts(at: t), TypingDots.lifts(at: t + 3600)), "t = \(t)")
    }
}

@Test func staysWithinHeight() {
    for t in stride(from: -5.0, through: 5.0, by: 0.01) {
        let lifts = TypingDots.lifts(at: t)
        #expect(lifts.count == 3 && lifts.allSatisfy { (0...3).contains($0) }, "t = \(t)")
    }
}

@Test func reduceMotionKeepsDotsStill() {
    #expect(TypingDots.lifts(at: 0.33, reduceMotion: true) == [0, 0, 0])
}
