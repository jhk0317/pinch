namespace Pinch.Core;

/// <summary>One Windows Terminal tab as UI Automation shows it.</summary>
public sealed record TabInfo(int Window, int Index, string Title, bool Selected);

/// <summary>
/// Picks a session's tab by title. Claude Code rewrites its tab title (a spinner or ✳ plus the task, or "✳ Claude Code"
/// when idle) and WT_SESSION is not exposed by UI Automation, so a tab is chosen only when exactly one fits.
/// </summary>
public static class TerminalTabs
{
    /// <summary>
    /// The one tab whose title is the session's name (<see cref="IsExactly"/>); null when none or several. A title that
    /// only contains the name is never taken: Claude Code's titles are task summaries, so a short folder name ("app")
    /// is often part of another session's title ("◐ Update mapping tests").
    /// </summary>
    public static TabInfo? PickByName(IReadOnlyList<TabInfo> tabs, string sessionName) => PickByName(tabs, [sessionName]);

    /// <summary>
    /// The one tab whose title is any of the session's names (its whole name, and Claude Code's own title for it, which
    /// Claude Code puts in the tab: <see cref="SessionStore.TabNames"/>); null when none or several.
    /// </summary>
    public static TabInfo? PickByName(IReadOnlyList<TabInfo> tabs, IReadOnlyList<string> sessionNames)
    {
        var named = tabs.Where(t => IsAny(t.Title, sessionNames)).ToList();
        return named.Count == 1 ? named[0] : null;
    }

    public static TabInfo? Pick(IReadOnlyList<TabInfo> tabs, string sessionName) => Pick(tabs, [sessionName]);

    /// <summary>The tab titled with one of the session's names, else the only Claude Code tab; null when that isn't certain.</summary>
    public static TabInfo? Pick(IReadOnlyList<TabInfo> tabs, IReadOnlyList<string> sessionNames)
    {
        if (tabs.Count(t => IsAny(t.Title, sessionNames)) > 1) return null;
        if (PickByName(tabs, sessionNames) is { } byName) return byName;
        var claude = tabs.Where(t => IsClaudeTitle(t.Title)).ToList();
        return claude.Count == 1 ? claude[0] : null;
    }

    /// <summary>The title is exactly one of the names (<see cref="IsExactly"/>).</summary>
    public static bool IsAny(string title, IReadOnlyList<string> sessionNames) => sessionNames.Any(n => IsExactly(title, n));

    /// <summary>The title is the name itself, alone or after one spinner glyph and a space ("✳ alpha"); never a title that only contains it.</summary>
    public static bool IsExactly(string title, string sessionName)
    {
        var name = sessionName.Trim();
        if (name.Length == 0) return false;
        var t = WithoutCodexState(title.Trim());
        if (t.Equals(name, StringComparison.OrdinalIgnoreCase)) return true;
        return t.Length > 2 && IsSpinner(t[0]) && t[1] == ' ' && t[2..].Trim().Equals(name, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Codex puts "[ ! ] Action Required | " (blinking, "." for "!") before its title while it waits for an answer.</summary>
    static string WithoutCodexState(string title)
    {
        const string words = "] Action Required | ";
        var at = title.StartsWith("[ ", StringComparison.Ordinal) ? title.IndexOf(words, StringComparison.Ordinal) : -1;
        return at is > 0 and < 6 ? title[(at + words.Length)..] : title;
    }

    /// <summary>A working Codex's title: a braille spinner, then "name | folder" (Codex 0.180.0).</summary>
    static bool IsCodexTitle(string title) => title is [>= '⠀' and <= '⣿', ' ', ..] && title.Contains(" | ", StringComparison.Ordinal);

    /// <summary>
    /// A spinner or ✳ first, then "Claude Code" (idle) or, after one of Claude Code's own glyphs (✳ ✻ ✶ ✢, the
    /// circle spinner ◐◓◑◒ or a braille spinner), any task name, e.g. "◑ fix login bug" (seen on Windows, 2026-12-07).
    /// </summary>
    public static bool IsClaudeTitle(string title)
    {
        var t = title.TrimStart();
        if (t.Length == 0 || !IsSpinner(t[0]) || IsCodexTitle(t)) return false;
        if (t.Contains("Claude Code", StringComparison.OrdinalIgnoreCase)) return true;
        return IsClaudeGlyph(t[0]) && t.Length > 2 && t[1] == ' ' && t[2..].Trim().Length > 0;
    }

    static bool IsSpinner(char c) => c is '·' or '*' || IsClaudeGlyph(c);

    /// <summary>Glyphs a shell or a plain title doesn't start with (unlike * or ·).</summary>
    static bool IsClaudeGlyph(char c) =>
        c is '✳' or '✻' or '✶' or '✢' || (c >= '◐' && c <= '◓') || (c >= '⠀' && c <= '⣿');
}
