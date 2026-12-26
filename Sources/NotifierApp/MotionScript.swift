import NotifierCore
import QuartzCore

/// One animation phase for the Clawd sprite layer: positions are the sprite's bottom-centre,
/// scales are absolute (1 = landed size, 64×40 pt). Values come from the approved B-2 mockup
/// (docs/superpowers/specs/2026-11-29-menubar-clawd-mockups/motion-v2.html).
struct MotionPhase {
    var duration: CFTimeInterval
    var keyTimes: [Double]
    var positions: [CGPoint]
    var scales: [CGSize]
    var timing: [CAMediaTimingFunction]

    var finalPosition: CGPoint { positions.last ?? .zero }
    var finalScale: CGSize { scales.last ?? CGSize(width: 1, height: 1) }
}

enum MotionScript {
    /// Landed sprite size; layout lives in `OverlayGeometry`.
    static let landedSize = OverlayGeometry.landedSize
    /// The menu-bar sprite is 24×15 pt, i.e. 0.375 of the landed size.
    static let menuScale: CGFloat = 0.375
    static let crouchDuration: CFTimeInterval = 0.15
    static let leapDuration: CFTimeInterval = 0.56
    static let landingBounce = (heights: [CGFloat](repeating: 32, count: 4), duration: 1.9)
    static let hopBounce = (heights: [CGFloat](repeating: 26, count: 3), duration: 1.35)
    static let reducedHop = (heights: [CGFloat]([12]), duration: 0.35)
    static let waveInterval: TimeInterval = 0.3
    /// Hovering eases Clawd back to rest over this long instead of stopping it dead.
    static let settleDuration: CFTimeInterval = 0.3

    static var easeOut: CAMediaTimingFunction { CAMediaTimingFunction(controlPoints: 0.2, 0.7, 0.4, 1) }
    static var easeIn: CAMediaTimingFunction { CAMediaTimingFunction(controlPoints: 0.6, 0, 0.8, 0.3) }

    static func scaled(_ s: CGFloat, _ sx: CGFloat = 1, _ sy: CGFloat = 1) -> CGSize {
        CGSize(width: s * sx, height: s * sy)
    }

    static func crouch(at point: CGPoint, menuScale: CGFloat = menuScale) -> MotionPhase {
        MotionPhase(duration: crouchDuration, keyTimes: [0, 1], positions: [point, point],
                    scales: [scaled(menuScale), scaled(menuScale, 1.25, 0.68)], timing: [CAMediaTimingFunction(name: .easeOut)])
    }

    static func leap(from start: CGPoint, to landing: CGPoint, menuScale: CGFloat = menuScale) -> MotionPhase {
        let mid = CGPoint(x: start.x + (landing.x - start.x) * 0.35, y: start.y + 2)
        return MotionPhase(
            duration: leapDuration, keyTimes: [0, 0.35, 1], positions: [start, mid, landing],
            scales: [scaled(menuScale, 1.25, 0.68), scaled(menuScale * 1.5, 0.9, 1.15), scaled(1, 1.22, 0.78)],
            timing: [CAMediaTimingFunction(controlPoints: 0.5, 0, 0.9, 0.4), CAMediaTimingFunction(name: .easeOut)])
    }

    static func leapBack(from landing: CGPoint, to start: CGPoint, menuScale: CGFloat = menuScale) -> MotionPhase {
        let mid = CGPoint(x: landing.x + (start.x - landing.x) * 0.55, y: start.y + 8)
        return MotionPhase(
            duration: leapDuration, keyTimes: [0, 0.6, 1], positions: [landing, mid, start],
            scales: [scaled(1, 1.22, 0.78), scaled(menuScale * 1.5, 0.9, 1.12), scaled(menuScale)],
            timing: [CAMediaTimingFunction(controlPoints: 0.3, 0, 0.6, 1), CAMediaTimingFunction(name: .easeIn)])
    }

    /// The bow from the mockup: tip forward 14°, dip and squash a little, hold, straighten (1.1 s).
    /// Negative angle: clockwise on screen, as in the mockup.
    static func bowTilt() -> CAKeyframeAnimation {
        let tipped = CATransform3DConcat(CATransform3DMakeScale(1.02, 0.94, 1),
                                         CATransform3DConcat(CATransform3DMakeRotation(-14 * .pi / 180, 0, 0, 1),
                                                             CATransform3DMakeTranslation(0, -2, 0)))
        let animation = CAKeyframeAnimation(keyPath: "transform")
        animation.values = [CATransform3DIdentity, tipped, tipped, CATransform3DIdentity].map { NSValue(caTransform3D: $0) }
        animation.keyTimes = [0, 0.35, 0.7, 1]
        animation.duration = 1.1
        animation.timingFunction = CAMediaTimingFunction(name: .easeInEaseOut)
        return animation
    }

    /// The dance's wiggle: ±6° on every step, easing back each time.
    static func danceWiggle(steps: Int, stepDuration: CFTimeInterval) -> CAKeyframeAnimation {
        var values: [NSValue] = [], times: [NSNumber] = []
        let total = Double(steps) * stepDuration
        for i in 0 ..< steps {
            let angle = (i % 2 == 0 ? 6.0 : -6.0) * .pi / 180
            let start = Double(i) * stepDuration
            values.append(NSValue(caTransform3D: CATransform3DMakeRotation(angle, 0, 0, 1)))
            times.append(NSNumber(value: start / total))
            values.append(NSValue(caTransform3D: CATransform3DIdentity))
            times.append(NSNumber(value: (start + stepDuration * 0.9) / total))
        }
        // Core Animation expects key times to end at 1; without it the wiggle drifts off the frames.
        values.append(NSValue(caTransform3D: CATransform3DIdentity))
        times.append(1)
        let animation = CAKeyframeAnimation(keyPath: "transform")
        animation.values = values
        animation.keyTimes = times
        animation.duration = total
        return animation
    }

    /// Dock-style bounce in place: squash on each landing, stretch at each peak.
    static func bounce(at base: CGPoint, heights: [CGFloat], duration: CFTimeInterval) -> MotionPhase {
        var times: [Double] = [], positions: [CGPoint] = [], scales: [CGSize] = [], timing: [CAMediaTimingFunction] = []
        let n = Double(heights.count)
        for (i, h) in heights.enumerated() {
            times.append(Double(i) / n)
            positions.append(base)
            scales.append(scaled(1, 1.18, 0.8))
            times.append((Double(i) + 0.5) / n)
            positions.append(CGPoint(x: base.x, y: base.y + h))
            scales.append(scaled(1, 0.95, 1.07))
            timing += [easeOut, easeIn]
        }
        times.append(1)
        positions.append(base)
        scales.append(scaled(1))
        return MotionPhase(duration: duration, keyTimes: times, positions: positions, scales: scales, timing: timing)
    }
}
