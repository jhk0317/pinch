import AppKit
import NotifierCore

/// The menu-bar Clawd: idle, typing while any session works, asleep during a jump snooze,
/// with a red count badge for unacknowledged sessions.
@MainActor
final class StatusItemController: NSObject, NSMenuDelegate {
    static let spriteSize = NSSize(width: 24, height: 15)
    static let typingInterval: TimeInterval = 0.15

    private let item = NSStatusBar.system.statusItem(withLength: NSStatusItem.variableLength)
    private var frames: [String: NSImage] = [:]
    private var working = false
    private var badge = 0
    private var sleeping = false
    private var warning = false
    private var hidden = false
    private var typingPhase = false
    private var timer: Timer?

    /// Fills the menu each time it opens.
    var populateMenu: ((NSMenu) -> Void)?

    init(skin: Skin) {
        super.init()
        for name in Skin.requiredFrames {
            frames[name] = SpriteRenderer.image(skin: skin, frame: name, size: Self.spriteSize)
        }
        let menu = NSMenu()
        menu.delegate = self
        item.menu = menu
        item.button?.imagePosition = .imageOnly
        redraw()
    }

    func update(working: Bool, badge: Int, sleeping: Bool, warning: Bool) {
        guard working != self.working || badge != self.badge || sleeping != self.sleeping || warning != self.warning else { return }
        self.working = working
        self.badge = badge
        self.sleeping = sleeping
        self.warning = warning
        if working && !sleeping {
            if timer == nil {
                let timer = Timer(timeInterval: Self.typingInterval, repeats: true) { [weak self] _ in
                    MainActor.assumeIsolated {
                        guard let self else { return }
                        self.typingPhase.toggle()
                        self.redraw()
                    }
                }
                RunLoop.main.add(timer, forMode: .common)
                self.timer = timer
            }
        } else {
            timer?.invalidate()
            timer = nil
        }
        redraw()
    }

    /// While Clawd is out on the screen the menu-bar spot is left empty, so it looks like it left.
    func setHiddenForJump(_ hidden: Bool) {
        self.hidden = hidden
        redraw()
    }

    /// The status item's frame in screen coordinates, and its screen.
    var anchor: (rect: NSRect, screen: NSScreen)? {
        guard let button = item.button, let window = button.window, let screen = window.screen else { return nil }
        return (window.convertToScreen(button.convert(button.bounds, to: nil)), screen)
    }

    func menuNeedsUpdate(_ menu: NSMenu) {
        menu.removeAllItems()
        populateMenu?(menu)
    }

    private func redraw() {
        let name = sleeping ? "sleep" : (working ? (typingPhase ? "typeB" : "typeA") : "idle")
        item.button?.image = Self.compose(sprite: hidden ? nil : frames[name], badge: badge, warning: warning)
    }

    private static func compose(sprite: NSImage?, badge: Int, warning: Bool) -> NSImage {
        // A pending count wins; otherwise a yellow "!" says the hooks aren't working.
        let text: String? = badge > 0 ? (badge > 9 ? "9+" : "\(badge)") : (warning ? "!" : nil)
        let size = NSSize(width: spriteSize.width + (text == nil ? 0 : 8), height: 18)
        let image = NSImage(size: size)
        image.lockFocus()
        sprite?.draw(in: NSRect(x: 0, y: 1.5, width: spriteSize.width, height: spriteSize.height))
        if let text {
            let diameter: CGFloat = 12
            let circle = NSRect(x: size.width - diameter, y: size.height - diameter, width: diameter, height: diameter)
            (badge > 0 ? NSColor.systemRed : NSColor.systemYellow).setFill()
            NSBezierPath(ovalIn: circle).fill()
            let attributes: [NSAttributedString.Key: Any] = [
                .font: NSFont.boldSystemFont(ofSize: text.count > 1 ? 7 : 8.5),
                .foregroundColor: badge > 0 ? NSColor.white : NSColor.black,
            ]
            let label = NSAttributedString(string: text, attributes: attributes)
            let labelSize = label.size()
            label.draw(at: NSPoint(x: circle.midX - labelSize.width / 2, y: circle.midY - labelSize.height / 2))
        }
        image.unlockFocus()
        image.isTemplate = false
        return image
    }
}
