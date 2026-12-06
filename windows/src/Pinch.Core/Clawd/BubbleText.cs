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
}
