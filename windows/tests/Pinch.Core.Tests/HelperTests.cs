using System.Diagnostics;
using System.Text;
using Pinch.Hook;

namespace Pinch.Core.Tests;

/// <summary>notifier-hook.exe's two modes, run in-process with injected stdin, environment and paths.</summary>
/// <summary>Shares a collection with the other tests that start <c>ping</c>/<c>sleep</c>: xUnit runs collections in
/// parallel, and <see cref="HelperTests.PreviousCommandIsKilledWithItsChildren"/> counts every new process with that name.</summary>
[Collection(ChildProcessTests.Name)]
public sealed class HelperTests : IDisposable
{
    readonly string root = Directory.CreateTempSubdirectory("pinch-helper-").FullName;
    static readonly DateTimeOffset Now = UnixTime.FromSeconds(1_795_877_716.5);

    public void Dispose() => Directory.Delete(root, recursive: true);

    static string Fixture(string name)
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, "Tests", "NotifierCoreTests", "Fixtures", name);
            if (File.Exists(candidate)) return candidate;
        }
        throw new FileNotFoundException(name);
    }

    (int Code, string Out) Run(string[] args, byte[] stdin, Dictionary<string, string>? env = null, string? exe = null)
    {
        env ??= new() { [AppPaths.RootOverrideKey] = root };
        var output = new StringWriter();
        var code = Helper.Run(args, new MemoryStream(stdin), output, env, exe, Now, TimeSpan.FromSeconds(3));
        return (code, output.ToString());
    }

    string[] Events(string dataRoot) =>
        Directory.Exists(Path.Combine(dataRoot, "events")) ? Directory.GetFiles(Path.Combine(dataRoot, "events"), "*.json") : [];

    [Fact]
    public void HookModeWritesOneEvent()
    {
        var (code, output) = Run([], File.ReadAllBytes(Fixture("payload-stop.json")));
        Assert.Equal(0, code);
        Assert.Equal("", output);
        var e = Assert.Single(new EventSpool(Path.Combine(root, "events")).Drain());
        Assert.Equal("Stop", e.Event);
        Assert.Equal(2, e.BackgroundTaskCount);
    }

    /// <summary><c>notifier-hook codex</c>, even inside a Claude Code session whose variables it inherits.</summary>
    [Fact]
    public void CodexModeWritesACodexEvent()
    {
        var env = new Dictionary<string, string> { [AppPaths.RootOverrideKey] = root, ["CLAUDE_PID"] = "4242", ["CLAUDE_CODE_ENTRYPOINT"] = "sdk-cli" };
        var (code, output) = Run(["codex"], """{"session_id":"s","hook_event_name":"Stop","turn_id":"t","cwd":"C:\\w"}"""u8.ToArray(), env);
        Assert.Equal((0, ""), (code, output));
        var e = Assert.Single(new EventSpool(Path.Combine(root, "events")).Drain());
        Assert.Equal((Agent.Codex, "t", null), (e.Agent, e.TurnId, e.Origin.Entrypoint));
        Assert.NotEqual(4242, e.Origin.ClaudePid);
    }

    static byte[] WithBom(byte[] bytes) => [0xEF, 0xBB, 0xBF, .. bytes];

    [Fact]
    public void HookModeAcceptsALeadingBom()
    {
        var (code, _) = Run([], WithBom(File.ReadAllBytes(Fixture("payload-stop.json"))));
        Assert.Equal(0, code);
        Assert.Equal("Stop", Assert.Single(new EventSpool(Path.Combine(root, "events")).Drain()).Event);
    }

    [Fact]
    public void StatusLineAcceptsALeadingBom()
    {
        var (code, output) = Run(["statusline"], WithBom(StatusInput(42, 18)));
        Assert.Equal(0, code);
        Assert.Contains("Session 42%", output);
        Assert.Equal(42, UsageReading.FromJson(File.ReadAllBytes(Path.Combine(root, "usage.json")))!.Session!.UsedPercentage);
    }

    [Fact]
    public void HelperSurvivesBadInput()
    {
        foreach (var input in new[] { "", "not json", new string('a', 5_000_000) })
            Assert.Equal(0, Run([], Encoding.UTF8.GetBytes(input)).Code);
        Assert.Empty(Events(root));
        // A data folder that can't be created (a file is in the way): still exit 0, nothing written.
        var blocked = Path.Combine(root, "blocked");
        File.WriteAllText(blocked, "a file, not a folder");
        var env = new Dictionary<string, string> { [AppPaths.RootOverrideKey] = blocked };
        Assert.Equal(0, Run([], File.ReadAllBytes(Fixture("payload-stop.json")), env).Code);
        Assert.Equal(0, Run(["statusline"], Encoding.UTF8.GetBytes("""{"rate_limits":{"five_hour":{"used_percentage":5,"resets_at":1795890000}}}"""), env).Code);
        Assert.True(File.Exists(blocked));
    }

    static byte[] StatusInput(double session, double weekly, string from = "s1") => Encoding.UTF8.GetBytes(
        "{\"session_id\":\"" + from + "\",\"rate_limits\":{\"five_hour\":{\"used_percentage\":" + session.ToString(System.Globalization.CultureInfo.InvariantCulture)
        + ",\"resets_at\":1795890000},\"seven_day\":{\"used_percentage\":" + weekly.ToString(System.Globalization.CultureInfo.InvariantCulture)
        + ",\"resets_at\":1796400000}}}");

    [Fact]
    public void StatusLineMergesAndPrintsOurLine()
    {
        var (code, output) = Run(["statusline"], StatusInput(42, 18));
        Assert.Equal(0, code);
        Assert.Equal("\u001b[2mSession 42%\u001b[0m\u001b[2m · \u001b[0m\u001b[2mWeekly 18%\u001b[0m", output);
        var saved = UsageReading.FromJson(File.ReadAllBytes(Path.Combine(root, "usage.json")))!;
        Assert.Equal(42, saved.Session!.UsedPercentage);
    }

    [Fact]
    public void StatusLineTakesLowerUsageButNotAnOldSessionsNumbers()
    {
        double Weekly() => UsageReading.FromJson(File.ReadAllBytes(Path.Combine(root, "usage.json")))!.Weekly!.UsedPercentage;
        Run(["statusline"], StatusInput(42, 22, "old"));
        Assert.Contains("Weekly 11%", Run(["statusline"], StatusInput(1, 11, "new")).Out);   // it dropped within the week
        Assert.Equal(11, Weekly());
        Assert.Contains("Weekly 11%", Run(["statusline"], StatusInput(42, 22, "old")).Out);   // still open, no new response
        Assert.Equal(11, Weekly());
    }

    [Fact]
    public void ALockedUsageFileStillPrintsTheLineAndKeepsTheFile()
    {
        // Several sessions' status lines run at once; on Windows a file being replaced can't be opened.
        Run(["statusline"], StatusInput(60, 18));
        var path = Path.Combine(root, "usage.json");
        var before = File.ReadAllBytes(path);
        using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            var (code, output) = Run(["statusline"], StatusInput(42, 18));
            Assert.Equal(0, code);
            Assert.Contains("42%", output);   // from what Claude Code just sent
        }
        Assert.Equal(before, File.ReadAllBytes(path));   // 60% was not overwritten by an unmerged 42%
    }

    static string Carried(string command) =>
        Convert.ToBase64String(Encoding.UTF8.GetBytes(OrderedJson.Serialize(new System.Text.Json.Nodes.JsonObject { ["type"] = "command", ["command"] = command })));

    [Fact]
    public void StatusLineChainsPreviousCommand()
    {
        var (code, output) = Run(["statusline", Carried("echo my-line")], StatusInput(42, 18));
        Assert.Equal(0, code);
        Assert.Equal("my-line", output);   // theirs alone unless asked to add ours under it
        File.WriteAllText(Path.Combine(root, "statusline.json"), """{"appendToPrevious": true}""");
        Assert.Equal("my-line\n\u001b[2mSession 42%\u001b[0m\u001b[2m · \u001b[0m\u001b[2mWeekly 18%\u001b[0m", Run(["statusline", Carried("echo my-line")], StatusInput(42, 18)).Out);
    }

    [Fact]
    public void RootFromHelperPathWithSpacesAndHangul()
    {
        var home = Path.Combine(root, "홍 길동", "AppData", "Local", "Pinch");
        var exe = Path.Combine(home, "bin", AppPaths.HelperFileName);
        Directory.CreateDirectory(Path.GetDirectoryName(exe)!);
        var (code, _) = Run([], File.ReadAllBytes(Fixture("payload-stop.json")), env: [], exe: exe);
        Assert.Equal(0, code);
        Assert.Single(Events(home));
    }

    /// <summary>Mac 2026-12-07: a dev test opened a terminal with NOTIFIER_ROOT set, and a real session's
    /// events went to a scratch folder. An installed helper (in <c>&lt;root&gt;\bin</c>) writes to its own root.</summary>
    [Fact]
    public void InstalledHelperIgnoresLeakedRoot()
    {
        var home = Path.Combine(root, "home");
        var leaked = Path.Combine(root, "leaked");
        var exe = Path.Combine(home, "bin", AppPaths.HelperFileName);
        var (code, _) = Run([], File.ReadAllBytes(Fixture("payload-stop.json")),
            env: new() { [AppPaths.RootOverrideKey] = leaked }, exe: exe);
        Assert.Equal(0, code);
        Assert.Single(Events(home));
        Assert.Empty(Events(leaked));
    }

    [Fact]
    public void HelperOutsideDataFolderUsesOverride()
    {
        var exe = Path.Combine(root, "build", "hook", AppPaths.HelperFileName);
        var (code, _) = Run([], File.ReadAllBytes(Fixture("payload-stop.json")), exe: exe);
        Assert.Equal(0, code);
        Assert.Single(Events(root));
    }

    [Fact]
    public void PreviousCommandIsKilledWithItsChildren()
    {
        var (name, command) = OperatingSystem.IsWindows()
            ? ("PING", "ping -n 30 127.0.0.1 & ping -n 30 127.0.0.1")
            : ("sleep", "sleep 30 & sleep 30");
        var before = Process.GetProcessesByName(name).Select(p => p.Id).ToHashSet();
        var clock = Stopwatch.StartNew();
        var output = ShellRunner.Run(command, [], TimeSpan.FromSeconds(1), new Dictionary<string, string>());
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(5), $"took {clock.Elapsed}");
        // What it printed before the cap is kept (ping prints as it goes; sleep prints nothing).
        if (OperatingSystem.IsWindows()) Assert.Contains("127.0.0.1", output); else Assert.Equal("", output);
        Thread.Sleep(300);
        Assert.DoesNotContain(Process.GetProcessesByName(name), p => !before.Contains(p.Id));
    }

    [Fact]
    public void TheCapHoldsWhileALargeInputIsWritten()
    {
        // A previous command that never reads its input, and more input than any pipe buffer holds (review I2).
        var command = OperatingSystem.IsWindows() ? "ping -n 8 127.0.0.1" : "sleep 6";
        var clock = Stopwatch.StartNew();
        ShellRunner.Run(command, new byte[300_000], TimeSpan.FromSeconds(1), new Dictionary<string, string>());
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(3), $"took {clock.Elapsed}");
    }

    [Fact]
    public void AncestryFindsTheParent()
    {
        if (!OperatingSystem.IsWindows()) return;   // Toolhelp snapshots are Windows-only
        Assert.NotNull(ProcessAncestry.Find(Environment.ProcessId, _ => true));
        Assert.Null(ProcessAncestry.Find(Environment.ProcessId, _ => false));
    }
}

/// <summary>Tests that start <c>ping</c> or <c>sleep</c> run one at a time (see <see cref="HelperTests"/>).</summary>
[CollectionDefinition(Name)]
public sealed class ChildProcessTests
{
    public const string Name = "Tests that start ping or sleep";
}
