import AppKit
import NotifierCore

/// One menu-bar item with one character, or both side by side (spec §5.5, §5.9). Each blinks and glances when
/// idle, types while one of its tool's sessions works, sleeps during a jump snooze, looks worried with a red "!"
/// when its hooks are broken, and shows a red count badge for sessions to check.
@MainActor
final class StatusItemController: NSObject, NSMenuDelegate {
    /// What one character shows.
    struct State: Equatable {
        var working = false
        var badge = 0
        var sleeping = false
        var warning = false
    }

    /// A character's place in the item.
    @MainActor
    private final class Slot {
        let look: CharacterLook
        var state = State()
        var hidden = false
        /// Usage beside the character (spec §5.11): "42%", or "W 85%" for the week, colored by level.
        var usage: [UsageMenuBarItem] = []
        /// What the sequencer is playing, so an unchanged state never restarts it.
        var playing: String?
        /// The animated sprite lives on a layer over the button: swapping a layer's contents is cheap,
        /// while replacing the button image makes the system re-render the whole status item.
        let layer = CALayer()
        private var frames: [String: CGImage] = [:]
        private(set) lazy var sequencer = FrameSequencer.on(layer) { [weak self] in self?.frames[$0] }

        init(agent: Agent, skin: Skin) {
            look = CharacterLook(agent)
            for name in skin.frames.keys { frames[name] = SpriteRenderer.cgImage(skin: skin, frame: name) }
            layer.magnificationFilter = .nearest
            layer.contentsGravity = .resize
            layer.actions = ["contents": NSNull(), "position": NSNull(), "bounds": NSNull(), "hidden": NSNull()]
        }

        var trailing: CGFloat { usage.isEmpty ? 0 : StatusItemController.usageGap }
    }

    private let item = NSStatusBar.system.statusItem(withLength: NSStatusItem.variableLength)
    private let slots: [Agent: Slot]
    private(set) var agents: [Agent] = []
    private var screensAsleep = false
    /// Composed menu-bar images, drawn once per look and reused: redrawing at the typing rate was the
    /// app's largest steady cost.
    private var imageCache: [String: NSImage] = [:]

    /// Fills the menu each time it opens.
    var populateMenu: ((NSMenu) -> Void)?
    /// The menu closed: anything moving inside it stops.
    var menuClosed: (() -> Void)?

    init(skins: [Agent: Skin], agents: [Agent]) {
        slots = Dictionary(uniqueKeysWithValues: skins.map { ($0.key, Slot(agent: $0.key, skin: $0.value)) })
        super.init()
        let menu = NSMenu()
        menu.delegate = self
        item.menu = menu
        item.button?.imagePosition = .imageOnly
        if let button = item.button {
            button.wantsLayer = true
            for slot in slots.values { button.layer?.addSublayer(slot.layer) }
        }
        show(agents)
    }

    /// Takes the item out of the menu bar for good.
    func remove() {
        slots.values.forEach { $0.sequencer.stop() }
        NSStatusBar.system.removeStatusItem(item)
    }

    /// The characters in this item, left to right.
    func show(_ agents: [Agent]) {
        guard agents != self.agents else { return }
        self.agents = agents
        redraw()
    }

    func update(_ agent: Agent, _ state: State) {
        guard let slot = slots[agent], slot.state != state else { return }
        let newlyBroken = state.warning && !slot.state.warning
        slot.state = state
        redraw()
        if newlyBroken { shake(slot) }
    }

    /// The figures beside the character (UsageDisplay.menuBarItems); none leaves it alone.
    func setUsage(_ agent: Agent, _ usage: [UsageMenuBarItem]) {
        guard let slot = slots[agent] else { return }
        let same = usage.count == slot.usage.count
            && zip(usage, slot.usage).allSatisfy { $0.weekly == $1.weekly && $0.percent == $1.percent && $0.pace == $1.pace }
        guard !same else { return }
        slot.usage = usage
        redraw()
    }

    /// The usage text beside a character; while the character is out it turns clear instead of going away, so
    /// the item keeps its width and its neighbours don't shift with every jump.
    private func figures(_ slot: Slot) -> NSAttributedString {
        let font = NSFont.monospacedDigitSystemFont(ofSize: 12.5, weight: .semibold)
        let title = NSMutableAttributedString()
        for (index, figure) in slot.usage.enumerated() {
            // Both figures: "45% · 주 85%", each in its pace's color, the dot in the secondary color.
            if index > 0 {
                title.append(NSAttributedString(string: " · ", attributes: [
                    .font: font, .foregroundColor: slot.hidden ? NSColor.clear : NSColor.secondaryLabelColor,
                ]))
            }
            let text = figure.weekly ? L10n.f("usage.menuBar.weekly", figure.percent) : L10n.f("usage.menuBar.session", figure.percent)
            title.append(NSAttributedString(string: text, attributes: [
                .font: font, .foregroundColor: slot.hidden ? NSColor.clear : UsageMenuView.textNSColor(figure.pace),
            ]))
        }
        return title
    }

    /// The usage beside the characters in words, for VoiceOver (the button's label would hide its title).
    var usageDescription: String? {
        let parts = agents.compactMap { agent -> String? in
            guard let usage = slots[agent]?.usage, !usage.isEmpty else { return nil }
            let words = usage.map { figure in
                let amount = figure.weekly ? L10n.f("a11y.usageWeekly", figure.percent) : L10n.f("a11y.usageSession", figure.percent)
                return amount + ", " + L10n.t(UsageMenuView.key(figure.pace))
            }.joined(separator: ", ")
            return agents.count > 1 ? "\(L10n.name(agent)) \(words)" : words
        }
        return parts.isEmpty ? nil : parts.joined(separator: ", ")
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
    private static func sprite(_ state: State) -> (name: String, motion: FrameMotion?) {
        if state.warning { return ("worried", nil) }
        if state.sleeping { return ("sleep", nil) }
        if state.working { return ("typing", ClawdMotions.typing) }
        return ("idle", ClawdMotions.menuIdle)
    }

    /// Plays the state's motion, or holds its still frame; nothing runs while hidden or in the dark.
    private func updateSprite(_ slot: Slot, shown: Bool) {
        let (name, motion) = Self.sprite(slot.state)
        guard let motion, shown, !slot.hidden, !screensAsleep else {
            if slot.playing != nil || slot.sequencer.isPlaying { slot.sequencer.stop() }
            slot.playing = nil
            slot.sequencer.hold(motion == nil ? name : "idle")
            return
        }
        guard slot.playing != name || !slot.sequencer.isPlaying else { return }
        slot.playing = name
        slot.sequencer.play(motion)
    }

    /// A short shiver when the hooks first break, so the change is noticed.
    private func shake(_ slot: Slot) {
        guard !NSWorkspace.shared.accessibilityDisplayShouldReduceMotion else { return }
        let animation = CAKeyframeAnimation(keyPath: "position.x")
        animation.values = [0, 2, -2, 2, -2, 1.5, -1.5, 1, 0]
        animation.isAdditive = true
        animation.duration = 0.9
        slot.layer.add(animation, forKey: "shake")
    }

    /// While a character is out on the screen its menu-bar spot is left empty, so it looks like it left.
    func setHidden(_ hidden: Bool, for agent: Agent) {
        guard let slot = slots[agent], slot.hidden != hidden else { return }
        slot.hidden = hidden
        redraw()
    }

    /// A character's spot in the status item, in screen coordinates, and its screen. Only the character, not the
    /// usage beside it, so the jump starts where it sits. The first one's for a tool this item doesn't show.
    func anchor(for agent: Agent) -> (rect: NSRect, screen: NSScreen)? {
        guard let button = item.button, let window = button.window, let screen = window.screen,
              let shown = agents.contains(agent) ? agent : agents.first, let slot = slots[shown] else { return nil }
        let place = CGRect(x: slot.layer.frame.minX, y: button.bounds.minY, width: slot.layer.frame.width, height: button.bounds.height)
        return (window.convertToScreen(button.convert(place, to: nil)), screen)
    }

    func menuNeedsUpdate(_ menu: NSMenu) {
        menu.removeAllItems()
        populateMenu?(menu)
    }

    func menuDidClose(_ menu: NSMenu) {
        menuClosed?()
    }

    private func image(_ slot: Slot, leading: CGFloat) -> NSImage {
        // The image holds the space and the badge only; it changes rarely. With usage beside the character
        // it also carries a little clear room on its right, so the number doesn't touch it.
        let key = "\(slot.look.skinFolder)|\(slot.state.badge)|\(slot.state.warning)|\(slot.trailing)|\(leading)"
        if let image = imageCache[key] { return image }
        let image = Self.compose(size: slot.look.menuSize, badgeRoom: slot.look.badgeRoom, badge: slot.state.badge, warning: slot.state.warning,
                                 leading: leading, trailing: slot.trailing)
        imageCache[key] = image
        return image
    }

    /// The first character's space is the button's image and its usage the title. A second character's space is
    /// an attachment inside the title, so the text stays native and follows the menu bar's appearance.
    private func redraw() {
        guard let button = item.button, let lead = agents.first.flatMap({ slots[$0] }) else { return }
        let picture = image(lead, leading: 0)
        if button.image !== picture { button.image = picture }
        let title = NSMutableAttributedString(attributedString: figures(lead))
        var offsets: [(slot: Slot, x: CGFloat)] = []
        for agent in agents.dropFirst() {
            guard let slot = slots[agent] else { continue }
            offsets.append((slot, title.size().width + Self.pairGap))
            let place = NSTextAttachment()
            let space = image(slot, leading: Self.pairGap)
            place.image = space
            place.bounds = NSRect(x: 0, y: -4.5, width: space.size.width, height: space.size.height)
            title.append(NSAttributedString(attachment: place))
            title.append(figures(slot))
        }
        if title.length == 0 {
            if button.imagePosition != .imageOnly {
                button.attributedTitle = NSAttributedString()
                button.imagePosition = .imageOnly
            }
        } else {
            button.attributedTitle = title
            button.imagePosition = .imageLeft
        }
        // Each sprite sits where its space is drawn.
        let imageRect = button.cell?.imageRect(forBounds: button.bounds) ?? button.bounds
        place(lead, x: imageRect.minX, imageRect: imageRect, in: button)
        if !offsets.isEmpty {
            let text = (button.cell as? NSButtonCell)?.titleRect(forBounds: button.bounds) ?? button.bounds
            for (slot, x) in offsets { place(slot, x: text.minX + x, imageRect: imageRect, in: button) }
        }
        for (agent, slot) in slots {
            let shown = agents.contains(agent)
            slot.layer.isHidden = slot.hidden || !shown
            updateSprite(slot, shown: shown)
        }
    }

    private func place(_ slot: Slot, x: CGFloat, imageRect: NSRect, in button: NSButton) {
        let size = slot.look.menuSize, below = (Self.height - size.height) / 2
        let y = button.isFlipped ? imageRect.maxY - below - size.height : imageRect.minY + below
        let frame = CGRect(x: (x * 2).rounded() / 2, y: y, width: size.width, height: size.height)
        if slot.layer.frame != frame { slot.layer.frame = frame }
    }

    /// The drawn height, a point or so taller than the characters for the badge.
    static let height: CGFloat = 18
    /// Between one character's usage and the next character.
    static let pairGap: CGFloat = 8

    /// The worried "!" is pixel art at the sprite's own scale (1.5 pt per pixel), like the mockup.
    static let bang = ["X", "X", "X", ".", "X"]
    static let bangColor = NSColor(srgbRed: 0xE5 / 255, green: 0x48 / 255, blue: 0x4D / 255, alpha: 1)

    /// The clear room between Clawd (or its badge) and the usage number.
    static let usageGap: CGFloat = 4

    private static func compose(size sprite: NSSize, badgeRoom: CGFloat, badge: Int, warning: Bool, leading: CGFloat, trailing: CGFloat) -> NSImage {
        // A pending count wins; otherwise a red pixel "!" beside a worried face says the hooks aren't working.
        let text: String? = badge > 0 ? (badge > 9 ? "9+" : "\(badge)") : nil
        let showBang = text == nil && warning
        let extra: CGFloat = text != nil ? badgeRoom : (showBang ? 4.5 : 0)
        let drawn = NSSize(width: leading + sprite.width + extra, height: height)   // the character and its badge
        let size = NSSize(width: drawn.width + trailing, height: drawn.height)
        let image = NSImage(size: size)
        image.lockFocus()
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
