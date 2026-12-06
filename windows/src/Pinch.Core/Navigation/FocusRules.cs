namespace Pinch.Core;

/// <summary>What the foreground window shows right now, read once per tick.</summary>
public sealed record FocusState(double IdleSeconds, string? ForegroundProcess, IReadOnlyList<TabInfo> ForegroundTabs, int? ForegroundConsolePid);

/// <summary>The "looking at" rule (Windows spec §5.4): quiet the alert only when the person certainly sees the session.</summary>
public static class FocusRules
{
    public const double IdleLimitSeconds = 60;

    public static bool IsLookingAt(NavigationTarget target, FocusState focus, int claudeSessionsInWindowsTerminal, string sessionName = "")
    {
        if (focus.IdleSeconds >= IdleLimitSeconds) return false;
        switch (target)
        {
            case NavigationTarget.WindowsTerminal:
                if (!IsWindowsTerminal(focus.ForegroundProcess)) return false;
                var picked = TerminalTabs.PickByName(focus.ForegroundTabs, sessionName);
                if (picked is { Selected: true }) return true;
                return claudeSessionsInWindowsTerminal == 1
                    && focus.ForegroundTabs.Any(t => t.Selected && TerminalTabs.IsClaudeTitle(t.Title));
            case NavigationTarget.Console c:
                return focus.ForegroundConsolePid == c.ClaudePid;
            default:
                return false;
        }
    }

    static bool IsWindowsTerminal(string? process) =>
        process is not null && Path.GetFileNameWithoutExtension(process).Equals("WindowsTerminal", StringComparison.OrdinalIgnoreCase);
}
