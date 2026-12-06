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
        Assert.Contains("bash -lic", WslStatus.ProbeLauncher);
        Assert.Contains("sh -lc", WslStatus.ProbeLauncher);
        Assert.Contains(".local/bin/claude", WslStatus.ProbeScript);
        Assert.Contains("$HOME/.claude", WslStatus.ProbeScript);
    }

    [Fact]
    public void UninstallStopsOnADistroThatDidNotAnswer()
    {
        var rows = new[]
        {
            new WslUninstallRow("Ubuntu", Answered: true, Mentioned: true, SettingsFile: @"\\wsl.localhost\Ubuntu\home\u\.claude\settings.json"),
            new WslUninstallRow("Debian", Answered: true, Mentioned: false, SettingsFile: @"\\wsl.localhost\Debian\home\u\.claude\settings.json"),
        };
        var ok = WslStatus.UninstallFiles(rows);
        Assert.Equal([@"\\wsl.localhost\Ubuntu\home\u\.claude\settings.json"], ok.Files);
        Assert.Empty(ok.Unanswered);
        var stuck = WslStatus.UninstallFiles([.. rows, new WslUninstallRow("Arch", Answered: false, Mentioned: false, SettingsFile: "")]);
        Assert.Equal(["Arch"], stuck.Unanswered);
        Assert.False(stuck.CanProceed);
        Assert.True(ok.CanProceed);
    }

    [Fact]
    public void SettingsPathIsUnderWslLocalhost()
    {
        Assert.Equal(@"\\wsl.localhost\Ubuntu-22.04\home\u\.claude\settings.json", WslStatus.SettingsUncPath("Ubuntu-22.04", "/home/u/"));
        Assert.Equal(@"D:\t\Ubuntu-22.04\settings.json", WslStatus.SettingsUncPath("Ubuntu-22.04", "/home/u", @"D:\t"));
    }
}
