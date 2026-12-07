using System.Text.Json.Nodes;

namespace Pinch.Core.Tests;

public class WslHookTests
{
    const string Helper = @"C:\Users\홍 길동\AppData\Local\Pinch\bin\notifier-hook.exe";
    const string Mnt = "/mnt/c/Users/홍 길동/AppData/Local/Pinch/bin/notifier-hook.exe";
    static readonly WslHookCommand Wsl = new("Ubuntu", Helper);

    [Fact]
    public void WslEntryCarriesDistroAndPid()
    {
        var e = Wsl.Entry("Stop");
        Assert.Equal($"PINCH_WSL_DISTRO=\"$WSL_DISTRO_NAME\" PINCH_WSL_PID=\"$PPID\" WSLENV=\"PINCH_WSL_DISTRO:PINCH_WSL_PID:$WSLENV\" '{Mnt}'", (string)e["command"]!);
        Assert.True((bool)e["async"]!);
        Assert.Equal(10, (int)e["timeout"]!);
        Assert.Equal("command", (string)e["type"]!);
        Assert.Null(e["args"]);
        Assert.Equal("Ubuntu", Wsl.Distro);
        Assert.Equal("D", new WslHookCommand("x", @"D:\a\notifier-hook.exe").Marker[5..6].ToUpperInvariant());
        Assert.Contains("'\\''", new WslHookCommand("x", @"C:\o'k\notifier-hook.exe").Command);
    }

    [Fact]
    public void WslEntriesAreRecognisedAndRemoved()
    {
        var other = """{"hooks":{"Stop":[{"hooks":[{"type":"command","command":"echo hi"}]}]}}""";
        var settings = HookInstaller.Install(other, Wsl.Entry("Stop"));
        Assert.True(HookInstaller.IsInstalled(settings, Wsl.Command));
        Assert.True(Wsl.IsOurs(Wsl.Command));
        Assert.False(Wsl.IsOurs("echo hi"));
        var removed = HookInstaller.Uninstall(settings, Wsl.Marker);
        Assert.False(HookInstaller.IsInstalled(removed, Wsl.Command));
        Assert.Contains("echo hi", removed);
        Assert.DoesNotContain("notifier-hook", removed);
    }

    [Fact]
    public void WslStatusLineKeepsThePreviousLine()
    {
        var prev = """{"type":"command","command":"my-line"}""";
        var s = StatusLineInstaller.Install("{\"statusLine\":" + prev + "}", Helper, Wsl);
        Assert.True(StatusLineInstaller.IsInstalled(s, Wsl.Marker, Wsl));
        Assert.Contains($"'{Mnt}' statusline ", s);
        var back = StatusLineInstaller.Uninstall(s, Wsl.Marker, Wsl);
        Assert.Equal("my-line", (string)JsonNode.Parse(back)!["statusLine"]!["command"]!);
    }
}

public class WslStatusTests
{
    [Fact]
    public void InteropOffSkipsDistro()
    {
        Assert.Equal((false, "settings.environments.wsl.noInterop"), WslStatus.Installable(interop: false, hasClaude: true));
        Assert.Equal((false, "settings.environments.wsl.noInterop"), WslStatus.Installable(interop: false, hasClaude: false));
        Assert.Equal((false, "settings.environments.wsl.noClaude"), WslStatus.Installable(interop: true, hasClaude: false));
        Assert.Equal((true, (string?)null), WslStatus.Installable(interop: true, hasClaude: true));
    }

    [Fact]
    public void ParsesTheDistroList()
    {
        // wsl.exe -l -q prints UTF-16 with CRLF; stray NULs and blank lines are dropped.
        Assert.Equal(["Ubuntu-22.04", "Debian"], WslStatus.ParseDistros("Ubuntu-22.04\r\n\0Debian\r\n\r\n"));
        Assert.Empty(WslStatus.ParseDistros(""));
    }

    [Fact]
    public void ParsesTheProbe()
    {
        var probe = WslStatus.ParseProbe("motd banner\nhome=/home/u\nclaude=/home/u/.local/bin/claude\ninterop=enabled\n");
        Assert.Equal(("/home/u", true, true), (probe.Home, probe.HasClaude, probe.Interop));
        var off = WslStatus.ParseProbe("home=/root\nclaude=\ninterop=\n");
        Assert.Equal(("/root", false, false), (off.Home, off.HasClaude, off.Interop));
        Assert.Null(WslStatus.ParseProbe("garbage").Home);
    }

    [Fact]
    public void ClaudeFolderOrLocalBinCountsAsClaude()
    {
        // command -v can miss claude (PATH set only in ~/.bashrc or by nvm); ~/.local/bin/claude or ~/.claude/ still count.
        Assert.True(WslStatus.ParseProbe("home=/home/u\nclaude=\nclaudeHome=yes\ninterop=enabled\n").HasClaude);
        Assert.False(WslStatus.ParseProbe("home=/home/u\nclaude=\nclaudeHome=\ninterop=enabled\n").HasClaude);
        Assert.Contains("bash -lic", WslStatus.ProbeScript);
        Assert.Contains("sh -lc", WslStatus.ProbeScript);
        Assert.Contains(".local/bin/claude", WslStatus.ProbeScript);
        Assert.Contains("$HOME/.claude", WslStatus.ProbeScript);
        Assert.Contains("command -v claude", WslStatus.ClaudeLookup);
    }

    [Fact]
    public void HomeIsReadWithoutTheUsersShellFiles()
    {
        // home= comes first from plain sh; only the claude lookup goes through bash -lic (a .bashrc ending in
        // "exec zsh" replaces that shell, and the home must still be known).
        var script = WslStatus.ProbeScript;
        Assert.True(script.IndexOf("home=", StringComparison.Ordinal) < script.IndexOf("bash -lic", StringComparison.Ordinal));
        Assert.True(script.IndexOf("interop=", StringComparison.Ordinal) < script.IndexOf("bash -lic", StringComparison.Ordinal));
        Assert.DoesNotContain("home=", WslStatus.ClaudeLookup);
        // The "exec zsh" case: home, claudeHome and interop came back, the claude line never did.
        var r = WslStatus.ReadProbe(exitCode: 0, output: "home=/home/u\nclaudeHome=yes\ninterop=enabled\n", timedOut: false);
        Assert.Equal(WslReach.Answered, r.Reach);
        Assert.Equal(("/home/u", true, true), (r.Probe.Home, r.Probe.HasClaude, r.Probe.Interop));
    }

    [Fact]
    public void ADistroThatCannotRunTheProbeAnsweredAndIsNotInstallable()
    {
        // docker-desktop-data has no /bin/sh: wsl.exe fails at once, non-zero, nothing printed.
        var noShell = WslStatus.ReadProbe(exitCode: 1, output: "", timedOut: false);
        Assert.Equal(WslReach.CannotRun, noShell.Reach);
        Assert.Null(noShell.Probe.Home);
        // Finished with exit 0 but printed no home= line.
        Assert.Equal(WslReach.CannotRun, WslStatus.ReadProbe(exitCode: 0, output: "some banner\n", timedOut: false).Reach);
        // No result in time is the only "didn't answer".
        Assert.Equal(WslReach.NoAnswer, WslStatus.ReadProbe(exitCode: null, output: "", timedOut: true).Reach);
        // Timed out after printing the home (a slow ~/.bashrc in the claude lookup): the home is known.
        var slow = WslStatus.ReadProbe(exitCode: null, output: "home=/home/u\nclaudeHome=\ninterop=enabled\n", timedOut: true);
        Assert.Equal((WslReach.Answered, "/home/u"), (slow.Reach, slow.Probe.Home));
    }

    [Fact]
    public void UninstallStopsOnADistroThatDidNotAnswer()
    {
        var rows = new[]
        {
            new WslUninstallRow("Ubuntu", WslReach.Answered, Mentioned: true, SettingsFile: @"\\wsl.localhost\Ubuntu\home\u\.claude\settings.json"),
            new WslUninstallRow("Debian", WslReach.Answered, Mentioned: false, SettingsFile: @"\\wsl.localhost\Debian\home\u\.claude\settings.json"),
        };
        var ok = WslStatus.UninstallFiles(rows);
        Assert.Equal([@"\\wsl.localhost\Ubuntu\home\u\.claude\settings.json"], ok.Files);
        Assert.Empty(ok.Unanswered);
        var stuck = WslStatus.UninstallFiles([.. rows, new WslUninstallRow("Arch", WslReach.NoAnswer, Mentioned: false, SettingsFile: "")]);
        Assert.Equal(["Arch"], stuck.Unanswered);
        Assert.False(stuck.CanProceed);
        Assert.True(ok.CanProceed);
    }

    [Fact]
    public void UninstallGoesOnPastADistroThatCannotRunTheProbe()
    {
        // docker-desktop-data (no /bin/sh) answers at once and can never run Claude Code: it must not stop uninstall.
        var rows = new[]
        {
            new WslUninstallRow("Ubuntu", WslReach.Answered, Mentioned: true, SettingsFile: @"\wsl.localhost\Ubuntu\home\u\.claude\settings.json"),
            new WslUninstallRow("docker-desktop-data", WslReach.CannotRun, Mentioned: false, SettingsFile: ""),
        };
        var files = WslStatus.UninstallFiles(rows);
        Assert.True(files.CanProceed);
        Assert.Empty(files.Unanswered);
        Assert.Equal([@"\wsl.localhost\Ubuntu\home\u\.claude\settings.json"], files.Files);
        // A timeout still stops it.
        Assert.False(WslStatus.UninstallFiles([.. rows, new WslUninstallRow("Arch", WslReach.NoAnswer, false, "")]).CanProceed);
    }

    [Fact]
    public void SettingsPathIsUnderWslLocalhost()
    {
        Assert.Equal(@"\\wsl.localhost\Ubuntu-22.04\home\u\.claude\settings.json", WslStatus.SettingsUncPath("Ubuntu-22.04", "/home/u/"));
        Assert.Equal(@"D:\t\Ubuntu-22.04\settings.json", WslStatus.SettingsUncPath("Ubuntu-22.04", "/home/u", @"D:\t"));
    }
}

public class WslHealthTests
{
    [Fact]
    public void HooksInAWslDistroAloneAreHealthy()
    {
        // A WSL-only install (Windows unticked in the first run) is not "hooks broken".
        Assert.Equal(HookHealth.Ok, HealthCheck.Combine(HookHealth.NotInstalled, hooksInWsl: true));
        Assert.Equal(HookHealth.Ok, HealthCheck.Combine(HookHealth.Ok, hooksInWsl: false));
        Assert.Equal(HookHealth.NotInstalled, HealthCheck.Combine(HookHealth.NotInstalled, hooksInWsl: false));
        Assert.Equal(HookHealth.Disabled, HealthCheck.Combine(HookHealth.Disabled, hooksInWsl: false));
    }

    [Fact]
    public void TheDistrosWithPinchsHooksAreRememberedAcrossLooks()
    {
        List<string> none = [];
        // Answered with the hooks: remembered; without: not.
        Assert.Equal(["Ubuntu"], WslStatus.RememberHookDistros(none,
            [new("Ubuntu", WslReach.Answered, true), new("Debian", WslReach.Answered, false)]));
        // A distro that didn't answer this time keeps what was known; an answered one without hooks is forgotten.
        Assert.Equal(["Ubuntu"], WslStatus.RememberHookDistros(["Ubuntu", "Debian"],
            [new("Ubuntu", WslReach.NoAnswer, false), new("Debian", WslReach.Answered, false)]));
        // One that can't run the probe, or is gone from the list, is forgotten.
        Assert.Empty(WslStatus.RememberHookDistros(["Ubuntu", "Gone"], [new("Ubuntu", WslReach.CannotRun, false)]));
    }
}
