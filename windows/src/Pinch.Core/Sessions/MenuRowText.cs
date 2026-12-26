namespace Pinch.Core;

/// <summary>
/// A session row in the menu: the gutter and the mark, the name, then the state ending at the row's right
/// (<c>MenuWindow</c>). Port of <c>MenuRowText</c> in MenuRowText.swift.
/// </summary>
public static class MenuRowText
{
    /// <summary>The least room between the end of a name and the start of the state (the state's left margin).</summary>
    public const double Gap = 16;

    /// <summary>
    /// The name, cut with "…" when it would run into the state. Most CLI sessions are named <c>folder · aiTitle</c>,
    /// and with a long folder the 20 characters after it made the row wider than the menu (the Mac menu grew; the
    /// Windows one grew up to its 640 px cap). <paramref name="stateRight"/> is where the state ends, from the row's
    /// start; <paramref name="leading"/> is what comes before the name (the gutter and the mark);
    /// <paramref name="nameWidth"/> measures the name as drawn.
    /// </summary>
    public static string FittedName(string name, double stateRight, double leading, double stateWidth, Func<string, double> nameWidth) =>
        BubbleText.Fitted(name, stateRight - Gap - stateWidth - leading, nameWidth);
}
