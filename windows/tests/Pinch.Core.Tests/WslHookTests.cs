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
