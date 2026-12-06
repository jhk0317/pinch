namespace Pinch.Core.Tests;

public class NavigationTests
{
    [Fact]
    public void ResolvesEachTerminal()
    {
        Assert.Equal(new NavigationTarget.Wsl("Ubuntu", "wt1"), NavigationTarget.Resolve(new Origin { WslDistro = "Ubuntu", WtSession = "wt1", ClaudePid = 5 }, "C:/x"));
        Assert.Equal(new NavigationTarget.Wsl("Ubuntu", null), NavigationTarget.Resolve(new Origin { WslDistro = "Ubuntu" }, null));
        Assert.Equal(new NavigationTarget.WindowsTerminal("wt1"), NavigationTarget.Resolve(new Origin { WtSession = "wt1", TermProgram = "vscode" }, "C:/x"));
        Assert.Equal(new NavigationTarget.VsCode("C:/proj"), NavigationTarget.Resolve(new Origin { TermProgram = "vscode", ClaudePid = 5 }, "C:/proj"));
        Assert.Equal(new NavigationTarget.VsCode("C:/proj"), NavigationTarget.Resolve(new Origin { Entrypoint = "claude-vscode" }, "C:/proj"));
        Assert.Equal(new NavigationTarget.Console(7), NavigationTarget.Resolve(new Origin { ClaudePid = 7, Entrypoint = "cli" }, "C:/x"));
        Assert.Equal(new NavigationTarget.App(7), NavigationTarget.Resolve(new Origin { ClaudePid = 7, TermProgram = "JetBrains-JediTerm" }, "C:/x"));
        Assert.Equal(NavigationTarget.None.Instance, NavigationTarget.Resolve(new Origin(), "C:/x"));
    }

    static TabInfo Tab(int i, string title, bool sel = false) => new(1, i, title, sel);

    [Fact]
    public void TabMatchSelectsOnlyOnSingleMatch()
    {
        var tabs = new[] { Tab(0, "PowerShell"), Tab(1, "✳ Claude Code"), Tab(2, "fix login bug") };
        Assert.Equal(2, TerminalTabs.Pick(tabs, "fix login")!.Index);
        Assert.Equal(1, TerminalTabs.Pick(tabs, "other")!.Index);          // single Claude-titled tab
        var two = new[] { Tab(0, "✳ Claude Code"), Tab(1, "⠋ Claude Code") };
        Assert.Null(TerminalTabs.Pick(two, "other"));
        var dup = new[] { Tab(0, "fix login a"), Tab(1, "fix login b") };
        Assert.Null(TerminalTabs.Pick(dup, "fix login"));
        Assert.Null(TerminalTabs.Pick([Tab(0, "PowerShell")], "x"));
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
}
