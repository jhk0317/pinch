namespace Pinch.Core.Tests;

public class NavigationTests
{
    [Fact]
    public void ResolvesEachTerminal()
    {
        Assert.Equal(new NavigationTarget.Wsl("Ubuntu", "wt1"), NavigationTarget.Resolve(new Origin { WslDistro = "Ubuntu", WtSession = "wt1", ClaudePid = 5 }, "C:/x"));
        Assert.Equal(new NavigationTarget.Wsl("Ubuntu", null), NavigationTarget.Resolve(new Origin { WslDistro = "Ubuntu" }, null));
        Assert.Equal(new NavigationTarget.WindowsTerminal("wt1"), NavigationTarget.Resolve(new Origin { WtSession = "wt1", Entrypoint = "cli", ClaudePid = 5 }, "C:/x"));
        Assert.Equal(new NavigationTarget.VsCode("C:/proj"), NavigationTarget.Resolve(new Origin { TermProgram = "vscode", ClaudePid = 5 }, "C:/proj"));
        Assert.Equal(new NavigationTarget.VsCode("C:/proj"), NavigationTarget.Resolve(new Origin { Entrypoint = "claude-vscode" }, "C:/proj"));
        Assert.Equal(new NavigationTarget.Console(7), NavigationTarget.Resolve(new Origin { ClaudePid = 7, Entrypoint = "cli" }, "C:/x"));
        Assert.Equal(new NavigationTarget.App(7), NavigationTarget.Resolve(new Origin { ClaudePid = 7, TermProgram = "JetBrains-JediTerm" }, "C:/x"));
        Assert.Equal(NavigationTarget.None.Instance, NavigationTarget.Resolve(new Origin(), "C:/x"));
    }

    /// <summary>The app's window is found without the session's process: the app ends an idle session's claude, and sometimes sends no PID.</summary>
    [Fact]
    public void DesktopAppSessionsGoToTheDesktopApp()
    {
        Assert.Equal(new NavigationTarget.Desktop(5), NavigationTarget.Resolve(new Origin { Entrypoint = "claude-desktop", ClaudePid = 5 }, "C:/x"));
        Assert.Equal(new NavigationTarget.Desktop(null), NavigationTarget.Resolve(new Origin { Entrypoint = "claude-desktop" }, "C:/x"));
        Assert.Equal(new NavigationTarget.Desktop(null), NavigationTarget.Resolve(new Origin { Entrypoint = "claude-desktop-3p" }, "C:/x"));
        // The app started from a terminal passes that terminal's WT_SESSION on.
        Assert.Equal(new NavigationTarget.Desktop(5), NavigationTarget.Resolve(new Origin { Entrypoint = "claude-desktop", WtSession = "wt1", ClaudePid = 5 }, "C:/x"));
    }

    /// <summary>
    /// VS Code opened from Windows Terminal (<c>code .</c>) passes that tab's WT_SESSION to its own terminals (seen 2026-12-27);
    /// Windows Terminal sets no TERM_PROGRAM of its own.
    /// </summary>
    [Fact]
    public void VsCodeOpenedFromWindowsTerminalIsStillVsCode() =>
        Assert.Equal(new NavigationTarget.VsCode("C:/x"), NavigationTarget.Resolve(new Origin { WtSession = "wt1", TermProgram = "vscode" }, "C:/x"));

    const string Folder = "C:/Users/me/Desktop/courseworks/course36";

    [Fact]
    public void VsCodeWindowIsTheOneOpenOnTheFolder() =>
        Assert.Equal(1, VsCodeWindows.Pick(["a.py - other - Visual Studio Code", "● b.py - course36 - Visual Studio Code"], Folder, false));

    /// <summary>Seen 2026-12: claude ran in course36 in a window open on courseworks; Pinch opened a second window.</summary>
    [Fact]
    public void VsCodeWindowMayBeOpenOnAParentFolder() =>
        Assert.Equal(1, VsCodeWindows.Pick(["a.py - other - Visual Studio Code", "b.py - courseworks - Visual Studio Code"], Folder, false));

    [Fact]
    public void VsCodeWindowOnTheNearestFolderWins() =>
        Assert.Equal(1, VsCodeWindows.Pick(["courseworks - Visual Studio Code", "course36 - Visual Studio Code"], @"C:\Users\me\Desktop\courseworks\course36\", false));

    [Fact]
    public void VsCodeWorkspaceWindowCounts() =>
        Assert.Equal(0, VsCodeWindows.Pick(["b.py - course36 (Workspace) - Visual Studio Code"], Folder, false));

    [Fact]
    public void VsCodeWindowIsNotGuessedFromPartOfAName() =>
        Assert.Null(VsCodeWindows.Pick(["mapping.py - other - Visual Studio Code"], "C:/x/app", false));

    /// <summary>The only window of the VS Code that claude runs under is the one, whatever its title says.</summary>
    [Fact]
    public void TheOnlyWindowThatHostsTheSessionIsTheOne()
    {
        Assert.Equal(0, VsCodeWindows.Pick(["Welcome - Visual Studio Code"], Folder, true));
        Assert.Null(VsCodeWindows.Pick(["Welcome - Visual Studio Code"], Folder, false));
        Assert.Null(VsCodeWindows.Pick(["Welcome - Visual Studio Code", "other - Visual Studio Code"], Folder, true));
    }

    static readonly DateTimeOffset Shown = DateTimeOffset.FromUnixTimeSeconds(1_000_000);

    static readonly DateTimeOffset LongInFront = Shown.AddSeconds(-100);

    /// <summary>Seen 2026-12-27: a click on one bubble brought VS Code forward, and that same click cleared the window's other alert.</summary>
    [Fact]
    public void OnlyInputWhileTheWindowIsInFrontCounts()
    {
        var now = Shown.AddSeconds(20);
        Assert.False(FocusRules.HasUsedSince(Shown, now.AddSeconds(-2), idleSeconds: 2, now));     // the click that brought it forward
        Assert.False(FocusRules.HasUsedSince(Shown, now.AddSeconds(-2), idleSeconds: 2.5, now));
        Assert.True(FocusRules.HasUsedSince(Shown, now.AddSeconds(-2), idleSeconds: 1, now));
    }

    [Fact]
    public void InputAfterTheAlertCountsAsUsingTheWindow() =>
        Assert.True(FocusRules.HasUsedSince(Shown, LongInFront, idleSeconds: 1, now: Shown.AddSeconds(10)));

    [Fact]
    public void InputFromBeforeTheAlertDoesNotCount() =>
        Assert.False(FocusRules.HasUsedSince(Shown, LongInFront, idleSeconds: 11, now: Shown.AddSeconds(10)));

    /// <summary>Someone typing when the alert comes up still gets to see it.</summary>
    [Fact]
    public void TypingOnAsTheAlertAppearsDoesNotCount()
    {
        Assert.False(FocusRules.HasUsedSince(Shown, LongInFront, idleSeconds: 0, now: Shown.AddSeconds(2.9)));
        Assert.True(FocusRules.HasUsedSince(Shown, LongInFront, idleSeconds: 0, now: Shown.AddSeconds(3)));
    }

    static TabInfo Tab(int i, string title, bool sel = false) => new(1, i, title, sel);

    [Fact]
    public void TabMatchSelectsOnlyOnSingleMatch()
    {
        var tabs = new[] { Tab(0, "PowerShell"), Tab(1, "✳ Claude Code"), Tab(2, "◑ fix login") };
        Assert.Equal(2, TerminalTabs.Pick(tabs, "fix login")!.Index);
        Assert.Equal(1, TerminalTabs.Pick([Tab(0, "✳ Claude Code"), Tab(1, "fix login")], "Fix Login")!.Index);
        Assert.Equal(1, TerminalTabs.Pick([Tab(0, "PowerShell"), Tab(1, "✳ Claude Code")], "other")!.Index);   // single Claude-titled tab
        var two = new[] { Tab(0, "✳ Claude Code"), Tab(1, "⠋ Claude Code") };
        Assert.Null(TerminalTabs.Pick(two, "other"));
        var dup = new[] { Tab(0, "✳ fix login"), Tab(1, "◑ fix login") };
        Assert.Null(TerminalTabs.Pick(dup, "fix login"));
        Assert.Null(TerminalTabs.Pick([Tab(0, "PowerShell")], "x"));
    }

    [Fact]
    public void TabMatchIgnoresANameThatIsOnlyPartOfAnotherSessionsTitle()
    {
        // Session A (folder "app") is done in "✳ Claude Code"; session B works in "◐ Update mapping tests" ("m-app-ing").
        var tabs = new[] { Tab(0, "Windows PowerShell"), Tab(1, "✳ Claude Code"), Tab(2, "◐ Update mapping tests") };
        Assert.Null(TerminalTabs.Pick(tabs, "app"));
        Assert.Null(TerminalTabs.Pick([Tab(0, "◐ Update mapping tests"), Tab(1, "✳ Claude Code")], "app"));
        Assert.Null(TerminalTabs.Pick([Tab(0, "◐ fix app login"), Tab(1, "✳ Claude Code")], "app"));   // a whole word, still not the title
        // The exact title wins over another title that holds the name.
        Assert.Equal(1, TerminalTabs.Pick([Tab(0, "◐ Update mapping tests"), Tab(1, "✳ app")], "app")!.Index);
        // With no exact title, the only Claude tab is still taken (the session's tab may be idle and named generically).
        Assert.Equal(0, TerminalTabs.Pick([Tab(0, "✳ Claude Code"), Tab(1, "PowerShell")], "app")!.Index);
    }

    /// <summary>A CLI session is named <c>folder · aiTitle</c>; Claude Code's tab shows the ai-title alone (seen 2026-12-11).</summary>
    [Fact]
    public void TabIsFoundByTheAiTitleWhenTheNameHasTheFolder()
    {
        string[] names = ["pinch · 맥 개선 사항의 Windows 포팅", "맥 개선 사항의 Windows 포팅"];
        var tabs = new[] { Tab(0, "✳ Claude Code"), Tab(1, "◐ 맥 개선 사항의 Windows 포팅") };
        Assert.Equal(1, TerminalTabs.Pick(tabs, names)!.Index);
        Assert.Null(TerminalTabs.Pick(tabs, names[0]));   // the name alone is no tab's title
        var sel = new[] { Tab(0, "✳ Claude Code"), Tab(1, "◐ 맥 개선 사항의 Windows 포팅", sel: true) };
        Assert.True(FocusRules.IsLookingAt(Wt, new FocusState(1, "WindowsTerminal.exe", sel, null), 2, names));
        Assert.False(FocusRules.IsLookingAt(Wt, new FocusState(1, "WindowsTerminal.exe", sel, null), 2, names[0]));
    }

    [Fact]
    public void ClaudeTitlesIncludeTaskNamesAfterClaudeGlyphs()
    {
        Assert.True(TerminalTabs.IsClaudeTitle("✳ Claude Code"));
        Assert.True(TerminalTabs.IsClaudeTitle("◑ 설치 완료 상태"));
        Assert.True(TerminalTabs.IsClaudeTitle("⠋ fix login bug"));
        Assert.True(TerminalTabs.IsClaudeTitle("* Claude Code"));
        Assert.False(TerminalTabs.IsClaudeTitle("* notes"));
        Assert.False(TerminalTabs.IsClaudeTitle("Windows PowerShell"));
        Assert.False(TerminalTabs.IsClaudeTitle("◑"));
        // A working session's tab counts, so the idle one is no longer "the only Claude tab".
        Assert.Null(TerminalTabs.Pick([Tab(0, "◑ 설치 완료 상태", true), Tab(1, "✳ Claude Code")], "pinch"));
    }

    static readonly NavigationTarget Wt = new NavigationTarget.WindowsTerminal("s");

    [Fact]
    public void LookingAtOnlyWhenCertain()
    {
        var sel = new[] { Tab(0, "PowerShell"), Tab(1, "my task", true) };
        Assert.True(FocusRules.IsLookingAt(Wt, new FocusState(1, "WindowsTerminal.exe", sel, null), 2, "my task"));
        var other = new[] { Tab(0, "my task"), Tab(1, "PowerShell", true) };
        Assert.False(FocusRules.IsLookingAt(Wt, new FocusState(1, "WindowsTerminal", other, null), 2, "my task"));
        var only = new[] { Tab(0, "PowerShell"), Tab(1, "✳ Claude Code", true) };
        Assert.True(FocusRules.IsLookingAt(Wt, new FocusState(1, "WindowsTerminal", only, null), 1, "zzz"));
        Assert.False(FocusRules.IsLookingAt(Wt, new FocusState(1, "WindowsTerminal", only, null), 2, "zzz"));
        Assert.False(FocusRules.IsLookingAt(Wt, new FocusState(1, "notepad", sel, null), 1, "my task"));
        Assert.True(FocusRules.IsLookingAt(new NavigationTarget.Console(9), new FocusState(1, "conhost", [], 9), 0));
        Assert.False(FocusRules.IsLookingAt(new NavigationTarget.Console(9), new FocusState(1, "conhost", [], 8), 0));
        foreach (var t in new NavigationTarget[] { new NavigationTarget.VsCode("x"), new NavigationTarget.Wsl("U", "s"), new NavigationTarget.App(1), NavigationTarget.None.Instance })
            Assert.False(FocusRules.IsLookingAt(t, new FocusState(1, "WindowsTerminal", sel, 1), 1, "my task"));
    }

    [Fact]
    public void IdleUserIsNeverLooking()
    {
        var sel = new[] { Tab(0, "my task", true) };
        Assert.True(FocusRules.IsLookingAt(Wt, new FocusState(59.9, "WindowsTerminal", sel, null), 1, "my task"));
        Assert.False(FocusRules.IsLookingAt(Wt, new FocusState(60, "WindowsTerminal", sel, null), 1, "my task"));
        Assert.False(FocusRules.IsLookingAt(new NavigationTarget.Console(9), new FocusState(120, "conhost", [], 9), 0));
    }

    [Fact]
    public void AnotherSessionsTaskSummaryMentioningTheNameIsNotLooking()
    {
        // Session A (folder "pinch") alerts while the user reads session B's tab, whose summary mentions "pinch".
        var tabs = new[] { Tab(0, "◑ fix pinch hook path", true), Tab(1, "✳ Claude Code") };
        Assert.False(FocusRules.IsLookingAt(Wt, new FocusState(1, "WindowsTerminal", tabs, null), 2, "pinch"));
        // The exact title (alone or after a glyph) still counts.
        Assert.True(FocusRules.IsLookingAt(Wt, new FocusState(1, "WindowsTerminal", [Tab(0, "✳ pinch", true), Tab(1, "◑ fix pinch")], null), 2, "pinch"));
        Assert.True(TerminalTabs.IsExactly("✳ Alpha", "alpha"));
        Assert.False(TerminalTabs.IsExactly("✳ Alpha reply", "alpha"));
        Assert.False(TerminalTabs.IsExactly("✳ Alpha", " "));
    }

    [Fact]
    public void OnlyTheConsoleThatHostsClaudeCounts()
    {
        // claude (1) runs in pwsh (2, window Y = 200), started from cmd (3, window X = 300) with "start pwsh".
        int[] chain = [1, 2, 3];
        long? WindowOf(int pid) => pid switch { 2 => 200, 3 => 300, _ => null };
        Assert.Equal(200, FocusRules.HostConsoleWindow(chain, WindowOf));
        Assert.True(FocusRules.IsHostConsoleInFront(200, chain, WindowOf));
        Assert.False(FocusRules.IsHostConsoleInFront(300, chain, WindowOf));
        Assert.False(FocusRules.IsHostConsoleInFront(0, chain, _ => null));
        Assert.False(FocusRules.IsHostConsoleInFront(300, chain, _ => null));
    }
}
