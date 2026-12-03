import AppKit
import NotifierCore

/// The speech bubble next to the landed Clawd: one clickable row per unacknowledged session,
/// plus "+N more". No "click to jump" hint (spec §5.3).
@MainActor
final class BubbleView: NSView {
    struct Row {
        let sessionID: String?
        let text: NSAttributedString
        var isNotice = false
    }

    static let padding = NSEdgeInsets(top: 7, left: 11, bottom: 7, right: 11)
    static let rowSpacing: CGFloat = 3
    static let doneColor = NSColor(srgbRed: 0x16 / 255, green: 0xA3 / 255, blue: 0x4A / 255, alpha: 1)
    static let waitColor = NSColor(srgbRed: 0xD9 / 255, green: 0x77 / 255, blue: 0x06 / 255, alpha: 1)

    var onSelect: ((String) -> Void)?
    /// The usage notice row was clicked (spec §5.11).
    var onNotice: (() -> Void)?
    private var rows: [Row] = []
    private var rowFrames: [NSRect] = []

    override var isFlipped: Bool { true }
    override func acceptsFirstMouse(for event: NSEvent?) -> Bool { true }

    override init(frame: NSRect) {
        super.init(frame: frame)
        wantsLayer = true
        layer?.shadowColor = NSColor.black.cgColor
        layer?.shadowOpacity = 0.28
        layer?.shadowRadius = 9
        layer?.shadowOffset = CGSize(width: 0, height: -4)
    }

    required init?(coder: NSCoder) { fatalError("not used") }

    /// Sets the rows and resizes itself to fit them. A usage notice goes on top.
    func show(lines: [AttentionLine], overflow: Int, notice: (text: String, good: Bool)? = nil, name: (String) -> String) {
        rows = notice.map { [Row(sessionID: nil, text: Self.noticeText($0.text, good: $0.good), isNotice: true)] } ?? []
        rows += lines.map { Row(sessionID: $0.sessionID, text: Self.text(for: $0, name: name($0.sessionID))) }
        if overflow > 0 {
            rows.append(Row(sessionID: nil, text: NSAttributedString(
                string: L10n.f("bubble.more", overflow),
                attributes: [.font: NSFont.systemFont(ofSize: 11), .foregroundColor: NSColor(white: 0.45, alpha: 1)])))
        }
        var y = Self.padding.top
        var width: CGFloat = 0
        rowFrames = rows.map { row in
            let size = row.text.size()
            let frame = NSRect(x: Self.padding.left, y: y, width: ceil(size.width), height: ceil(size.height))
            y += ceil(size.height) + Self.rowSpacing
            width = max(width, ceil(size.width))
            return frame
        }
        let height = y - Self.rowSpacing + Self.padding.bottom
        setFrameSize(NSSize(width: width + Self.padding.left + Self.padding.right, height: height))
        setAccessibilityElement(true)
        setAccessibilityRole(.group)
        setAccessibilityLabel(rows.map(\.text.string).joined(separator: ", "))
        needsDisplay = true
    }

    static let noticeColor = NSColor(srgbRed: 0xE5 / 255, green: 0x48 / 255, blue: 0x4D / 255, alpha: 1)

    /// "!" in red for a warning, "✓" in green when a limit has reset.
    static func noticeText(_ notice: String, good: Bool) -> NSAttributedString {
        let text = NSMutableAttributedString(string: good ? "✓ " : "! ", attributes: [
            .font: NSFont.boldSystemFont(ofSize: 12), .foregroundColor: good ? doneColor : noticeColor,
        ])
        text.append(NSAttributedString(string: notice, attributes: [
            .font: NSFont.systemFont(ofSize: 12, weight: .semibold), .foregroundColor: NSColor(white: 0.11, alpha: 1),
        ]))
        return text
    }

    static func text(for line: AttentionLine, name: String) -> NSAttributedString {
        let done = line.kind == .done
        let plain: [NSAttributedString.Key: Any] = [.font: NSFont.systemFont(ofSize: 12), .foregroundColor: NSColor(white: 0.11, alpha: 1)]
        // A format per language ("%@ 끝났어요!", "%@ is done!") keeps each language's word order.
        let parts = BubbleText.parts(format: L10n.t(done ? "bubble.done" : "bubble.waiting"))
        let text = NSMutableAttributedString(string: done ? "✓ " : "? ", attributes: [
            .font: NSFont.boldSystemFont(ofSize: 12), .foregroundColor: done ? doneColor : waitColor,
        ])
        text.append(NSAttributedString(string: parts.prefix, attributes: plain))
        text.append(NSAttributedString(string: name, attributes: [
            .font: NSFont.monospacedSystemFont(ofSize: 12, weight: .bold), .foregroundColor: NSColor(white: 0.11, alpha: 1),
        ]))
        text.append(NSAttributedString(string: parts.suffix, attributes: plain))
        return text
    }

    override func draw(_ dirtyRect: NSRect) {
        NSColor.white.setFill()
        NSBezierPath(roundedRect: bounds, xRadius: 11, yRadius: 11).fill()
        for (row, frame) in zip(rows, rowFrames) { row.text.draw(in: frame) }
    }

    override func mouseDown(with event: NSEvent) {
        let point = convert(event.locationInWindow, from: nil)
        for (row, frame) in zip(rows, rowFrames) {
            let hitBox = NSRect(x: 0, y: frame.minY - Self.rowSpacing / 2, width: bounds.width, height: frame.height + Self.rowSpacing)
            guard hitBox.contains(point) else { continue }
            if row.isNotice { onNotice?() } else if let id = row.sessionID { onSelect?(id) }
            return
        }
    }
}
