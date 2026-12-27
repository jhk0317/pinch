using System.Diagnostics;

namespace Pinch.Core.Tests;

/// <summary>
/// The terminal a Codex session shows in. Codex's shared server runs the hooks with the environment of the terminal that
/// first started it (seen on Windows with Codex 0.180.0, 2026-12-27: two tabs, both events with the first one's WT_SESSION).
/// </summary>
[Collection(ChildProcessTests.Name)]   // starts a ping, which HelperTests counts
public class CodexTerminalTests
{
    static TerminalProcess Terminal(int pid, string cwd, string? tab = null) =>
        new(pid, cwd, tab is null ? new Dictionary<string, string>() : new Dictionary<string, string> { ["WT_SESSION"] = tab });

    static readonly Origin Server = new() { WtSession = "first", Entrypoint = "codex-cli", ClaudePid = 900, ViaServer = true };

    static Origin Resolve(Origin origin, TerminalProcess[] terminals, int[]? claimed = null, Origin? known = null, string cwd = @"C:\w\api") =>
        CodexTerminal.Resolve(origin, cwd, terminals, new HashSet<int>(claimed ?? []), known);

    [Fact]
    public void ASessionOfTheSharedServerGoesToItsOwnTerminal()
    {
        var found = Resolve(Server, [Terminal(1, @"C:\w\web", "first"), Terminal(2, @"c:\W\api\", "second")]);
        Assert.Equal(new Origin { WtSession = "second", Entrypoint = "codex-cli", ClaudePid = 2 }, found);
        Assert.Equal(new NavigationTarget.WindowsTerminal("second"), NavigationTarget.Resolve(found, @"C:\w\api"));
        var direct = Server with { ViaServer = null };
        Assert.Equal(direct, Resolve(direct, []));
    }

    [Fact]
    public void AKnownTerminalIsKept()
    {
        TerminalProcess[] two = [Terminal(1, @"C:\w\api", "a"), Terminal(2, @"C:\w\api", "b")];
        var known = new Origin { WtSession = "b", Entrypoint = "codex-cli", ClaudePid = 2 };
        Assert.Equal(known, Resolve(Server, two, known: known));
        Assert.Equal(1, Resolve(Server, two, claimed: [2]).ClaudePid);
        // `/new` in the only terminal here: it moved on to this session.
        Assert.Equal(1, Resolve(Server, [two[0]], claimed: [1]).ClaudePid);
    }

    /// <summary>The server lives on after a terminal is closed and still reports the end of its turn.</summary>
    [Fact]
    public void AClosedTerminalsSessionKeepsTheProcessThatIsGone()
    {
        var known = new Origin { WtSession = "b", Entrypoint = "codex-cli", ClaudePid = 2 };
        Assert.Equal(known, Resolve(Server, [], known: known));
    }

    /// <summary>A terminal killed in the middle of a turn: the server finishes the turn after the session was pruned (seen 2026-12-27).</summary>
    [Fact]
    public void TheEndOfATurnNobodyShowsDoesNotBringItsSessionBack()
    {
        static HookEvent E(string name, Origin origin) => new() { Ts = 1, Event = name, SessionId = "s", Cwd = @"C:\w\api", Agent = Agent.Codex, Origin = origin };
        TerminalProcess[] elsewhere = [Terminal(1, @"C:\w\web")];
        Assert.True(CodexTerminal.IsLeftover(E("Stop", Server), known: false, elsewhere));
        Assert.True(CodexTerminal.IsLeftover(E("PermissionRequest", Server), known: false, []));
        Assert.False(CodexTerminal.IsLeftover(E("Stop", Server), known: true, elsewhere));
        Assert.False(CodexTerminal.IsLeftover(E("Stop", Server), known: false, [Terminal(1, @"c:\w\api\")]));   // Pinch started in the middle of a turn
        // Somebody is typing, wherever that is; VS Code and the Codex app show their own sessions.
        Assert.False(CodexTerminal.IsLeftover(E("SessionStart", Server), known: false, []));
        Assert.False(CodexTerminal.IsLeftover(E("UserPromptSubmit", Server), known: false, []));
        Assert.False(CodexTerminal.IsLeftover(E("Stop", Server with { Entrypoint = "codex-desktop" }), known: false, []));
        Assert.False(CodexTerminal.IsLeftover(E("Stop", Server with { ViaServer = null }), known: false, []));
    }

    [Fact]
    public void SeveralTerminalsInTheFolderAreNotGuessedBetween()
    {
        var inTerminal = Resolve(Server, [Terminal(1, @"C:\w\api", "a"), Terminal(2, @"C:\w\api", "b")]);
        Assert.Equal((900, true), (inTerminal.ClaudePid, inTerminal.ViaServer));
        Assert.IsType<NavigationTarget.WindowsTerminal>(NavigationTarget.Resolve(inTerminal, @"C:\w\api"));   // its tab is picked by title
        // Consoles, or none at all: the server's own ancestors are another session's.
        foreach (var terminals in new TerminalProcess[][] { [Terminal(1, @"C:\w\api"), Terminal(2, @"C:\w\api")], [] })
            Assert.Equal(NavigationTarget.None.Instance, NavigationTarget.Resolve(Resolve(Server, terminals), @"C:\w\api"));
    }

    [Fact]
    public void AnEditorsOwnServerIsNotATerminals()
    {
        var code = Resolve(Server with { Entrypoint = "codex-vscode" }, [Terminal(1, @"C:\w\api", "a")]);
        Assert.Equal(new NavigationTarget.VsCode(@"C:\w\api"), NavigationTarget.Resolve(code, @"C:\w\api"));
        Assert.Equal("VS Code", AppLabel.For(code));
        var app = Resolve(Server with { Entrypoint = "codex-desktop" }, [Terminal(1, @"C:\w\api", "a")]);
        Assert.Equal(new NavigationTarget.App(900), NavigationTarget.Resolve(app, @"C:\w\api"));
        Assert.Equal("Codex", AppLabel.For(app));
    }

    [Fact]
    public void APlainConsoleIsFoundLikeClaudes() =>
        Assert.Equal(new NavigationTarget.Console(2), NavigationTarget.Resolve(new Origin { Entrypoint = "codex-cli", ClaudePid = 2 }, @"C:\w\api"));

    // MARK: tabs

    static TabInfo Tab(int index, string title, bool selected = false) => new(0, index, title, selected);

    /// <summary>Codex titles its tab "name | folder", with a braille spinner or "[ ! ] Action Required | " in front.</summary>
    [Theory]
    [InlineData("fix login | api")]
    [InlineData("⠹ fix login | api")]
    [InlineData("[ ! ] Action Required | fix login | api")]
    [InlineData("[ . ] Action Required | fix login | api")]
    public void ACodexTabIsFoundByItsThreadAndFolder(string title)
    {
        var store = new SessionStore();
        store.Apply(new HookEvent { Ts = 1, Event = "Stop", SessionId = "s", Cwd = @"C:\w\api", Agent = Agent.Codex, Origin = Server }, 5);
        Assert.Empty(store.TabNames("s"));   // the folder alone could be any tab
        store.SetAiTitle("fix login", "s");
        TabInfo[] tabs = [Tab(0, "api"), Tab(1, title), Tab(2, "fix login too | api")];
        Assert.Equal(1, TerminalTabs.PickByName(tabs, store.TabNames("s"))?.Index);
    }

    [Fact]
    public void ACodexTabIsNeverTakenForClaudes()
    {
        Assert.False(TerminalTabs.IsClaudeTitle("⠹ fix login | api"));
        Assert.True(TerminalTabs.IsClaudeTitle("⠹ fix login"));
        Assert.Equal(1, TerminalTabs.Pick([Tab(0, "⠹ fix login | api"), Tab(1, "✳ Claude Code")], "other")?.Index);
    }

    // MARK: processes

    [Fact]
    public void AProcesssFolderArgumentsAndEnvironmentAreRead()
    {
        if (!OperatingSystem.IsWindows()) return;
        var folder = Path.TrimEndingDirectorySeparator(Path.GetTempPath());
        var start = new ProcessStartInfo("ping.exe") { WorkingDirectory = folder, UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true };
        foreach (var argument in new[] { "-n", "20", "127.0.0.1" }) start.ArgumentList.Add(argument);
        start.Environment["PINCH_TEST"] = "홍 길동=1";
        using var process = Process.Start(start)!;
        try
        {
            // Its folder can't be read for a moment while it starts (1 in 600, 2026-12-27).
            ProcessDetails? details = null;
            SpinWait.SpinUntil(() => (details = ProcessDetails.Read(process.Id))?.Folder is not null, TimeSpan.FromSeconds(2));
            Assert.NotNull(details);
            Assert.Equal(["-n", "20", "127.0.0.1"], details.Arguments);
            Assert.Equal(folder, Path.TrimEndingDirectorySeparator(details.Folder!), ignoreCase: true);
            Assert.Equal("홍 길동=1", details.Environment["PINCH_TEST"]);
        }
        finally { process.Kill(); }
        Assert.Null(ProcessDetails.Read(0));
    }

    [Theory]
    [InlineData(new string[0], true)]
    [InlineData(new[] { "resume", "--last" }, true)]
    [InlineData(new[] { "explain the app-server" }, true)]
    [InlineData(new[] { "app-server", "--listen", "unix://" }, false)]
    [InlineData(new[] { "exec", "hi" }, false)]
    [InlineData(new[] { "-c", "x=1", "mcp-server" }, false)]
    public void OnlyInteractiveCodexsAreTerminals(string[] arguments, bool terminal) => Assert.Equal(terminal, CodexTerminal.IsInteractive(arguments));
}
