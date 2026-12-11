import Foundation

/// A session row in the menu: the mark, the name, then the state right-aligned at `stateTabStop` (MenuBuilder).
public enum MenuRowText {
    /// The state column's right edge, in points from the row's start (a right tab stop).
    public static let stateTabStop: CGFloat = 380
    /// The least room between the end of a name and the start of the state.
    public static let gap: CGFloat = 12

    /// The name, cut with "…" when it would run into the state column. Most CLI sessions are named
    /// `folder · aiTitle`, and with a long folder the 20 characters after the folder made rows wider than the
    /// tab stop, so the menu grew. `leading` is what comes before the name (the mark); `nameWidth` measures the
    /// name as drawn.
    public static func fittedName(_ name: String, leading: CGFloat, stateWidth: CGFloat,
                                  nameWidth: (String) -> CGFloat) -> String {
        BubbleText.fitted(name, maxWidth: stateTabStop - gap - stateWidth - leading, rowWidth: nameWidth)
    }
}
