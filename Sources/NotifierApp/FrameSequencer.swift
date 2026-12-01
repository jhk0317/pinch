import AppKit
import NotifierCore

/// Plays a `FrameMotion` on a layer: one one-shot timer per frame change, nothing in between, so an
/// idle loop costs a wake-up every few seconds. A one-shot motion holds its last frame and then
/// calls its completion.
@MainActor
final class FrameSequencer {
    private let layer: CALayer
    private let image: (String) -> CGImage?
    private(set) var motion: FrameMotion?
    private var index = 0
    private var timer: Timer?
    private var completion: (() -> Void)?

    init(layer: CALayer, image: @escaping (String) -> CGImage?) {
        self.layer = layer
        self.image = image
    }

    var isPlaying: Bool { motion != nil }

    func play(_ motion: FrameMotion, then completion: (() -> Void)? = nil) {
        stop()
        guard !motion.steps.isEmpty else { completion?(); return }
        self.motion = motion
        self.completion = completion
        index = 0
        show()
        schedule()
    }

    /// Stops without calling the completion; the current frame stays.
    func stop() {
        timer?.invalidate()
        timer = nil
        motion = nil
        completion = nil
    }

    /// Shows one frame and stops any motion.
    func hold(_ frame: String) {
        stop()
        set(frame)
    }

    private func show() {
        guard let motion, motion.steps.indices.contains(index) else { return }
        set(motion.steps[index].frame)
    }

    private func set(_ frame: String) {
        guard let contents = image(frame) else { return }
        CATransaction.begin()
        CATransaction.setDisableActions(true)
        if (layer.contents as! CGImage?) !== contents { layer.contents = contents }
        CATransaction.commit()
    }

    private func schedule() {
        guard let motion, motion.steps.indices.contains(index) else { return }
        let duration = motion.steps[index].duration
        let timer = Timer(timeInterval: duration, repeats: false) { [weak self] _ in
            MainActor.assumeIsolated { self?.advance() }
        }
        timer.tolerance = min(0.05, duration * 0.1)
        RunLoop.main.add(timer, forMode: .common)
        self.timer = timer
    }

    private func advance() {
        guard let motion else { return }
        index += 1
        if index >= motion.steps.count {
            guard motion.loops else {
                let done = completion
                self.motion = nil
                self.completion = nil
                timer = nil
                done?()
                return
            }
            index = 0
        }
        show()
        schedule()
    }
}
