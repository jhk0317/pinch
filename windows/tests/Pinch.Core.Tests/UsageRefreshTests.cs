using System.Diagnostics;

namespace Pinch.Core.Tests;

/// <summary>Running <c>claude -p /usage</c> (the rules themselves are pinned by usage.json's refresh vectors).</summary>
/// <summary>Shares a collection with the other tests that start <c>ping</c>/<c>sleep</c>: xUnit runs collections in
/// parallel, and <see cref="HelperTests.PreviousCommandIsKilledWithItsChildren"/> counts every new process with that name.</summary>
[Collection(ChildProcessTests.Name)]
public sealed class UsageRefreshRunnerTests : IDisposable
{
    readonly string dir = Directory.CreateTempSubdirectory("pinch-usage-").FullName;

    public void Dispose()
    {
        try { Directory.Delete(dir, recursive: true); } catch (IOException) { }
    }

    string Fake(string unixBody, string windowsBody)
    {
        if (OperatingSystem.IsWindows())
        {
            var cmd = Path.Combine(dir, "claude.cmd");
            File.WriteAllText(cmd, "@echo off\r\n" + windowsBody + "\r\n");
            return cmd;
        }
        var sh = Path.Combine(dir, "claude");
        File.WriteAllText(sh, "#!/bin/sh\n" + unixBody + "\n");
        File.SetUnixFileMode(sh, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        return sh;
    }

    [Fact]
    public async Task TheRunnerPassesTheArgumentsAndReturnsWhatWasPrinted()
    {
        var fake = Fake("""echo "$@"; echo "history=$CLAUDE_CODE_SKIP_PROMPT_HISTORY"; echo "Current session: 8% used" """,
                        "echo %*\r\necho history=%CLAUDE_CODE_SKIP_PROMPT_HISTORY%\r\necho Current session: 8%% used");
        var settings = Path.Combine(dir, "usage-settings.json");
        var result = await UsageCommandRunner.RunAsync(fake, dir, 10, settings);
        Assert.Equal(0, result.ExitCode);
        Assert.Contains("-p /usage --model pinch-usage-only --no-session-persistence --strict-mcp-config --settings", result.Output);
        Assert.Contains("history=1", result.Output);
        Assert.Contains("8% used", result.Output);
    }

    [Fact]
    public async Task TheRunnerPassesOtherArgumentsWithTheEmptyOneIntact()
    {
        // Starting the next session: `--tools ""` must reach claude as an empty argument, not vanish, and the guard model stays out.
        var fake = Fake("""for a in "$@"; do printf '[%s]' "$a"; done; echo; echo "haiku=$ANTHROPIC_DEFAULT_HAIKU_MODEL" """,
                        "echo %*\r\necho haiku=%ANTHROPIC_DEFAULT_HAIKU_MODEL%");
        var settings = Path.Combine(dir, "usage-settings.json");
        var result = await UsageCommandRunner.RunAsync(fake, dir, 10,
            extra: SessionKickoffCommand.EnvironmentFor(@"C:\x\settings.json", @"C:\x", _ => false), arguments: SessionKickoffCommand.Arguments(settings));
        Assert.Equal(0, result.ExitCode);
        if (OperatingSystem.IsWindows())
            Assert.Contains($"-p hi --model haiku --tools \"\" --system-prompt \"Reply with one word.\" --no-session-persistence --strict-mcp-config --settings {settings}", result.Output);
        else
            Assert.Contains("[--tools][][--system-prompt][Reply with one word.]", result.Output);
        Assert.DoesNotContain(UsageCommand.GuardModel, result.Output);
    }

    [Fact]
    public void AWindowsConfigFolderCountsOnlyWithClaudeCodesStateFileInIt()
    {
        const string home = @"C:\Users\홍 길동";
        var custom = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { @"D:\claude-work\.claude.json" };
        Assert.Equal(@"D:\claude-work", ClaudeConfig.CustomConfigDir(@"D:\claude-work\settings.json", home, custom.Contains));
        Assert.Equal(@"D:\claude-work\.claude.json", ClaudeConfig.StatePath(@"D:\claude-work\settings.json", home, custom.Contains));
        Assert.Null(ClaudeConfig.CustomConfigDir(@"C:\code\app\.claude\settings.json", home, custom.Contains));   // a project's folder
        Assert.Equal(@"C:\Users\홍 길동\.claude.json", ClaudeConfig.StatePath(@"c:\users\홍 길동\.claude\settings.json", home, custom.Contains));
        Assert.False(UsageCommand.EnvironmentFor(@"C:\code\app\.claude\settings.json", home, custom.Contains).ContainsKey("CLAUDE_CONFIG_DIR"));
    }

    [Fact]
    public void TheRunGuardsTheSmallModelAndSkipsUpdates()
    {
        Assert.Equal(UsageCommand.GuardModel, UsageCommand.Environment["ANTHROPIC_DEFAULT_HAIKU_MODEL"]);
        Assert.Equal(UsageCommand.GuardModel, UsageCommand.Environment["ANTHROPIC_SMALL_FAST_MODEL"]);
        Assert.Equal("1", UsageCommand.Environment["DISABLE_AUTOUPDATER"]);
    }

    [Fact]
    public void TheRunTurnsOffHooksAndAutoMemory()
    {
        Assert.Contains("\"disableAllHooks\":true", UsageCommand.Settings);
        Assert.Contains("\"autoMemoryEnabled\":false", UsageCommand.Settings);   // else a project folder appears for the run's folder
    }

    [Fact]
    public async Task TheRunnerStopsACommandThatHangs()
    {
        var fake = Fake("sleep 30", "ping -n 30 127.0.0.1 >nul");
        var clock = Stopwatch.StartNew();
        var result = await UsageCommandRunner.RunAsync(fake, dir, 1);
        Assert.NotEqual(0, result.ExitCode);
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(6), $"took {clock.Elapsed}");
    }

    [Fact]
    public async Task TheRunnerReportsAMissingProgram() =>
        Assert.Equal(-1, (await UsageCommandRunner.RunAsync(Path.Combine(dir, "no-such-claude.exe"), dir, 1)).ExitCode);

    [Fact]
    public void TheLocatorPrefersTheNativeInstallThenNpmThenPath()
    {
        var env = new Dictionary<string, string>
        {
            ["USERPROFILE"] = @"C:\Users\홍 길동", ["APPDATA"] = @"C:\Users\홍 길동\AppData\Roaming", ["PATH"] = @"C:\tools;""C:\Program Files\nodejs""",
        };
        var native = Path.Combine(@"C:\Users\홍 길동", ".local", "bin", "claude.exe");
        var npm = Path.Combine(@"C:\Users\홍 길동\AppData\Roaming", "npm", "claude.cmd");
        var onPath = Path.Combine(@"C:\Program Files\nodejs", "claude.cmd");
        Assert.Equal(native, ClaudeLocator.Find(env, p => p == native || p == npm));
        Assert.Equal(npm, ClaudeLocator.Find(env, p => p == npm || p == onPath));
        Assert.Equal(onPath, ClaudeLocator.Find(env, p => p == onPath));
        Assert.Null(ClaudeLocator.Find(env, _ => false));
    }
}

/// <summary>The menu's orange note after a <c>/usage</c> run (Mac <c>finishUsageRefresh</c>).</summary>
public sealed class UsageRefreshProblemTests
{
    [Theory]
    [InlineData(UsageRefreshOutcome.Refreshed, true, null)]
    [InlineData(UsageRefreshOutcome.Refreshed, false, null)]
    [InlineData(UsageRefreshOutcome.Failed, true, UsageRefreshProblem.Failed)]
    [InlineData(UsageRefreshOutcome.Failed, false, UsageRefreshProblem.NotFound)]
    [InlineData(UsageRefreshOutcome.Unrecognized, true, UsageRefreshProblem.Stopped)]
    public void RefreshOutcomeShowsProblem(UsageRefreshOutcome outcome, bool claudeFound, UsageRefreshProblem? expected) =>
        Assert.Equal(expected, UsageRefreshProblems.From(outcome, claudeFound));
}
