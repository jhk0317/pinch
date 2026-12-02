import AppKit
import NotifierCore

extension FrameSequencer {
    /// Frames drawn on a layer, each step timed by a one-shot run-loop timer.
    static func on(_ layer: CALayer, image: @escaping @MainActor (String) -> CGImage?) -> FrameSequencer {
        FrameSequencer(
            show: { [weak layer] name in
                guard let layer, let contents = image(name) else { return }
                CATransaction.begin()
                CATransaction.setDisableActions(true)
                if (layer.contents as! CGImage?) !== contents { layer.contents = contents }
                CATransaction.commit()
            },
            wait: { delay, wake in
                let timer = Timer(timeInterval: delay, repeats: false) { _ in MainActor.assumeIsolated { wake() } }
                timer.tolerance = min(0.05, delay * 0.1)
                RunLoop.main.add(timer, forMode: .common)
                return { timer.invalidate() }
            })
    }
}
