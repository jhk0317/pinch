import AppKit
import NotifierCore

/// A transparent panel that never takes focus: Clawd and the bubble live here while "out".
final class OverlayPanel: NSPanel {
    override var canBecomeKey: Bool { false }
    override var canBecomeMain: Bool { false }
}

/// The root view: forwards clicks on the landed sprite.
final class OverlayRootView: NSView {
    var spriteHitRect: NSRect = .zero
    var onSpriteClick: (() -> Void)?

    override func acceptsFirstMouse(for event: NSEvent?) -> Bool { true }

    override func mouseDown(with event: NSEvent) {
        if spriteHitRect.contains(convert(event.locationInWindow, from: nil)) { onSpriteClick?() }
    }
}

/// Performs presentation commands: Clawd leaps out of the menu bar, bounces like a Dock icon,
/// shows the bubble, rebounces, and leaps back (spec §5.2, B-2 mockup).
@MainActor
final class OverlayController: Presenter {
    var onSelect: ((String) -> Void)?

    private weak var model: AppModel?
    private let panel: OverlayPanel
    private let root = OverlayRootView()
    private let sprite = CALayer()
    private let bubble = BubbleView(frame: .zero)
    private let sounds: SoundPlayer
    private var frames: [String: CGImage] = [:]

    private var queue: [PresentationCommand] = []
    private var busy = false
    private var isOut = false
    private var landed = false
    /// The pointer is over Clawd or the bubble: Clawd holds still so it is easy to click.
    private var hovering = false
    private var start = CGPoint.zero      // panel-local sprite bottom-centre in the menu bar
    private var landing = CGPoint.zero    // panel-local sprite bottom-centre on screen
    private var geometry: OverlayGeometry?
    private var lines: [AttentionLine] = []
    private var overflow = 0
    private var waveTimer: Timer?
    private var hoverMonitors: [Any] = []
    private var screensAsleep = false
    private var wavePhase = false

    init(model: AppModel, skin: Skin, soundsDirectory: URL) {
        self.model = model
        sounds = SoundPlayer(soundsDirectory: soundsDirectory)
        for name in Skin.requiredFrames { frames[name] = SpriteRenderer.cgImage(skin: skin, frame: name) }

        panel = OverlayPanel(contentRect: .zero, styleMask: [.borderless, .nonactivatingPanel], backing: .buffered, defer: false)
        panel.isOpaque = false
        panel.backgroundColor = .clear
        panel.hasShadow = false
        panel.level = .statusBar
        panel.collectionBehavior = [.canJoinAllSpaces, .fullScreenAuxiliary, .stationary, .ignoresCycle]
        panel.hidesOnDeactivate = false
        panel.ignoresMouseEvents = true
        panel.isReleasedWhenClosed = false
        panel.acceptsMouseMovedEvents = true

        root.wantsLayer = true
        panel.contentView = root
        sprite.anchorPoint = CGPoint(x: 0.5, y: 0)
        sprite.bounds = CGRect(origin: .zero, size: MotionScript.landedSize)
        sprite.magnificationFilter = .nearest
        sprite.contentsGravity = .resize
        sprite.contents = frames["idle"]
        root.layer?.addSublayer(sprite)
        bubble.isHidden = true
        root.addSubview(bubble)

        bubble.onSelect = { [weak self] id in self?.onSelect?(id) }
        root.onSpriteClick = { [weak self] in
            guard let self, let newest = self.lines.last else { return }
            self.onSelect?(newest.sessionID)
        }
    }

    /// The sound player, shared with settings and onboarding for previews.
    var soundPlayer: SoundPlayer { sounds }

    // MARK: Presenter

    func perform(_ commands: [PresentationCommand]) {
        queue += commands
        runNext()
    }

    private func runNext() {
        guard !busy, !queue.isEmpty else { return }
        busy = true
        let done: () -> Void = { [weak self] in
            self?.busy = false
            self?.runNext()
        }
        switch queue.removeFirst() {
        case let .jumpOut(lines, overflow, sound):
            if isOut { update(lines: lines, overflow: overflow, hop: true, sound: sound, then: done) }
            else { jumpOut(lines: lines, overflow: overflow, sound: sound, then: done) }
        case let .update(lines, overflow, hop, sound):
            update(lines: lines, overflow: overflow, hop: hop, sound: sound, then: done)
        case let .rebounce(sound):
            guard isOut else { return done() }
            play(sound)
            hop(then: done)
        case .returnToMenuBar:
            guard isOut else { return done() }
            returnToMenuBar(then: done)
        case let .sound(kind):
            play(kind)
            done()
        }
    }

    // MARK: commands

    private func jumpOut(lines: [AttentionLine], overflow: Int, sound: AlertKind?, then done: @escaping () -> Void) {
        self.lines = lines
        self.overflow = overflow
        guard layoutForCurrentScreen() else {
            play(sound)   // no screen: the sound and the badge still tell
            return done()
        }
        isOut = true
        landed = false
        panel.ignoresMouseEvents = true
        stopWaving()
        bubble.isHidden = true
        setSprite(frame: "idle", position: start, scale: MotionScript.scaled(MotionScript.menuScale))
        sprite.opacity = 1
        panel.orderFrontRegardless()
        model?.setStatusItemHidden(true)
        play(sound)

        if reduceMotion {
            setSprite(frame: "idle", position: landing, scale: MotionScript.scaled(1))
            sprite.opacity = 0
            fade(to: 1) { [weak self] in self?.land(then: done) }
            return
        }
        run(MotionScript.crouch(at: start)) { [weak self] in
            guard let self else { return }
            self.run(MotionScript.leap(from: self.start, to: self.landing)) { [weak self] in self?.land(then: done) }
        }
    }

    private func land(then done: @escaping () -> Void) {
        showBubble()
        startHoverTracking()   // from the landing on, so the first bounces can already be calmed by hovering
        let finish: () -> Void = { [weak self] in
            guard let self else { return }
            self.landed = true
            self.startWaving()
            done()
        }
        if hovering { return finish() }
        let bounce = reduceMotion ? MotionScript.reducedHop : MotionScript.landingBounce
        run(MotionScript.bounce(at: landing, heights: bounce.heights, duration: bounce.duration), then: finish)
    }

    private func update(lines: [AttentionLine], overflow: Int, hop: Bool, sound: AlertKind?, then done: @escaping () -> Void) {
        self.lines = lines
        self.overflow = overflow
        guard isOut else { return done() }
        showBubble()
        if hop {
            play(sound)
            self.hop(then: done)
        } else {
            done()
        }
    }

    func setScreensAsleep(_ asleep: Bool) {
        screensAsleep = asleep
        if asleep { stopWaving() } else if landed && isOut { startWaving() }
    }

    private func hop(then done: @escaping () -> Void) {
        guard !hovering, !screensAsleep else { return done() }   // hold still under the pointer or in the dark
        let bounce = reduceMotion ? MotionScript.reducedHop : MotionScript.hopBounce
        stopWaving()
        run(MotionScript.bounce(at: landing, heights: bounce.heights, duration: bounce.duration)) { [weak self] in
            self?.startWaving()
            done()
        }
    }

    private func returnToMenuBar(then done: @escaping () -> Void) {
        landed = false
        stopWaving()
        stopHoverTracking()
        hovering = false
        panel.ignoresMouseEvents = true
        bubble.isHidden = true
        let finish: () -> Void = { [weak self] in
            guard let self else { return }
            self.panel.orderOut(nil)
            self.model?.setStatusItemHidden(false)
            self.isOut = false
            self.lines = []
            done()
        }
        if reduceMotion {
            fade(to: 0, then: finish)
        } else {
            setSprite(frame: "idle", position: landing, scale: MotionScript.scaled(1))
            run(MotionScript.leapBack(from: landing, to: start), then: finish)
        }
    }

    // MARK: layout

    private var reduceMotion: Bool { NSWorkspace.shared.accessibilityDisplayShouldReduceMotion }

    /// Picks the screen under the mouse and lays the panel out over the menu-bar spot, the landing
    /// area and room for the tallest bubble (OverlayGeometry).
    /// False when no screen is attached (lid closed with a keep-awake tool): Clawd then stays in the menu bar.
    @discardableResult
    private func layoutForCurrentScreen() -> Bool {
        let mouse = NSEvent.mouseLocation
        guard let screen = NSScreen.screens.first(where: { NSMouseInRect(mouse, $0.frame, false) }) ?? NSScreen.main ?? NSScreen.screens.first
        else { return false }
        var anchor: NSRect?
        if let statusItem = model?.statusItemAnchor, statusItem.screen.frame == screen.frame { anchor = statusItem.rect }
        let layout = OverlayGeometry.compute(screenFrame: screen.frame, visibleFrame: screen.visibleFrame,
                                             statusBarThickness: NSStatusBar.system.thickness, anchor: anchor)
        panel.setFrame(layout.panel, display: false)
        root.frame = NSRect(origin: .zero, size: layout.panel.size)
        start = layout.start
        landing = layout.landing
        // Taller than the sprite so Clawd can be caught (and calmed) at the top of a bounce too.
        let sprite = layout.spriteRect
        root.spriteHitRect = NSRect(x: sprite.minX - 6, y: sprite.minY - 2, width: sprite.width + 12,
                                    height: sprite.height + MotionScript.landingBounce.heights.max()! + 4)
        geometry = layout
        return true
    }

    private func showBubble() {
        guard let model, let geometry else { return }
        bubble.show(lines: lines, overflow: overflow) { model.displayName(for: $0) }
        bubble.setFrameOrigin(geometry.bubbleOrigin(size: bubble.frame.size))
        bubble.isHidden = false
    }

    // MARK: animation helpers

    private func setSprite(frame name: String, position: CGPoint, scale: CGSize) {
        CATransaction.begin()
        CATransaction.setDisableActions(true)
        sprite.removeAllAnimations()
        sprite.contents = frames[name]
        sprite.position = position
        sprite.transform = CATransform3DMakeScale(scale.width, scale.height, 1)
        CATransaction.commit()
    }

    private func run(_ phase: MotionPhase, then completion: @escaping () -> Void) {
        CATransaction.begin()
        CATransaction.setCompletionBlock { MainActor.assumeIsolated { completion() } }
        let keyTimes = phase.keyTimes.map { NSNumber(value: $0) }
        let position = CAKeyframeAnimation(keyPath: "position")
        position.values = phase.positions.map { NSValue(point: $0) }
        let transform = CAKeyframeAnimation(keyPath: "transform")
        transform.values = phase.scales.map { NSValue(caTransform3D: CATransform3DMakeScale($0.width, $0.height, 1)) }
        for animation in [position, transform] {
            animation.keyTimes = keyTimes
            animation.timingFunctions = phase.timing
            animation.duration = phase.duration
        }
        CATransaction.setDisableActions(true)
        sprite.position = phase.finalPosition
        sprite.transform = CATransform3DMakeScale(phase.finalScale.width, phase.finalScale.height, 1)
        sprite.add(position, forKey: "position")
        sprite.add(transform, forKey: "transform")
        CATransaction.commit()
    }

    private func fade(to opacity: Float, then completion: @escaping () -> Void) {
        CATransaction.begin()
        CATransaction.setCompletionBlock { MainActor.assumeIsolated { completion() } }
        let animation = CABasicAnimation(keyPath: "opacity")
        animation.fromValue = sprite.opacity
        animation.toValue = opacity
        animation.duration = 0.25
        CATransaction.setDisableActions(true)
        sprite.opacity = opacity
        sprite.add(animation, forKey: "opacity")
        CATransaction.commit()
    }

    private func startWaving() {
        stopWaving()
        guard !hovering, !screensAsleep else { return }
        let timer = Timer(timeInterval: MotionScript.waveInterval, repeats: true) { [weak self] _ in
            MainActor.assumeIsolated {
                guard let self else { return }
                self.wavePhase.toggle()
                CATransaction.begin()
                CATransaction.setDisableActions(true)
                self.sprite.contents = self.frames[self.wavePhase ? "typeB" : "typeA"]
                CATransaction.commit()
            }
        }
        timer.tolerance = MotionScript.waveInterval / 4
        RunLoop.main.add(timer, forMode: .common)
        waveTimer = timer
    }

    private func stopWaving() {
        waveTimer?.invalidate()
        waveTimer = nil
        CATransaction.begin()
        CATransaction.setDisableActions(true)
        sprite.contents = frames["idle"]
        CATransaction.commit()
    }

    /// Clicks pass through everywhere except Clawd and the bubble: the panel accepts mouse events only
    /// while the pointer is over one of them. Driven by mouse-moved events (no permission needed),
    /// so nothing runs while the pointer is still.
    private func startHoverTracking() {
        stopHoverTracking()
        let mask: NSEvent.EventTypeMask = [.mouseMoved, .leftMouseDragged]
        if let global = NSEvent.addGlobalMonitorForEvents(matching: mask, handler: { [weak self] _ in
            MainActor.assumeIsolated { self?.evaluateHover() }
        }) { hoverMonitors.append(global) }
        if let local = NSEvent.addLocalMonitorForEvents(matching: mask, handler: { [weak self] event in
            MainActor.assumeIsolated { self?.evaluateHover() }
            return event
        }) { hoverMonitors.append(local) }
        evaluateHover()
    }

    private func evaluateHover() {
        guard isOut else { return }
        let local = NSPoint(x: NSEvent.mouseLocation.x - panel.frame.minX, y: NSEvent.mouseLocation.y - panel.frame.minY)
        let over = root.spriteHitRect.contains(local) || (!bubble.isHidden && bubble.frame.contains(local))
        if panel.ignoresMouseEvents == over { panel.ignoresMouseEvents = !over }
        if over != hovering {
            hovering = over
            if over { settle() } else if landed { startWaving() }
        }
    }

    /// Eases Clawd from wherever it is mid-bounce back to its resting spot instead of freezing it.
    /// Removing the running bounce also fires that bounce's completion, so the command queue moves on.
    private func settle() {
        stopWaving()
        guard sprite.animation(forKey: "position") != nil || sprite.animation(forKey: "transform") != nil,
              let current = sprite.presentation()
        else { return }
        let fromPosition = current.position
        let fromTransform = current.transform
        CATransaction.begin()
        CATransaction.setDisableActions(true)
        sprite.removeAnimation(forKey: "position")
        sprite.removeAnimation(forKey: "transform")
        sprite.position = landing
        sprite.transform = CATransform3DIdentity
        let position = CABasicAnimation(keyPath: "position")
        position.fromValue = NSValue(point: fromPosition)
        position.toValue = NSValue(point: landing)
        let transform = CABasicAnimation(keyPath: "transform")
        transform.fromValue = NSValue(caTransform3D: fromTransform)
        transform.toValue = NSValue(caTransform3D: CATransform3DIdentity)
        for animation in [position, transform] {
            animation.duration = MotionScript.settleDuration
            animation.timingFunction = CAMediaTimingFunction(name: .easeOut)
        }
        sprite.add(position, forKey: "settle.position")
        sprite.add(transform, forKey: "settle.transform")
        CATransaction.commit()
    }

    private func stopHoverTracking() {
        hoverMonitors.forEach(NSEvent.removeMonitor)
        hoverMonitors = []
    }

    private func play(_ kind: AlertKind?) {
        guard let kind, let model else { return }
        sounds.play(kind, soundID: model.preferences.soundID, volume: model.preferences.volume)
    }
}
