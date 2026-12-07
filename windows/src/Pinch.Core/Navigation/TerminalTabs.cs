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
    public static TabInfo? PickByName(IReadOnlyList<TabInfo> tabs, string sessionName)
    {
        var named = tabs.Where(t => IsExactly(t.Title, sessionName)).ToList();
        return named.Count == 1 ? named[0] : null;
    }

    /// <summary>The tab titled with the session's name, else the only Claude Code tab; null when that isn't certain.</summary>
    public static TabInfo? Pick(IReadOnlyList<TabInfo> tabs, string sessionName)
    {
        if (tabs.Count(t => IsExactly(t.Title, sessionName)) > 1) return null;
        if (PickByName(tabs, sessionName) is { } byName) return byName;
        var claude = tabs.Where(t => IsClaudeTitle(t.Title)).ToList();
        return claude.Count == 1 ? claude[0] : null;
    }

    /// <summary>The title is the name itself, alone or after one spinner glyph and a space ("✳ alpha"); never a title that only contains it.</summary>
    public static bool IsExactly(string title, string sessionName)
    {
        var name = sessionName.Trim();
        if (name.Length == 0) return false;
        var t = title.Trim();
        if (t.Equals(name, StringComparison.OrdinalIgnoreCase)) return true;
        return t.Length > 2 && IsSpinner(t[0]) && t[1] == ' ' && t[2..].Trim().Equals(name, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// A spinner or ✳ first, then "Claude Code" (idle) or, after one of Claude Code's own glyphs (✳ ✻ ✶ ✢, the
    /// circle spinner ◐◓◑◒ or a braille spinner), any task name, e.g. "◑ fix login bug" (seen on Windows, 2026-12-07).
    /// </summary>
    public static bool IsClaudeTitle(string title)
    {
        var t = title.TrimStart();
        if (t.Length == 0 || !IsSpinner(t[0])) return false;
        if (t.Contains("Claude Code", StringComparison.OrdinalIgnoreCase)) return true;
        return IsClaudeGlyph(t[0]) && t.Length > 2 && t[1] == ' ' && t[2..].Trim().Length > 0;
    }

    static bool IsSpinner(char c) => c is '·' or '*' || IsClaudeGlyph(c);

    /// <summary>Glyphs a shell or a plain title doesn't start with (unlike * or ·).</summary>
    static bool IsClaudeGlyph(char c) =>
        c is '✳' or '✻' or '✶' or '✢' || (c >= '◐' && c <= '◓') || (c >= '⠀' && c <= '⣿');
}
