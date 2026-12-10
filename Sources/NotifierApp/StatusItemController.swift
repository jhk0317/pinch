import AppKit
import NotifierCore

/// The menu-bar Clawd (spec §5.5, §5.9): blinks and glances when idle, types while any session
/// works, sleeps during a jump snooze, looks worried with a red "!" when the hooks are broken, and
/// shows a red count badge for unacknowledged sessions.
@MainActor
final class StatusItemController: NSObject, NSMenuDelegate {
    static let spriteSize = NSSize(width: 24, height: 15)

    private let item = NSStatusBar.system.statusItem(withLength: NSStatusItem.variableLength)
    private var working = false
    private var badge = 0
    private var sleeping = false
    private var warning = false
    private var hidden = false
    private var screensAsleep = false
    /// Usage beside Clawd (spec §5.11): "42%", or "W 85%" for the week, colored by level.
    private var usage: [UsageMenuBarItem] = []
    /// What the sequencer is playing, so an unchanged state never restarts it.
    private var playing: String?
    private lazy var sequencer = FrameSequencer.on(spriteLayer) { [weak self] in self?.spriteFrames[$0] }
    /// Composed menu-bar images, drawn once per (frame, badge, hidden) and reused: redrawing at the
    /// typing rate was the app's largest steady cost.
    private var imageCache: [String: NSImage] = [:]
    /// The animated sprite lives on a layer over the button: swapping a layer's contents is cheap,
    /// while replacing the button image makes the system re-render the whole status item.
    private let spriteLayer = CALayer()
    private var spriteFrames: [String: CGImage] = [:]

    /// Fills the menu each time it opens.
    var populateMenu: ((NSMenu) -> Void)?
    /// The menu closed: anything moving inside it stops.
    var menuClosed: (() -> Void)?

    init(skin: Skin) {
        super.init()
        for name in skin.frames.keys { spriteFrames[name] = SpriteRenderer.cgImage(skin: skin, frame: name) }
        let menu = NSMenu()
        menu.delegate = self
        item.menu = menu
        item.button?.imagePosition = .imageOnly
        if let button = item.button {
            button.wantsLayer = true
            spriteLayer.magnificationFilter = .nearest
            spriteLayer.contentsGravity = .resize
            spriteLayer.actions = ["contents": NSNull(), "position": NSNull(), "bounds": NSNull(), "hidden": NSNull()]
            button.layer?.addSublayer(spriteLayer)
        }
        redraw()
    }

    func update(working: Bool, badge: Int, sleeping: Bool, warning: Bool) {
        guard working != self.working || badge != self.badge || sleeping != self.sleeping || warning != self.warning else { return }
        let newlyBroken = warning && !self.warning
        self.working = working
        self.badge = badge
        self.sleeping = sleeping
        self.warning = warning
        redraw()
        if newlyBroken { shake() }
    }

    /// The figures beside Clawd (UsageDisplay.menuBarItems); none leaves Clawd alone.
    func setUsage(_ usage: [UsageMenuBarItem]) {
        let same = usage.count == self.usage.count
            && zip(usage, self.usage).allSatisfy { $0.weekly == $1.weekly && $0.percent == $1.percent && $0.pace == $1.pace }
        guard !same else { return }
        self.usage = usage
        redraw()
    }

    /// The usage text beside Clawd; while Clawd is out it turns clear instead of going away, so the
    /// item keeps its width and its neighbours don't shift with every jump.
    private func updateTitle() {
        guard let button = item.button else { return }
        guard !usage.isEmpty else {
            if button.imagePosition != .imageOnly {
                button.attributedTitle = NSAttributedString()
                button.imagePosition = .imageOnly
            }
            return
        }
        let font = NSFont.monospacedDigitSystemFont(ofSize: 12.5, weight: .semibold)
        let title = NSMutableAttributedString()
        for (index, figure) in usage.enumerated() {
            // Both figures: "45% · 주 85%", each in its pace's color, the dot in the secondary color.
            if index > 0 {
                title.append(NSAttributedString(string: " · ", attributes: [
                    .font: font, .foregroundColor: hidden ? NSColor.clear : NSColor.secondaryLabelColor,
                ]))
            }
            let text = figure.weekly ? L10n.f("usage.menuBar.weekly", figure.percent) : L10n.f("usage.menuBar.session", figure.percent)
            title.append(NSAttributedString(string: text, attributes: [
                .font: font, .foregroundColor: hidden ? NSColor.clear : UsageMenuView.textNSColor(figure.pace),
            ]))
        }
        button.attributedTitle = title
        button.imagePosition = .imageLeft
    }

    /// The usage beside Clawd in words, for VoiceOver (the button's label would hide its title).
    var usageDescription: String? {
        guard !usage.isEmpty else { return nil }
        return usage.map { figure in
            let amount = figure.weekly ? L10n.f("a11y.usageWeekly", figure.percent) : L10n.f("a11y.usageSession", figure.percent)
            return amount + ", " + L10n.t(UsageMenuView.key(figure.pace))
        }.joined(separator: ", ")
    }

    func setAccessibilityLabel(_ label: String) {
        guard item.button?.accessibilityLabel() != label else { return }
        item.button?.setAccessibilityLabel(label)
        item.button?.toolTip = label
    }

    func setScreensAsleep(_ asleep: Bool) {
        screensAsleep = asleep
        redraw()
    }

    /// Broken hooks first (a silent failure is the worst case), then snooze, work, and idle.
    private var sprite: (name: String, motion: FrameMotion?) {
        if warning { return ("worried", nil) }
        if sleeping { return ("sleep", nil) }
        if working { return ("typing", ClawdMotions.typing) }
        return ("idle", ClawdMotions.menuIdle)
    }

    /// Plays the state's motion, or holds its still frame; nothing runs while hidden or in the dark.
    private func updateSprite() {
        let (name, motion) = sprite
        guard let motion, !hidden, !screensAsleep else {
            if playing != nil || sequencer.isPlaying { sequencer.stop() }
            playing = nil
            sequencer.hold(motion == nil ? name : "idle")
            return
        }
        guard playing != name || !sequencer.isPlaying else { return }
        playing = name
        sequencer.play(motion)
    }

    /// A short shiver when the hooks first break, so the change is noticed.
    private func shake() {
        guard !NSWorkspace.shared.accessibilityDisplayShouldReduceMotion else { return }
        let animation = CAKeyframeAnimation(keyPath: "position.x")
        animation.values = [0, 2, -2, 2, -2, 1.5, -1.5, 1, 0]
        animation.isAdditive = true
        animation.duration = 0.9
        spriteLayer.add(animation, forKey: "shake")
    }

    /// While Clawd is out on the screen the menu-bar spot is left empty, so it looks like it left.
    func setHiddenForJump(_ hidden: Bool) {
        self.hidden = hidden
        redraw()
    }

    /// Clawd's spot in the status item, in screen coordinates, and its screen. Only Clawd's slot, not the usage
    /// beside it, so the jump starts where Clawd sits.
    var anchor: (rect: NSRect, screen: NSScreen)? {
        guard let button = item.button, let window = button.window, let screen = window.screen else { return nil }
        let imageRect = button.cell?.imageRect(forBounds: button.bounds) ?? button.bounds
        let slot = OverlayGeometry.clawdSlot(inButton: button.bounds, imageRect: imageRect, spriteWidth: Self.spriteSize.width)
        return (window.convertToScreen(button.convert(slot, to: nil)), screen)
    }

    func menuNeedsUpdate(_ menu: NSMenu) {
        menu.removeAllItems()
        populateMenu?(menu)
    }

    func menuDidClose(_ menu: NSMenu) {
        menuClosed?()
    }

    private func redraw() {
        // The button image holds the space and the badge only; it changes rarely. With usage beside
        // Clawd it also carries a little clear room on its right, so the number doesn't touch Clawd.
        let trailing = usage.isEmpty ? 0 : Self.usageGap
        let key = "\(badge)|\(warning)|\(trailing)"
        let image = imageCache[key] ?? Self.compose(sprite: nil, badge: badge, warning: warning, trailing: trailing)
        imageCache[key] = image
        guard let button = item.button else { return }
        if button.image !== image { button.image = image }
        updateTitle()
        // The sprite sits where the image's sprite slot is drawn.
        let imageRect = button.cell?.imageRect(forBounds: button.bounds) ?? button.bounds
        let y = button.isFlipped ? imageRect.maxY - 1.5 - Self.spriteSize.height : imageRect.minY + 1.5
        let frame = CGRect(x: imageRect.minX, y: y, width: Self.spriteSize.width, height: Self.spriteSize.height)
        if spriteLayer.frame != frame { spriteLayer.frame = frame }
        spriteLayer.isHidden = hidden
        updateSprite()
    }

    /// The worried "!" is pixel art at the sprite's own scale (1.5 pt per pixel), like the mockup.
    static let bang = ["X", "X", "X", ".", "X"]
    static let bangColor = NSColor(srgbRed: 0xE5 / 255, green: 0x48 / 255, blue: 0x4D / 255, alpha: 1)

    /// The clear room between Clawd (or its badge) and the usage number.
    static let usageGap: CGFloat = 4

    private static func compose(sprite: NSImage?, badge: Int, warning: Bool, trailing: CGFloat) -> NSImage {
        // A pending count wins; otherwise a red pixel "!" beside a worried Clawd says the hooks aren't working.
        let text: String? = badge > 0 ? (badge > 9 ? "9+" : "\(badge)") : nil
        let showBang = text == nil && warning
        let extra: CGFloat = text != nil ? 8 : (showBang ? 4.5 : 0)
        let drawn = NSSize(width: spriteSize.width + extra, height: 18)   // Clawd and its badge
        let size = NSSize(width: drawn.width + trailing, height: drawn.height)
        let image = NSImage(size: size)
        image.lockFocus()
        sprite?.draw(in: NSRect(x: 0, y: 1.5, width: spriteSize.width, height: spriteSize.height))
        if let text {
            let diameter: CGFloat = 12
            let circle = NSRect(x: drawn.width - diameter, y: drawn.height - diameter, width: diameter, height: diameter)
            NSColor.systemRed.setFill()
            NSBezierPath(ovalIn: circle).fill()
            let attributes: [NSAttributedString.Key: Any] = [
                .font: NSFont.boldSystemFont(ofSize: text.count > 1 ? 7 : 8.5),
                .foregroundColor: NSColor.white,
            ]
            let label = NSAttributedString(string: text, attributes: attributes)
            let labelSize = label.size()
            label.draw(at: NSPoint(x: circle.midX - labelSize.width / 2, y: circle.midY - labelSize.height / 2))
        } else if showBang {
            let unit: CGFloat = 1.5
            bangColor.setFill()
            for (row, line) in bang.enumerated() where line == "X" {
                NSRect(x: drawn.width - 2 * unit, y: drawn.height - 1.5 - CGFloat(row + 1) * unit, width: unit, height: unit).fill()
            }
        }
        image.unlockFocus()
        image.isTemplate = false
        return image
    }
}
