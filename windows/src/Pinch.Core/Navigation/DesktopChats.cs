using System.Globalization;
using System.Text;

namespace Pinch.Core;

/// <summary>
/// Tells the Claude desktop app's chats apart. Its window title is "chat — Claude" (20.3155.1.0, 2026-12-28), where the
/// chat's name is the <c>custom-title</c> Pinch knows the session by; with no chat on screen, or in an app that doesn't
/// name chats (an older one, or by its <c>windowTitleNamesEnabled</c> setting), it is "Claude".
/// </summary>
public static class DesktopChats
{
    const string Suffix = " — Claude";
    /// <summary>The app cuts a longer name to this many characters, the last one "…".</summary>
    const int MaxNameLength = 80;

    /// <summary>The chat a window title names; null when it names none.</summary>
    public static string? OnScreen(string title) =>
        title.EndsWith(Suffix, StringComparison.Ordinal) && title[..^Suffix.Length].Trim() is { Length: > 0 } chat ? chat : null;

    /// <summary>
    /// The person using the window with this title sees the session. When the title names no chat, that holds only in an
    /// app that never does: there using the window is all Pinch can know (<see cref="FocusRules.HasUsedSince"/>).
    /// </summary>
    /// <param name="sessionNames">The session's whole names (<see cref="SessionStore.TabNames"/>).</param>
    /// <param name="appNamesChats">This app was seen naming a chat in its title.</param>
    public static bool Shows(string title, IReadOnlyList<string> sessionNames, bool appNamesChats) =>
        OnScreen(title) is { } chat ? sessionNames.Any(name => IsNamed(chat, name)) : !appNamesChats;

    /// <summary>
    /// Opens the session's chat in the app, which knows its own sessions by Claude Code's id too and then shows the chat
    /// it has. null for anything but a session id (it comes from a hook event and goes into a link).
    /// </summary>
    public static string? Link(string sessionId) =>
        Guid.TryParseExact(sessionId, "D", out var id) ? $"claude://resume?session={id:D}" : null;

    static bool IsNamed(string chat, string name)
    {
        var (shown, whole) = (Visible(chat), Visible(name));
        if (whole.Length == 0) return false;
        if (shown == whole) return true;
        return chat.EndsWith('…') && name.EnumerateRunes().Count() > MaxNameLength && whole.StartsWith(shown[..^1], StringComparison.Ordinal);
    }

    /// <summary>The text without spaces and invisible characters, which the app tidies up before it shows a name.</summary>
    static string Visible(string text)
    {
        var visible = new StringBuilder(text.Length);
        foreach (var rune in text.EnumerateRunes())
        {
            if (Rune.IsWhiteSpace(rune) || rune.Value is 0xFE0E or 0xFE0F) continue;
            if (Rune.GetUnicodeCategory(rune) is UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.PrivateUse
                or UnicodeCategory.OtherNotAssigned) continue;
            visible.Append(rune.ToString());
        }
        return visible.ToString();
    }
}
