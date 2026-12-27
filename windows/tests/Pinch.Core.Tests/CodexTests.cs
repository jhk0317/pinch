using System.Text;
using System.Text.Json.Nodes;
using Pinch.Core.Tests.Vectors;

namespace Pinch.Core.Tests;

/// <summary>Port of <c>CodexTests.swift</c>, with Windows paths and terminals.</summary>
public sealed class CodexTests : IDisposable
{
    const string Helper = @"C:\Users\홍 길동\AppData\Local\Pinch\bin\notifier-hook.exe";
    static readonly string Command = HookInstaller.CodexCommand(Helper);
    static readonly DateTimeOffset Now = UnixTime.FromSeconds(1_798_297_000);
    readonly string folder = Directory.CreateTempSubdirectory("pinch-codex-").FullName;

    public void Dispose() => Directory.Delete(folder, recursive: true);

    static DateTimeOffset At(double seconds) => UnixTime.FromSeconds(seconds);

    string Transcript(string source, string originator = "x")
    {
        var path = Path.Combine(folder, Guid.NewGuid().ToString("N") + ".jsonl");
        var meta = new JsonObject
        {
            ["type"] = "session_meta",
            ["payload"] = new JsonObject { ["originator"] = originator, ["source"] = source, ["base_instructions"] = new JsonObject { ["text"] = new string('a', 60_000) } },
        };
        File.WriteAllText(path, meta.ToJsonString() + "\n{}\n");
        return path;
    }

    HookEvent Event(string name, string source = "cli", double ts = 100, string extra = "")
    {
        var payload = $$"""{"session_id":"s","transcript_path":{{JsonValue.Create(Transcript(source)).ToJsonString()}},"cwd":"C:\\w\\api","hook_event_name":"{{name}}"{{extra}}}""";
        return HookPayload.MakeEvent(Encoding.UTF8.GetBytes(payload),
            new Dictionary<string, string> { ["CLAUDE_CODE_ENTRYPOINT"] = "sdk-cli", ["CLAUDE_PROJECT_DIR"] = @"C:\elsewhere", ["WT_SESSION"] = "tab" },
            claudePid: 7, tty: null, At(ts), Agent.Codex);
    }

    // MARK: events and sessions

    [Fact]
    public void ACodexHookIgnoresTheClaudeSessionItWasStartedIn()
    {
        var e = Event("UserPromptSubmit", extra: ""","prompt":"fix it" """);
        Assert.Equal((Agent.Codex, null, "codex-cli", "tab"), (e.Agent, e.ProjectDir, e.Origin.Entrypoint, e.Origin.WtSession));
        var store = new SessionStore();
        store.Apply(e, 5);
        Assert.Equal((Agent.Codex, "api"), (store.Sessions["s"].Agent, store.Sessions["s"].FolderName));
    }

    [Fact]
    public void CodexExecNeverAlerts()
    {
        var store = new SessionStore();
        Assert.Empty(store.Apply(Event("Stop", source: "exec"), 5));
        Assert.Empty(store.Sessions);
    }

    [Fact]
    public void ACodexTurnEndsWaitsAndIsInterrupted()
    {
        var store = new SessionStore();
        store.Apply(Event("UserPromptSubmit", extra: ""","prompt":"go" """), 5);
        Assert.Contains(new StoreEffect.Raise("s", AlertKind.Waiting, At(106)), store.Apply(Event("PermissionRequest", ts: 101, extra: ""","tool_name":"Bash" """), 5));
        Assert.Equal([new StoreEffect.Retract("s")], store.Apply(Event("Interrupt", ts: 102), 5));
        Assert.Equal(SessionState.Idle, store.Sessions["s"].State);
        Assert.Equal([new StoreEffect.Raise("s", AlertKind.Done, At(103))], store.Apply(Event("Stop", ts: 103), 5));
    }

    [Fact]
    public void AnUnreadableTranscriptStillGivesAnEvent()
    {
        var e = HookPayload.MakeEvent("""{"session_id":"s","hook_event_name":"Stop","transcript_path":null,"cwd":"C:\\w"}"""u8, new Dictionary<string, string>(), 1, null, Now, Agent.Codex);
        Assert.Null(e.Origin.Entrypoint);
        Assert.True(Interactivity.IsInteractive(e.Origin));
    }

    /// <summary>Codex keeps the transcript open for writing while the hook reads it.</summary>
    [Fact]
    public void ATranscriptInUseIsRead()
    {
        var path = Transcript("cli");
        using var writer = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
        Assert.Equal("codex-cli", CodexTranscript.Entrypoint(path));
    }

    [Fact]
    public void ATerminalSessionBehindTheServerIsStillATerminals()
    {
        Assert.Equal("codex-cli", CodexTranscript.Entrypoint(Transcript("vscode", "codex-tui")));
        Assert.Equal("codex-vscode", CodexTranscript.Entrypoint(Transcript("vscode", "codex_vscode")));
    }

    [Fact]
    public void CodexTitlesComeFromTheIndex()
    {
        const string index = """
            {"id":"a","thread_name":"old"}
            {"id":"b","thread_name":"other a"}
            {"id":"a","thread_name":"Fix  the login"}
            {"id":"a","thread_name":" "}
            """;
        Assert.Equal("Fix the login", CodexIndex.Title("a", index));
        Assert.Null(CodexIndex.Title("c", index));
    }

    [Fact]
    public void AHookFromBeforeTheEndArrivingLateDoesntRestartTheTurn()
    {
        var store = new SessionStore();
        store.Apply(Event("Stop", ts: 100, extra: ""","turn_id":"t1" """), 5);
        Assert.Empty(store.Apply(Event("UserPromptSubmit", ts: 100.2, extra: ""","turn_id":"t1" """), 5));
        Assert.Equal(SessionState.Done, store.Sessions["s"].State);
        store.Apply(Event("PreToolUse", ts: 104, extra: ""","turn_id":"t1" """), 5);   // a Stop hook kept it going
        Assert.Equal(SessionState.Working, store.Sessions["s"].State);
        store.Apply(Event("Stop", ts: 105, extra: ""","turn_id":"t1" """), 5);
        store.Apply(Event("UserPromptSubmit", ts: 105.1, extra: ""","turn_id":"t2" """), 5);
        Assert.Equal(SessionState.Working, store.Sessions["s"].State);
    }

    // MARK: saved files

    [Fact]
    public void FilesFromBeforeCodexAreClaudes()
    {
        var snapshot = Snapshot.Load(Path.Combine(VectorFile.Directory, "..", "..", "Tests", "NotifierCoreTests", "Fixtures", "state-v0.1.0.json"))!;
        Assert.All(snapshot.Store.Sessions.Values, s => Assert.Equal(Agent.Claude, s.Agent));
        Assert.Empty(snapshot.CodexAttention.Lines);
        var old = AppPreferences.FromJson("""{"onboardingDone":true}"""u8);
        Assert.Equal([Agent.Claude], old.Agents);
        Assert.Equal(MenuBarLayout.SideBySide, old.MenuBarLayout);
        Assert.Equal([Agent.Codex], AppPreferences.FromJson("""{"agents":["codex","later-tool"]}"""u8).Agents);
        Assert.Equal([Agent.Claude], AppPreferences.FromJson("""{"agents":["later-tool"]}"""u8).Agents);
    }

    [Fact]
    public void CodexStateIsSaved()
    {
        var store = new SessionStore();
        store.Apply(Event("Stop"), 5);
        var codex = new AttentionCenter();
        codex.Handle([new StoreEffect.Raise("s", AlertKind.Done, At(100))], new AppPreferences(), At(101), false, false, _ => false);
        var path = Path.Combine(folder, "state.json");
        new Snapshot(store, new AttentionCenter(), codexAttention: codex, codexLastEventAt: At(100)).Save(path);
        var loaded = Snapshot.Load(path)!;
        Assert.Equal(Agent.Codex, loaded.Store.Sessions["s"].Agent);
        Assert.Equal(["s"], loaded.CodexAttention.Lines.Select(l => l.SessionId));
        Assert.Empty(loaded.Attention.Lines);
        Assert.Equal(At(100), loaded.CodexLastEventAt);
    }

    [Fact]
    public void TheLastToolStays()
    {
        var prefs = new AppPreferences();
        prefs.SetAgent(Agent.Codex, used: true);
        Assert.Equal([Agent.Claude, Agent.Codex], prefs.Agents);
        prefs.SetAgent(Agent.Claude, used: false);
        prefs.SetAgent(Agent.Codex, used: false);
        Assert.Equal([Agent.Codex], prefs.Agents);
        Assert.Equal([Agent.Codex], AppPreferences.FromJson(Encoding.UTF8.GetBytes(prefs.ToJson())).Agents);
    }

    [Fact]
    public void AnUnknownMenuBarLayoutKeepsTheOtherSettings()
    {
        var prefs = AppPreferences.FromJson("""{"menuBarLayout":"separate","soundEnabled":false,"agents":["claude","codex"]}"""u8);
        Assert.Equal(MenuBarLayout.SideBySide, prefs.MenuBarLayout);
        Assert.False(prefs.SoundEnabled);
        Assert.Equal([Agent.Claude, Agent.Codex], prefs.Agents);
        prefs.MenuBarLayout = MenuBarLayout.CodexOnly;
        Assert.Equal(MenuBarLayout.CodexOnly, AppPreferences.FromJson(Encoding.UTF8.GetBytes(prefs.ToJson())).MenuBarLayout);
    }

    [Fact]
    public void CodexHomeIsTheChosenFolderOrTheUsers()
    {
        Assert.Equal(@"C:\Users\me\.codex", CodexConfig.Home(null, @"C:\Users\me"));
        Assert.Equal(@"D:\codex", CodexConfig.Home(@"D:\codex\", @"C:\Users\me"));
        Assert.Equal(@"C:\Users\me/work", CodexConfig.Home("~/work", @"C:\Users\me"));
    }

    // MARK: hooks.json

    /// <summary>Codex trusts a hook by its exact definition: changing this makes everyone trust Pinch again.</summary>
    [Fact]
    public void TheCodexCommandNeverChanges() => Assert.Equal(
        """cmd /c if exist "C:/Users/홍 길동/AppData/Local/Pinch/bin/notifier-hook.exe" "C:/Users/홍 길동/AppData/Local/Pinch/bin/notifier-hook.exe" codex""", Command);

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("""{"hooks": {"Stop": [{"hooks": [{"type": "command", "command": "say done"}]}]}}""")]
    public void CodexHooksGoInAndOutOfHooksJson(string? original)
    {
        var installed = HookInstaller.InstallCodex(original, Command);
        Assert.True(HookInstaller.IsInstalled(installed, Command, Agent.Codex));
        Assert.Equal(HookHealth.Ok, HealthCheck.Evaluate(installed, Command, Agent.Codex));
        Assert.Equal(installed, HookInstaller.InstallCodex(installed, Command));
        var removed = HookInstaller.Uninstall(installed, HookInstaller.WindowsCommand(Helper));
        Assert.Equal(OrderedJson.Serialize(HookInstaller.Load(original)), removed);
    }

    [Fact]
    public void CodexsLastEventsAreShortAndSessionEndIsNotAsync()
    {
        var hooks = JsonNode.Parse(HookInstaller.InstallCodex(null, Command))!["hooks"]!.AsObject();
        Assert.Equal(HookInstaller.CodexEvents.Order(), hooks.Select(h => h.Key).Order());
        foreach (var (name, groups) in hooks)
        {
            var group = Assert.Single(groups!.AsArray())!.AsObject();
            Assert.False(group.ContainsKey("matcher"));
            var entry = Assert.Single(group["hooks"]!.AsArray())!;
            Assert.Equal(name == "SessionEnd" ? null : true, (bool?)entry["async"]);
            Assert.Equal(name is "SessionEnd" or "Interrupt" ? 3 : 10, (int)entry["timeout"]!);
        }
    }

    // MARK: menu bar

    [Fact]
    public void TheMenuBarShowsOnlyTheToolsInUse()
    {
        foreach (var layout in Enum.GetValues<MenuBarLayout>())
        {
            Assert.Equal([Agent.Codex], MenuBarPlan.Shown(layout, [Agent.Codex], Agent.Claude));
            Assert.Equal([Agent.Claude], MenuBarPlan.Shown(layout, [Agent.Claude], null));
        }
        Agent[] both = [Agent.Codex, Agent.Claude];
        Assert.Equal([Agent.Claude, Agent.Codex], MenuBarPlan.Shown(MenuBarLayout.SideBySide, both, null));
        Assert.Equal([Agent.Codex], MenuBarPlan.Shown(MenuBarLayout.Latest, both, Agent.Codex));
        Assert.Equal([Agent.Claude], MenuBarPlan.Shown(MenuBarLayout.Latest, both, null));
        Assert.Equal([Agent.Claude], MenuBarPlan.Shown(MenuBarLayout.ClaudeOnly, both, Agent.Codex));
        Assert.Equal([Agent.Codex], MenuBarPlan.Shown(MenuBarLayout.CodexOnly, both, Agent.Claude));
    }

    [Fact]
    public void TheLatestToolIsTheNewestAlertsElseTheLastActive()
    {
        var store = new SessionStore();
        store.Apply(Event("Stop", ts: 50), 5);
        store.Apply(new HookEvent { Ts = 60, Event = "Stop", SessionId = "c", Origin = new Origin() }, 5);
        Assert.Equal(Agent.Claude, MenuBarPlan.Latest(null, store.Sessions.Values));
        Assert.Equal(Agent.Codex, MenuBarPlan.Latest(Agent.Codex, store.Sessions.Values));
    }

    /// <summary>Screens in DIPs, y growing down, the taskbar at the bottom.</summary>
    [Theory]
    [InlineData(10), InlineData(1200), InlineData(2000), InlineData(2540)]
    public void BothCharactersLandSideBySideOnScreen(double x)
    {
        RectD screen = new(0, 0, 2560, 1440), work = new(0, 0, 2560, 1392);
        RectD lead = new(x, 1406, 32, 20), own = new(Math.Min(x + 60, 2536), 1406, 20, 20);
        var clawd = TaskbarGeometry.Compute(screen, work, lead, paired: Agent.Claude, lead: lead);
        var codex = TaskbarGeometry.Compute(screen, work, own, TaskbarGeometry.CodexLandedSize, Agent.Codex, lead);
        RectD OnScreen(TaskbarGeometry g, RectD r) => new(r.X + g.Panel.X, r.Y + g.Panel.Y, r.Width, r.Height);
        RectD a = OnScreen(clawd, clawd.SpriteRect), b = OnScreen(codex, codex.SpriteRect);
        Assert.InRange(b.Left - a.Right, 0.1, 20);
        Assert.Equal((a.Bottom, a.Height), (b.Bottom, b.Height));
        Assert.True(a.Left >= 0 && b.Right <= 2560);
        Assert.Equal(own.MidX, codex.Panel.X + codex.Start.X);
        Assert.True(codex.Panel.Left <= own.Left && codex.Panel.Right >= Math.Min(own.Right, 2560));
        var pair = clawd.PairRect;
        Assert.Equal(b.Right, OnScreen(clawd, pair).Right, 6);
        var size = new SizeD(300, 40);
        var origin = clawd.BubbleOrigin(size, pair);
        Assert.True(origin.X + size.Width <= pair.Left || origin.X >= pair.Right);
        Assert.True(origin.X >= 0 && origin.X + size.Width <= clawd.Panel.Width);
    }

    [Fact]
    public void AloneNothingMoves()
    {
        RectD screen = new(0, 0, 1920, 1080), work = new(0, 0, 1920, 1032), widget = new(1500, 1046, 32, 20);
        Assert.Equal(TaskbarGeometry.Compute(screen, work, widget), TaskbarGeometry.Compute(screen, work, widget, TaskbarGeometry.LandedSize, null, new RectD(3, 3, 3, 3)));
    }

    /// <summary>Codex's art is 16×16 where Clawd's is 16×10: about as tall as Clawd at every display scale, in whole pixels.</summary>
    [Theory]
    [InlineData(1.0), InlineData(1.25), InlineData(1.5), InlineData(1.75), InlineData(2.0)]
    public void CodexIsAboutAsTallAsClawdInWholePixels(double scale)
    {
        CharacterLook clawd = CharacterLook.Of(Agent.Claude), codex = CharacterLook.Of(Agent.Codex);
        foreach (var (a, b) in new[] { (clawd.Taskbar(16, 10, scale), codex.Taskbar(16, 16, scale)), (clawd.Landed(16, 10, scale), codex.Landed(16, 16, scale)) })
        {
            Assert.Equal(0, b.Width * scale / 16 % 1, 6);
            Assert.InRange(b.Height / a.Height, 0.79, 1.21);
        }
        Assert.True(WidgetLayout.SlotHeight(codex.Taskbar(16, 16, scale).Height) <= WidgetLayout.MaxHeight);
        Assert.Equal((WidgetLayout.TaskbarSpriteSize(16, 10, scale), TaskbarGeometry.LandedSize), (clawd.Taskbar(16, 10, scale), clawd.LandedSize));
    }

    [Fact]
    public void TheWidgetIsAsWideAsItsCharactersAndTheirUsage()
    {
        WidgetCharacter clawd = new(32, 150, 40), codex = new(24, 140, 50), quiet = new(24, null, null);
        double pad = 2 * WidgetLayout.Padding, gap = WidgetLayout.Gap, pair = WidgetLayout.PairGap;
        Assert.Equal(new WidgetWidths(pad + 32 + gap + 150, pad + 32 + gap + 40, pad + 32), WidgetLayout.Widths([clawd]));
        Assert.Equal(new WidgetWidths(pad + 32 + 24 + pair + 2 * gap + 290, pad + 32 + 24 + pair + 2 * gap + 90, pad + 32 + 24 + pair), WidgetLayout.Widths([clawd, codex]));
        Assert.Equal(pad + 32 + 24 + pair + gap + 150, WidgetLayout.Widths([clawd, quiet]).Detailed);
    }

    // MARK: the character

    static Skin LoadSkin(string name) => Skin.Load(Path.Combine(VectorFile.Directory, "..", "..", "Resources", "Skins", name, "skin.json"));

    [Fact]
    public void CodexCanDoEveryMoveClawdCan()
    {
        Skin clawd = LoadSkin("clawd"), codex = LoadSkin("codex");
        Assert.Equal((16, 16), (codex.Width, codex.Height));
        foreach (var body in new[] { "idle", "blink", "lookLeft", "lookRight", "typeA", "typeB", "sleep", "worried" })
            Assert.Equal(codex.Width * codex.Height * 4, codex.Rgba(body).Length);
        foreach (var motion in new[] { ClawdMotions.ScreenIdle, ClawdMotions.Cheer(3, 1), ClawdMotions.Wait, ClawdMotions.Wave(Gaze.Left), ClawdMotions.Wave(Gaze.Right),
            ClawdMotions.Bow, ClawdMotions.Doze, ClawdMotions.Startled, ClawdMotions.Dance })
        {
            foreach (var step in motion.Steps) Assert.True(codex.HasStageFrame(step.Frame), step.Frame);
            foreach (var hat in new[] { Hat.Nightcap, Hat.Santa })
                Assert.Equal(motion.Wearing(hat, clawd.HasStageFrame).Steps, motion.Wearing(hat, codex.HasStageFrame).Steps);
        }
    }
}
