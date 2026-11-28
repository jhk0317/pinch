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
    private var start = CGPoint.zero      // panel-local sprite bottom-centre in the menu bar
    private var landing = CGPoint.zero    // panel-local sprite bottom-centre on screen
    private var lines: [AttentionLine] = []
    private var overflow = 0
    private var waveTimer: Timer?
    private var hoverTimer: Timer?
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
        case .rebounce:
            guard isOut else { return done() }
            hop(then: done)
        case .returnToMenuBar:
            guard isOut else { return done() }
            returnToMenuBar(then: done)
        }
    }

    // MARK: commands

    private func jumpOut(lines: [AttentionLine], overflow: Int, sound: AlertKind?, then done: @escaping () -> Void) {
        self.lines = lines
        self.overflow = overflow
        layoutForCurrentScreen()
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
        let bounce = reduceMotion ? MotionScript.reducedHop : MotionScript.landingBounce
        run(MotionScript.bounce(at: landing, heights: bounce.heights, duration: bounce.duration)) { [weak self] in
            guard let self else { return }
            self.landed = true
            debugLog.debug("overlay landed sprite.position=\(NSStringFromPoint(self.sprite.position), privacy: .public) presentation=\(NSStringFromPoint(self.sprite.presentation()?.position ?? .zero), privacy: .public) panel=\(NSStringFromRect(self.panel.frame), privacy: .public) root=\(NSStringFromRect(self.root.frame), privacy: .public) flipped=\(self.root.layer?.isGeometryFlipped ?? false, privacy: .public) bubble=\(NSStringFromRect(self.bubble.frame), privacy: .public) hidden=\(self.bubble.isHidden, privacy: .public) visible=\(self.panel.isVisible, privacy: .public) activeSpace=\(self.panel.isOnActiveSpace, privacy: .public) occl=\(self.panel.occlusionState.rawValue, privacy: .public) num=\(self.panel.windowNumber, privacy: .public)")
            self.startWaving()
            self.startHoverTracking()
            done()
        }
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

    private func hop(then done: @escaping () -> Void) {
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

    /// Picks the screen under the mouse, sizes the panel to cover the menu-bar spot and the landing area.
    private func layoutForCurrentScreen() {
        let mouse = NSEvent.mouseLocation
        let screen = NSScreen.screens.first { NSMouseInRect(mouse, $0.frame, false) } ?? NSScreen.main ?? NSScreen.screens[0]
        let half = MotionScript.spriteHalfHeightInMenu
        var startOnScreen = CGPoint(x: screen.frame.maxX - 120, y: screen.frame.maxY - 12 - half)
        if let anchor = model?.statusItemAnchor, anchor.screen.frame == screen.frame {
            startOnScreen = CGPoint(x: anchor.rect.midX, y: anchor.rect.midY - half)
        }
        let barHeight = max(NSStatusBar.system.thickness, screen.frame.maxY - screen.visibleFrame.maxY)
        let landingOnScreen = CGPoint(x: startOnScreen.x + MotionScript.landingOffset.x,
                                      y: screen.frame.maxY - barHeight + MotionScript.landingOffset.y)
        let minX = max(screen.frame.minX, landingOnScreen.x - 520)
        let maxX = min(screen.frame.maxX, startOnScreen.x + 80)
        let minY = landingOnScreen.y - 16
        let frame = NSRect(x: minX, y: minY, width: maxX - minX, height: screen.frame.maxY - minY)
        panel.setFrame(frame, display: false)
        root.frame = NSRect(origin: .zero, size: frame.size)
        start = CGPoint(x: startOnScreen.x - frame.minX, y: startOnScreen.y - frame.minY)
        landing = CGPoint(x: landingOnScreen.x - frame.minX, y: landingOnScreen.y - frame.minY)
        debugLog.debug("overlay layout screen=\(NSStringFromRect(screen.frame), privacy: .public) visible=\(NSStringFromRect(screen.visibleFrame), privacy: .public) panel=\(NSStringFromRect(frame), privacy: .public) actualPanel=\(NSStringFromRect(self.panel.frame), privacy: .public) start=\(NSStringFromPoint(self.start), privacy: .public) landing=\(NSStringFromPoint(self.landing), privacy: .public)")
        let size = MotionScript.landedSize
        root.spriteHitRect = NSRect(x: landing.x - size.width / 2, y: landing.y, width: size.width, height: size.height)
    }

    private func showBubble() {
        guard let model else { return }
        bubble.show(lines: lines, overflow: overflow) { model.displayName(for: $0) }
        let clawd = root.spriteHitRect
        var x = clawd.minX - 10 - bubble.frame.width
        if x < 4 { x = clawd.maxX + 10 }
        bubble.setFrameOrigin(NSPoint(x: x, y: clawd.maxY - bubble.frame.height + 6))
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

    /// Clicks pass through everywhere except Clawd and the bubble: the panel accepts mouse events
    /// only while the pointer is over one of them.
    private func startHoverTracking() {
        stopHoverTracking()
        let timer = Timer(timeInterval: 1.0 / 30, repeats: true) { [weak self] _ in
            MainActor.assumeIsolated {
                guard let self, self.landed else { return }
                let local = NSPoint(x: NSEvent.mouseLocation.x - self.panel.frame.minX,
                                    y: NSEvent.mouseLocation.y - self.panel.frame.minY)
                let over = self.root.spriteHitRect.contains(local) || (!self.bubble.isHidden && self.bubble.frame.contains(local))
                if self.panel.ignoresMouseEvents == over { self.panel.ignoresMouseEvents = !over }
            }
        }
        RunLoop.main.add(timer, forMode: .common)
        hoverTimer = timer
    }

    private func stopHoverTracking() {
        hoverTimer?.invalidate()
        hoverTimer = nil
    }

    private func play(_ kind: AlertKind?) {
        guard let kind, let model else { return }
        sounds.play(kind, soundID: model.preferences.soundID, volume: model.preferences.volume)
    }
}
