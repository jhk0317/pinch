using System.Globalization;

namespace Pinch.Core;

/// <summary>
/// Splits a localized bubble format like "%@ is done!" around the session name, so the name can be styled
/// while each language keeps its own word order. Port of <c>BubbleText</c> in HotKeyChoice.swift.
/// </summary>
public static class BubbleText
{
    public static (string Prefix, string Suffix) Parts(string format)
    {
        var i = format.IndexOf("%@", StringComparison.Ordinal);
        return i < 0 ? ("", " " + format) : (format[..i], format[(i + 2)..]);
    }

    /// <summary>
    /// The name as long as its row still fits <paramref name="maxWidth"/>, cut with "…" otherwise (never below one
    /// character), so a long name can't push the bubble past the room beside Clawd and the row's words ("끝났어요!")
    /// still show. <paramref name="rowWidth"/> measures the whole row for a name. Port of the Mac 1.0.3 <c>fitted</c>.
    /// </summary>
    public static string Fitted(string name, double maxWidth, Func<string, double> rowWidth)
    {
        var length = new StringInfo(name).LengthInTextElements;
        if (rowWidth(name) <= maxWidth || length <= 1) return name;
        int low = 1, high = length - 1;   // the longest cut that fits is in low..high, or it is 1
        while (low < high)
        {
            var mid = (low + high + 1) / 2;
            if (rowWidth(PromptText.Cut(name, mid)) <= maxWidth) low = mid;
            else high = mid - 1;
        }
        return PromptText.Cut(name, low);
    }
}
