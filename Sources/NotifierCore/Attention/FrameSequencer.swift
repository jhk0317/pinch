import Foundation

/// Plays a `FrameMotion` through two host hooks: `show` puts a frame up, and `wait` calls back once
/// after a delay and returns a way to cancel that. One wake-up per frame change, nothing in between,
/// so an idle loop costs a wake-up every few seconds. A one-shot motion holds its last frame and
/// then runs its completion.
///
/// While dark (screens asleep) nothing waits: a loop shows its first frame and stays there, and a
/// one-shot jumps to its last frame and completes at once, so whatever waits for a bow or a dance
/// is never left stranded.
@MainActor
public final class FrameSequencer {
    public typealias Wake = @MainActor @Sendable () -> Void
    public typealias Cancel = @MainActor () -> Void

    private let show: @MainActor (String) -> Void
    private let wait: @MainActor (TimeInterval, @escaping Wake) -> Cancel
    public private(set) var motion: FrameMotion?
    private var index = 0
    private var cancel: Cancel?
    private var completion: (@MainActor () -> Void)?

    public init(show: @escaping @MainActor (String) -> Void,
                wait: @escaping @MainActor (_ delay: TimeInterval, _ wake: @escaping Wake) -> Cancel) {
        self.show = show
        self.wait = wait
    }

    public var isPlaying: Bool { motion != nil }

    /// Going dark finishes whatever is playing; nothing runs until it is light again.
    public var isDark = false {
        didSet { if isDark, !oldValue { finish() } }
    }

    public func play(_ motion: FrameMotion, then completion: (@MainActor () -> Void)? = nil) {
        stop()
        guard let first = motion.steps.first, let last = motion.steps.last else { completion?(); return }
        if isDark {
            show(motion.loops ? first.frame : last.frame)
            if !motion.loops { completion?() }
            return
        }
        self.motion = motion
        self.completion = completion
        index = 0
        show(first.frame)
        schedule()
    }

    /// Stops without running the completion; the current frame stays.
    public func stop() {
        cancel?()
        cancel = nil
        motion = nil
        completion = nil
    }

    /// Ends the motion now: a one-shot jumps to its last frame and runs its completion; a loop
    /// stops where it is.
    public func finish() {
        guard let motion else { return }
        let done = completion
        stop()
        guard !motion.loops, let last = motion.steps.last else { return }
        show(last.frame)
        done?()
    }

    /// Shows one frame and stops any motion.
    public func hold(_ frame: String) {
        stop()
        show(frame)
    }

    private func schedule() {
        guard let motion, motion.steps.indices.contains(index) else { return }
        cancel = wait(motion.steps[index].duration) { [weak self] in self?.advance() }
    }

    private func advance() {
        guard let motion else { return }
        cancel = nil
        index += 1
        if index >= motion.steps.count {
            guard motion.loops else {
                let done = completion
                self.motion = nil
                completion = nil
                done?()
                return
            }
            index = 0
        }
        show(motion.steps[index].frame)
        schedule()
    }
}
