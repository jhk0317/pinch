namespace Pinch.Core;

/// <summary>One Windows Terminal tab as UI Automation shows it.</summary>
public sealed record TabInfo(int Window, int Index, string Title, bool Selected);

/// <summary>
/// Picks a session's tab by title. Claude Code rewrites its tab title (a spinner or ✳ plus the task, or "✳ Claude Code"
/// when idle) and WT_SESSION is not exposed by UI Automation, so a tab is chosen only when exactly one fits.
/// </summary>
public static class TerminalTabs
{
    /// <summary>The one tab whose title holds the session's name; null when none or several.</summary>
    public static TabInfo? PickByName(IReadOnlyList<TabInfo> tabs, string sessionName)
    {
        if (sessionName.Trim().Length == 0) return null;
        var named = tabs.Where(t => t.Title.Contains(sessionName, StringComparison.OrdinalIgnoreCase)).ToList();
        return named.Count == 1 ? named[0] : null;
    }

    public static TabInfo? Pick(IReadOnlyList<TabInfo> tabs, string sessionName)
    {
        if (sessionName.Trim().Length > 0 && tabs.Count(t => t.Title.Contains(sessionName, StringComparison.OrdinalIgnoreCase)) > 1) return null;
        if (PickByName(tabs, sessionName) is { } byName) return byName;
        var claude = tabs.Where(t => IsClaudeTitle(t.Title)).ToList();
        return claude.Count == 1 ? claude[0] : null;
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
