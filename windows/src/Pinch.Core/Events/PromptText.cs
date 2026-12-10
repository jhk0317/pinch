using System.Globalization;
using System.Text.RegularExpressions;

namespace Pinch.Core;

/// <summary>
/// What Claude Code wraps around the words a person typed, taken off so a session's name shows the words.
/// Port of <c>PromptText.swift</c>.
/// </summary>
public static partial class PromptText
{
    const string ReminderOpen = "<system-reminder";
    const string ReminderClose = "</system-reminder>";

    /// <summary>
    /// The prompt without the <c>&lt;system-reminder&gt;…&lt;/system-reminder&gt;</c> blocks before it: context the
    /// Desktop app puts ahead of what was typed. The helper takes them off before it cuts the prompt to 200
    /// characters, or a long block would leave no closing tag to find. An unclosed block stays.
    /// </summary>
    public static string WithoutInjectedContext(string text)
    {
        var rest = 0;
        var dropped = false;
        while (true)
        {
            var start = SkipWhitespace(text, rest);
            if (!text.AsSpan(start).StartsWith(ReminderOpen, StringComparison.Ordinal)) break;
            var after = start + ReminderOpen.Length;
            if (after >= text.Length || !(text[after] == '>' || char.IsWhiteSpace(text[after]))) break;
            var close = text.IndexOf(ReminderClose, after, StringComparison.Ordinal);
            if (close < 0) break;
            rest = close + ReminderClose.Length;
            dropped = true;
        }
        return dropped ? text[SkipWhitespace(text, rest)..] : text;
    }

    /// <summary>
    /// The words to name a session by: no injected context, no paste tags (<c>&lt;pasted_content id="…"&gt;</c>, how
    /// the CLI wraps pasted text), and every run of spaces or line breaks as one space.
    /// </summary>
    public static string ForName(string prompt) => Flat(PasteTag().Replace(WithoutInjectedContext(prompt), " "));

    /// <summary>Every run of whitespace as one space, none at the ends.</summary>
    public static string Flat(string text) =>
        string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    /// <summary>At most <paramref name="limit"/> characters (user-perceived) of a flat text; a cut one ends in "…".</summary>
    public static string Cut(string text, int limit)
    {
        var info = new StringInfo(text);
        return info.LengthInTextElements > limit ? info.SubstringByTextElements(0, limit).TrimEnd(' ') + "…" : text;
    }

    static int SkipWhitespace(string text, int from)
    {
        while (from < text.Length && char.IsWhiteSpace(text[from])) from++;
        return from;
    }

    [GeneratedRegex(@"</?pasted_content\b[^>]*>")]
    private static partial Regex PasteTag();
}
