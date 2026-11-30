import CoreGraphics

/// How much of a window's content fits on a screen. The settings tabs cap their height with this, and
/// their forms scroll past it.
public enum WindowFit {
    /// Space kept free around the window.
    public static let margin: CGFloat = 20

    /// - Parameters:
    ///   - content: the size the content wants.
    ///   - chrome: frame size minus content size (title bar, toolbar).
    ///   - visible: the screen's visible frame (no menu bar or Dock).
    /// - Returns: the largest part of `content` the window can show on this screen.
    public static func contentSize(content: CGSize, chrome: CGSize, visible: CGRect) -> CGSize {
        let room = visible.insetBy(dx: margin, dy: margin)
        return CGSize(width: min(content.width, room.width - chrome.width),
                      height: min(content.height, room.height - chrome.height))
    }
}
