namespace Pinch.Core;

/// <summary>What the foreground window shows right now, read once per tick.</summary>
public sealed record FocusState(double IdleSeconds, string? ForegroundProcess, IReadOnlyList<TabInfo> ForegroundTabs, int? ForegroundConsolePid);

/// <summary>The "looking at" rule (Windows spec §5.4): quiet the alert only when the person certainly sees the session.</summary>
public static class FocusRules
{
    public const double IdleLimitSeconds = 60;

    public static bool IsLookingAt(NavigationTarget target, FocusState focus, int claudeSessionsInWindowsTerminal, string sessionName = "") =>
        IsLookingAt(target, focus, claudeSessionsInWindowsTerminal, [sessionName]);

    /// <param name="sessionNames">The titles the session's tab may have (<see cref="SessionStore.TabNames"/>).</param>
    public static bool IsLookingAt(NavigationTarget target, FocusState focus, int claudeSessionsInWindowsTerminal, IReadOnlyList<string> sessionNames)
    {
        if (focus.IdleSeconds >= IdleLimitSeconds) return false;
        switch (target)
        {
            case NavigationTarget.WindowsTerminal:
                if (!IsWindowsTerminal(focus.ForegroundProcess)) return false;
                // Only an exact title counts here (a task summary that merely mentions the name is another session's).
                var named = focus.ForegroundTabs.Where(t => TerminalTabs.IsAny(t.Title, sessionNames)).ToList();
                if (named is [{ Selected: true }]) return true;
                return claudeSessionsInWindowsTerminal == 1
                    && focus.ForegroundTabs.Any(t => t.Selected && TerminalTabs.IsClaudeTitle(t.Title));
            case NavigationTarget.Console c:
                return focus.ForegroundConsolePid == c.ClaudePid;
            default:
                return false;
        }
    }

    /// <summary>
    /// The console window that hosts claude: the window of the nearest process in <paramref name="chain"/> (claude,
    /// then its ancestors, nearest first) that owns one. A console further up the chain is another window (e.g. the
    /// cmd that ran <c>start pwsh</c>), so only this one counts.
    /// </summary>
    public static long? HostConsoleWindow(IReadOnlyList<int> chain, Func<int, long?> consoleWindowOf)
    {
        foreach (var pid in chain)
            if (consoleWindowOf(pid) is { } window) return window;
        return null;
    }

    /// <summary>The foreground window is the console window that hosts claude.</summary>
    public static bool IsHostConsoleInFront(long foregroundWindow, IReadOnlyList<int> chain, Func<int, long?> consoleWindowOf) =>
        foregroundWindow != 0 && HostConsoleWindow(chain, consoleWindowOf) == foregroundWindow;

    static bool IsWindowsTerminal(string? process) =>
        process is not null && Path.GetFileNameWithoutExtension(process).Equals("WindowsTerminal", StringComparison.OrdinalIgnoreCase);
}
