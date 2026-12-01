import Foundation

public struct MotionStep: Equatable, Sendable {
    public var frame: String
    public var duration: TimeInterval

    public init(_ frame: String, _ duration: TimeInterval) {
        self.frame = frame
        self.duration = duration
    }
}

/// A timed run of skin frames. The app plays it with one-shot timers, so the cost is one wake-up
/// per frame change.
public struct FrameMotion: Equatable, Sendable {
    public var steps: [MotionStep]
    public var loops: Bool

    public init(steps: [MotionStep], loops: Bool) {
        self.steps = steps
        self.loops = loops
    }

    public var duration: TimeInterval { steps.reduce(0) { $0 + $1.duration } }

    /// The frame showing `elapsed` seconds in; a loop wraps, a one-shot holds its last frame.
    public func frame(at elapsed: TimeInterval) -> String {
        guard let last = steps.last else { return "idle" }
        var t = loops && duration > 0 ? elapsed.truncatingRemainder(dividingBy: duration) : elapsed
        for step in steps {
            if t < step.duration { return step.frame }
            t -= step.duration
        }
        return last.frame
    }

    /// The same motion in a hat, if the skin has the hat version of every frame; otherwise unchanged,
    /// so a hat never pops on and off within one motion.
    public func wearing(_ hat: Hat?, available: (String) -> Bool) -> FrameMotion {
        guard let hat else { return self }
        let named = steps.map { MotionStep("\($0.frame)@\(hat.rawValue)", $0.duration) }
        return named.allSatisfy({ available($0.frame) }) ? FrameMotion(steps: named, loops: loops) : self
    }
}

/// Frame timings from the approved mockup (spec §5.9).
public enum ClawdMotions {
    /// Menu bar, nothing working: the mockup's blinking and glancing, spread out because it is always on.
    public static let menuIdle = FrameMotion(steps: [
        MotionStep("idle", 4.0), MotionStep("blink", 0.14), MotionStep("idle", 5.0), MotionStep("lookLeft", 0.7),
        MotionStep("idle", 0.3), MotionStep("lookRight", 0.7), MotionStep("idle", 4.5), MotionStep("blink", 0.12),
        MotionStep("idle", 0.16), MotionStep("blink", 0.12),
    ], loops: true)

    /// Menu bar, a session working.
    public static let typing = FrameMotion(steps: [MotionStep("typeA", 0.15), MotionStep("typeB", 0.15)], loops: true)

    /// On screen, resting after finished sessions.
    public static let screenIdle = FrameMotion(steps: [
        MotionStep("idle", 1.4), MotionStep("blink", 0.14), MotionStep("idle", 0.9), MotionStep("lookLeft", 0.7),
        MotionStep("idle", 0.3), MotionStep("lookRight", 0.7), MotionStep("idle", 0.9), MotionStep("blink", 0.12),
        MotionStep("idle", 0.16), MotionStep("blink", 0.12), MotionStep("idle", 1.2),
    ], loops: true)

    /// Arms up on every rise of a bounce, down on every fall, then a happy face.
    public static func cheer(bounces: Int, duration: TimeInterval) -> FrameMotion {
        let half = duration / Double(max(1, bounces) * 2)
        let steps = (0 ..< max(1, bounces)).flatMap { _ in [MotionStep("cheerUp", half), MotionStep("cheerDown", half)] }
        return FrameMotion(steps: steps + [MotionStep("happy", 0.9)], loops: false)
    }

    /// "?" bobbing over the head while the feet tap, with a glance every few taps.
    public static let wait = FrameMotion(
        steps: (0 ..< 3).flatMap { _ in ["waitA", "waitB", "waitC", "waitD"].map { MotionStep($0, 0.22) } } + [MotionStep("waitLook", 0.7)],
        loops: true)

    public static func wave(_ gaze: Gaze) -> FrameMotion {
        let side = gaze == .left ? "Left" : "Right"
        return FrameMotion(steps: [MotionStep("wave\(side)B", 0.26), MotionStep("wave\(side)A", 0.26)], loops: true)
    }

    /// Eyes closed for the bow, then a happy face.
    public static let bow = FrameMotion(steps: [MotionStep("blink", 1.1), MotionStep("happy", 0.5)], loops: false)

    public static let doze = FrameMotion(steps: [MotionStep("dozeA", 0.6), MotionStep("dozeB", 0.6)], loops: true)

    /// Woken by the next bounce.
    public static let startled = FrameMotion(steps: [MotionStep("startled", 0.36)], loops: false)

    public static let dance = FrameMotion(steps: [
        MotionStep("danceB", 0.33), MotionStep("danceA", 0.33), MotionStep("danceB", 0.33), MotionStep("danceA", 0.33),
        MotionStep("danceB", 0.33), MotionStep("danceHeart1", 0.33), MotionStep("danceHeart2", 0.33),
        MotionStep("danceHeart3", 0.33), MotionStep("danceEnd", 0.9),
    ], loops: false)

    public static func resting(_ mood: RestingMood) -> FrameMotion {
        switch mood {
        case .content: screenIdle
        case .waiting: wait
        case .dozing: doze
        }
    }
}
