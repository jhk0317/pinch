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
/// shows the bubble, rebounces, and leaps back (spec §5.2, B-2 mockup), with the moods of spec §5.9:
/// cheering or tapping while it bounces, blinking, tapping or dozing while it rests, waving at the
/// pointer, bowing when clicked, dancing when everything is done, and a hat at night or in December.
@MainActor
final class OverlayController: Presenter {
    var onSelect: ((String) -> Void)?
    /// The tool whose character this is; each has its own controller, and the desk shares one bubble.
    let agent: Agent
    private let look: CharacterLook
    private weak var desk: BubbleDesk?

    private weak var model: AppModel?
    private let panel: OverlayPanel
    private let root = OverlayRootView()
    private let sprite = CALayer()
    private let bubble = BubbleView(frame: .zero)
    private let sounds: SoundPlayer
    private let skin: Skin
    private var frames: [String: CGImage] = [:]
    private lazy var sequencer = FrameSequencer.on(sprite) { [weak self] in self?.stageImage($0) }

    /// Commands from the app, plus the timed follow-ups of a usage notice (spec §5.11).
    private enum Step: Sendable {
        case command(PresentationCommand)
        case noticeHop(Int)
        case noticeEnd(Int, clicked: Bool)
    }

    private var queue: [Step] = []
    /// Usage notices in the bubble's top rows: they hop a few times and leave on their own.
    private var notice: (id: Int, value: [UsageNotice])?
    private var noticeSerial = 0
    private var noticeTimers: [Timer] = []
    static let noticeHops: [TimeInterval] = [3, 6]
    static let noticeStay: TimeInterval = 10
    private var busy = false
    private(set) var isOut = false
    private var landed = false
    /// The pointer is over Clawd or the bubble: Clawd holds still so it is easy to click.
    private var hovering = false
    private var start = CGPoint.zero      // panel-local sprite bottom-centre in the menu bar
    private var landing = CGPoint.zero    // panel-local sprite bottom-centre on screen
    private(set) var geometry: OverlayGeometry?
    private(set) var lines: [AttentionLine] = []
    private(set) var overflow = 0
    /// Landed and not leaving yet: its rows belong in the bubble.
    private(set) var wantsBubble = false
    private var hoverMonitors: [Any] = []
    private var screensAsleep = false
    /// Set by the app from the alert lines (ClawdMood.resting).
    private var restingMood: RestingMood = .content
    /// Which way Clawd looks while the pointer is over it.
    private var gaze: Gaze?
    /// Clawd or its bubble was clicked: the next acknowledgement gets a bow (or a dance).
    private var clickedAt: Date?
    /// A bow or dance is playing; resting waits for it.
    private var performing = false

    init(model: AppModel, agent: Agent, skin: Skin, sounds: SoundPlayer, desk: BubbleDesk) {
        self.model = model
        self.agent = agent
        look = CharacterLook(agent)
        self.skin = skin
        self.sounds = sounds
        self.desk = desk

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
        // The layer holds the whole stage (room for "?", Zzz and hats); its anchor is the body's
        // bottom centre, so every position in OverlayGeometry still means "where Clawd stands".
        let pixel = look.landedSize.width / CGFloat(max(1, skin.width))
        let origin = skin.bodyOrigin
        sprite.bounds = CGRect(x: 0, y: 0, width: CGFloat(skin.stageWidth) * pixel, height: CGFloat(skin.stageHeight) * pixel)
        sprite.anchorPoint = CGPoint(x: (CGFloat(origin.x) + CGFloat(skin.width) / 2) / CGFloat(max(1, skin.stageWidth)),
                                     y: CGFloat(skin.stageHeight - origin.y - skin.height) / CGFloat(max(1, skin.stageHeight)))
        sprite.magnificationFilter = .nearest
        sprite.contentsGravity = .resize
        sprite.contents = stageImage("idle")
        root.layer?.addSublayer(sprite)
        bubble.isHidden = true
        root.addSubview(bubble)

        bubble.onSelect = { [weak self] id in
            self?.desk?.clicked(id)
            self?.onSelect?(id)
        }
        bubble.onNotice = { [weak self] in self?.desk?.dismissNotices() }
        root.onSpriteClick = { [weak self] in
            guard let self else { return }
            guard let newest = self.lines.last else { return self.dismissNotice() }
            self.clickedAt = Date()
            self.onSelect?(newest.sessionID)
        }
    }

    /// One of its rows was clicked, in whichever panel the bubble hangs.
    func noteClick() { clickedAt = Date() }

    /// The notice rows for the bubble.
    var noticeValues: [UsageNotice] { notice?.value ?? [] }

    // MARK: frames and moods

    private func stageImage(_ name: String) -> CGImage? {
        if let image = frames[name] { return image }
        let image = SpriteRenderer.cgImage(skin: skin, stageFrame: name)
        frames[name] = image
        return image
    }

    /// The motion in tonight's (or December's) hat, when the skin has one for every frame of it.
    private func dressed(_ motion: FrameMotion) -> FrameMotion {
        motion.wearing(ClawdMood.hat(at: Date())) { [skin] in skin.hasStageFrame($0) }
    }

    private func frameName(_ base: String) -> String {
        dressed(FrameMotion(steps: [MotionStep(base, 1)], loops: false)).steps[0].frame
    }

    /// Done alerts cheer on every bounce; a waiting one taps its feet under a "?". A usage notice on
    /// its own startles ("!"), or cheers when a limit has reset.
    private func alertMotion(bounces: Int, duration: CFTimeInterval) -> FrameMotion {
        if lines.isEmpty, let notice {
            if notice.value.allSatisfy({ $0.event == .limitBack }) { return ClawdMotions.cheer(bounces: bounces, duration: duration) }
            return FrameMotion(steps: [MotionStep("startled", duration), MotionStep("idle", 0.3)], loops: false)
        }
        return lines.contains { $0.kind == .waiting } ? ClawdMotions.wait : ClawdMotions.cheer(bounces: bounces, duration: duration)
    }

    /// Between bounces: blinking, tapping or dozing, or waving while the pointer is over Clawd.
    private func rest() {
        guard isOut, landed, !performing, !screensAsleep else { return }
        if let gaze { return sequencer.play(dressed(ClawdMotions.wave(gaze))) }
        sequencer.play(dressed(ClawdMotions.resting(restingMood)))
    }

    /// From the app's tick: changes only restart the resting motion when the mood really changed.
    func setRestingMood(_ mood: RestingMood) {
        guard mood != restingMood else { return }
        restingMood = mood
        if !busy { rest() }
    }

    /// A click within the last two seconds counts for the acknowledgement it caused.
    private func takeClick() -> Bool {
        defer { clickedAt = nil }
        guard let clickedAt else { return false }
        return Date().timeIntervalSince(clickedAt) < 2
    }

    // MARK: Presenter

    func perform(_ commands: [PresentationCommand]) {
        queue += commands.map(Step.command)
        // A new alert does not wait out a bow or a dance: the flourish ends here and the queue moves on.
        if performing, commands.contains(where: \.isNewAlert) { sequencer.finish() }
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
        case let .command(command):
            execute(command, then: done)
        case let .noticeHop(id):
            guard notice?.id == id, isOut, lines.isEmpty else { return done() }
            hop(then: done)
        case let .noticeEnd(id, clicked):
            endNotice(id: id, clicked: clicked, then: done)
        }
    }

    private func execute(_ command: PresentationCommand, then done: @escaping () -> Void) {
        switch command {
        case let .jumpOut(lines, overflow, sound):
            if isOut { update(lines: lines, overflow: overflow, hop: true, sound: sound, then: done) }
            else { jumpOut(lines: lines, overflow: overflow, sound: sound, then: done) }
        case let .update(lines, overflow, hop, sound):
            update(lines: lines, overflow: overflow, hop: hop, sound: sound, then: done)
        case let .rebounce(sound):
            guard isOut else { return done() }
            play(sound)
            hop(then: done)
        case let .returnToMenuBar(reason):
            guard isOut else { return done() }
            // A usage notice still showing keeps Clawd out until it ends on its own, unless jumps are
            // being held back (snooze, screen sharing): then it ends now.
            if let notice, reason == .heldBack {
                return endNotice(id: notice.id, clicked: false, then: done)
            }
            if notice != nil {
                lines = []
                overflow = 0
                showBubble()
                return done()
            }
            returnToMenuBar(reason: reason, then: done)
        case let .sound(kind):
            play(kind)
            done()
        case let .notice(notices, sound):
            show(notices, sound: sound, then: done)
        }
    }

    // MARK: usage notices (spec §5.11)

    /// Jumps out (or, when already out, adds the row and hops once) with the sound. On its own it
    /// hops again at 3 and 6 seconds; after 10 it leaves, or only its row goes when sessions still wait.
    private func show(_ value: [UsageNotice], sound: AlertKind?, then done: @escaping () -> Void) {
        noticeTimers.forEach { $0.invalidate() }
        noticeTimers = []
        noticeSerial += 1
        let id = noticeSerial
        notice = (id, value)
        if !isOut || lines.isEmpty {
            for delay in Self.noticeHops { schedule(.noticeHop(id), after: delay) }
        }
        schedule(.noticeEnd(id, clicked: false), after: Self.noticeStay)
        if isOut {
            update(lines: lines, overflow: overflow, hop: true, sound: sound, then: done)
        } else {
            jumpOut(lines: [], overflow: 0, sound: sound, then: done)
        }
    }

    /// Clicking Clawd or the notice: a bow, then back (or just the row goes when sessions wait).
    func dismissNotice() {
        guard let notice else { return }
        queue.append(.noticeEnd(notice.id, clicked: true))
        runNext()
    }

    private func endNotice(id: Int, clicked: Bool, then done: @escaping () -> Void) {
        guard notice?.id == id else { return done() }
        noticeTimers.forEach { $0.invalidate() }
        noticeTimers = []
        notice = nil
        guard isOut else { return done() }
        guard lines.isEmpty else {
            showBubble()
            return done()
        }
        leaveScreen()
        guard clicked, landed, !screensAsleep else { return leapBack(then: done) }
        settle()
        perform(.bow) { [weak self] in self?.leapBack(then: done) }
    }

    private func schedule(_ step: Step, after delay: TimeInterval) {
        let timer = Timer(timeInterval: delay, repeats: false) { [weak self] _ in
            MainActor.assumeIsolated {
                self?.queue.append(step)
                self?.runNext()
            }
        }
        RunLoop.main.add(timer, forMode: .common)
        noticeTimers.append(timer)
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
        performing = false
        gaze = nil
        panel.ignoresMouseEvents = true
        sequencer.stop()
        hideBubble()
        setSprite(frame: frameName("idle"), position: start, scale: MotionScript.scaled(look.menuScale))
        sprite.opacity = 1
        panel.orderFrontRegardless()
        model?.setStatusItemHidden(true, for: agent)
        play(sound)

        if reduceMotion {
            setSprite(frame: frameName("idle"), position: landing, scale: MotionScript.scaled(1))
            sprite.opacity = 0
            fade(to: 1) { [weak self] in self?.land(then: done) }
            return
        }
        run(MotionScript.crouch(at: start, menuScale: look.menuScale)) { [weak self] in
            guard let self else { return }
            self.run(MotionScript.leap(from: self.start, to: self.landing, menuScale: self.look.menuScale)) { [weak self] in self?.land(then: done) }
        }
    }

    private func land(then done: @escaping () -> Void) {
        showBubble()
        startHoverTracking()   // from the landing on, so the first bounces can already be calmed by hovering
        let finish: () -> Void = { [weak self] in
            guard let self else { return }
            self.landed = true
            self.rest()
            done()
        }
        if hovering { return finish() }
        let bounce = reduceMotion ? MotionScript.reducedHop : MotionScript.landingBounce
        sequencer.play(dressed(alertMotion(bounces: bounce.heights.count, duration: bounce.duration)))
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
        } else if takeClick(), landed {
            // Clicked, and other sessions still need you: a thank-you bow, then back to resting.
            perform(.bow) { [weak self] in
                self?.rest()
                done()
            }
        } else {
            rest()
            done()
        }
    }

    /// In the dark nothing animates: a bow or dance in progress finishes at once (so the queue and
    /// the menu-bar Clawd are never left waiting on it), and motions started meanwhile hold one frame.
    func setScreensAsleep(_ asleep: Bool) {
        screensAsleep = asleep
        sequencer.isDark = asleep
        if !asleep { rest() }
    }

    private func hop(then done: @escaping () -> Void) {
        guard !hovering, !screensAsleep, !performing else { return done() }   // hold still under the pointer or in the dark
        let bounce = reduceMotion ? MotionScript.reducedHop : MotionScript.hopBounce
        var motion = alertMotion(bounces: bounce.heights.count, duration: bounce.duration)
        if restingMood == .dozing {
            // Woken with a start for the first bounce, then the usual cheer or tapping.
            let first = bounce.duration / Double(bounce.heights.count)
            let rest = alertMotion(bounces: max(1, bounce.heights.count - 1), duration: bounce.duration - first)
            motion = FrameMotion(steps: [MotionStep("startled", first)] + rest.steps, loops: false)
        }
        sequencer.play(dressed(motion))
        run(MotionScript.bounce(at: landing, heights: bounce.heights, duration: bounce.duration)) { [weak self] in
            self?.rest()
            done()
        }
    }

    // MARK: bow and dance

    private enum Performance { case bow, dance }

    /// Plays a bow or a dance in place (frames, plus a tilt or a wiggle unless Reduce Motion is on).
    private func perform(_ performance: Performance, then done: @escaping () -> Void) {
        performing = true
        let frames = performance == .bow ? ClawdMotions.bow : ClawdMotions.dance
        if !reduceMotion {
            let tilt = performance == .bow ? MotionScript.bowTilt() : MotionScript.danceWiggle(steps: 8, stepDuration: 0.33)
            sprite.add(tilt, forKey: "performance")
        }
        sequencer.play(dressed(frames)) { [weak self] in
            self?.performing = false
            self?.sprite.removeAnimation(forKey: "performance")   // already over unless cut short
            done()
        }
    }

    private func returnToMenuBar(reason: ReturnReason, then done: @escaping () -> Void) {
        let farewell = ClawdMood.farewell(reason: reason, clicked: takeClick(),
                                          anyoneWorking: model?.isAnySessionWorking ?? true)
        leaveScreen()
        guard landed, !screensAsleep, farewell != .leap else { return leapBack(then: done) }
        settle()
        perform(farewell == .dance ? .dance : .bow) { [weak self] in self?.leapBack(then: done) }
    }

    /// Stops listening to the pointer and hides the bubble before Clawd goes back.
    private func leaveScreen() {
        stopHoverTracking()
        hovering = false
        gaze = nil
        panel.ignoresMouseEvents = true
        hideBubble()
    }

    private func leapBack(then done: @escaping () -> Void) {
        landed = false
        performing = false
        sequencer.stop()
        let finish: () -> Void = { [weak self] in
            guard let self else { return }
            self.panel.orderOut(nil)
            self.model?.setStatusItemHidden(false, for: self.agent)
            self.isOut = false
            self.lines = []
            self.notice = nil
            self.noticeTimers.forEach { $0.invalidate() }
            self.noticeTimers = []
            done()
        }
        if reduceMotion {
            fade(to: 0, then: finish)
        } else {
            setSprite(frame: frameName("idle"), position: landing, scale: MotionScript.scaled(1))
            run(MotionScript.leapBack(from: landing, to: start, menuScale: look.menuScale), then: finish)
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
        if let statusItem = model?.statusItemAnchor(for: agent), statusItem.screen.frame == screen.frame { anchor = statusItem.rect }
        var lead = anchor
        if let first = model?.statusItemAnchor(for: .claude), first.screen.frame == screen.frame { lead = first.rect }
        // The other character is out already: stand beside it, though the menu-bar item has moved since (its badge).
        if let spot = desk?.sharedSpot(for: self, on: screen) { lead = spot }
        let paired = (model?.preferences.agents.count ?? 1) > 1
        let layout = OverlayGeometry.compute(screenFrame: screen.frame, visibleFrame: screen.visibleFrame,
                                             statusBarThickness: NSStatusBar.system.thickness, anchor: anchor,
                                             size: look.landedSize, paired: paired ? agent : nil, lead: lead)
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

    /// The names changed while the bubble shows (the name length in Settings, or a session's new title).
    func refreshBubble() {
        guard isOut, wantsBubble else { return }
        showBubble()
    }

    private func showBubble() {
        wantsBubble = true
        desk?.refresh()
    }

    private func hideBubble() {
        wantsBubble = false
        bubble.isHidden = true
        desk?.refresh()
    }

    /// Called by the desk: this panel carries the bubble, beside `characters`.
    func hangBubble(lines: [AttentionLine], overflow: Int, notices: [(text: String, good: Bool)], beside characters: CGRect) {
        guard let model, let geometry else { return }
        bubble.show(lines: lines, overflow: overflow, notices: notices, maxWidth: geometry.maxBubbleWidth(beside: characters)) {
            model.displayName(for: $0)
        }
        bubble.setFrameOrigin(geometry.bubbleOrigin(size: bubble.frame.size, beside: characters))
        bubble.isHidden = false
    }

    /// Called by the desk: the other character's panel carries it.
    func takeDownBubble() { bubble.isHidden = true }

    // MARK: animation helpers

    private func setSprite(frame name: String, position: CGPoint, scale: CGSize) {
        CATransaction.begin()
        CATransaction.setDisableActions(true)
        sprite.removeAllAnimations()
        sequencer.stop()
        sprite.contents = stageImage(name)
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
            if over { settle() }
        }
        // Look toward the pointer and wave while it is over Clawd; go back to resting when it leaves.
        // The gaze is tracked even mid-landing or mid-bow, so the wave starts as soon as Clawd rests.
        let newGaze: Gaze? = over ? ClawdMood.gaze(pointerX: Double(local.x), spriteMidX: Double(landing.x)) : nil
        if newGaze != gaze {
            gaze = newGaze
            rest()
        }
    }

    /// Eases Clawd from wherever it is mid-bounce back to its resting spot instead of freezing it.
    /// Removing the running bounce also fires that bounce's completion, so the command queue moves on.
    private func settle() {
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
