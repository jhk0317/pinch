using System.Globalization;
using System.Text.Json;
using Pinch.Core.Tests.Vectors;

namespace Pinch.Core.Tests;

public class WindowsStatusLineTests
{
    const string Profile = @"C:\Users\홍 길동";
    const string Home = @"C:\Users\홍 길동\AppData\Local\Pinch\bin\notifier-hook.exe";
    const string Tilde = "~/AppData/Local/Pinch/bin/notifier-hook.exe";
    static readonly WindowsStatusLineCommand Form = new(Profile);
    const string Theirs = "{\"type\":\"command\",\"command\":\"bash -c 'echo \\\"$HOME 한글\\\"'\",\"padding\":2}";

    [Fact]
    public void WindowsCommandUsesTildeOrQuotes()
    {
        Assert.Equal(Tilde + " statusline", Form.Build(Home, null));
        Assert.Equal(Tilde, Form.Marker(Home));
        Assert.Equal("D:/Pinch/bin/notifier-hook.exe statusline", Form.Build(@"D:\Pinch\bin\notifier-hook.exe", null));
        Assert.Equal("D:/Pinch/bin/notifier-hook.exe", Form.Marker(@"D:\Pinch\bin\notifier-hook.exe"));
        Assert.StartsWith(Tilde + " statusline ", Form.Build(Home, "x"));
        Assert.True(Form.IsOurs(Form.Build(Home, null), Form.Marker(Home)));
        Assert.True(Form.IsPinch(Form.Build(@"D:\Pinch\bin\notifier-hook.exe", null)));
        Assert.False(Form.IsPinch("bash ~/.claude/statusline.sh"));
    }

    [Fact]
    public void QuotedOnlyForUnsafeCharacters()
    {
        var spaced = @"D:\My Tools\Pinch\bin\notifier-hook.exe";
        Assert.Equal("\"D:/My Tools/Pinch/bin/notifier-hook.exe\"", Form.Marker(spaced));
        Assert.Equal("\"D:/My Tools/Pinch/bin/notifier-hook.exe\" statusline", Form.Build(spaced, null));
        Assert.True(Form.IsOurs(Form.Build(spaced, "x"), Form.Marker(spaced)));
        Assert.True(Form.IsPinch(Form.Build(spaced, null)));
        Assert.Equal("D:/한글/bin/notifier-hook.exe", Form.Marker(@"D:\한글\bin\notifier-hook.exe"));
        Assert.StartsWith("\"", Form.Marker(@"D:\a&b\notifier-hook.exe"));
    }

    [Fact]
    public void TildeFallsBackWhenUnsafe()
    {
        var helper = @"C:\Users\홍 길동\My Apps\Pinch\notifier-hook.exe";
        Assert.Equal("\"C:/Users/홍 길동/My Apps/Pinch/notifier-hook.exe\"", Form.Marker(helper));
        var plain = new WindowsStatusLineCommand(@"C:\Users\me");
        Assert.Equal("~/Pinch/notifier-hook.exe", plain.Marker(@"C:\Users\me\Pinch\notifier-hook.exe"));
    }

    [Fact]
    public void IsOursNeedsAWordBoundary()
    {
        var marker = Form.Marker(Home);
        Assert.True(Form.IsOurs(marker + " statusline", marker));
        Assert.True(Form.IsOurs(marker + " statusline abc", marker));
        Assert.False(Form.IsOurs(marker + " statuslineX", marker));
    }

    [Fact]
    public void WindowsStatusLineRoundTripsTheirLine()
    {
        var original = $"{{\n  \"model\": \"opus\",\n  \"statusLine\": {Theirs}\n}}\n";
        original = OrderedJson.Serialize(OrderedJson.TryParse(original)!);
        var installed = StatusLineInstaller.Install(original, Home, Form);
        Assert.True(StatusLineInstaller.IsInstalled(installed, Form.Marker(Home), Form));
        var previous = StatusLineInstaller.Previous(installed, Form);
        Assert.NotNull(previous);
        Assert.Equal("bash -c 'echo \"$HOME 한글\"'", StatusLineInstaller.PreviousCommand(Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(previous!))));
        Assert.Equal(original, StatusLineInstaller.Uninstall(installed, Form.Marker(Home), Form));
    }

    [Fact]
    public void ReinstallKeepsTheOriginalCarried()
    {
        var original = OrderedJson.Serialize(OrderedJson.TryParse($"{{\"statusLine\": {Theirs}}}")!);
        var once = StatusLineInstaller.Install(original, Home, Form);
        var twice = StatusLineInstaller.Install(once, Home, Form);
        Assert.Equal(once, twice);
        Assert.Equal(original, StatusLineInstaller.Uninstall(twice, Form.Marker(Home), Form));
    }

    [Fact]
    public void SomeoneElsesLineIsLeftAlone()
    {
        var foreign = OrderedJson.Serialize(OrderedJson.TryParse($"{{\"statusLine\": {Theirs}}}")!);
        Assert.Equal(foreign, StatusLineInstaller.Uninstall(foreign, Form.Marker(Home), Form));
        Assert.Null(StatusLineInstaller.Previous(foreign, Form));
    }

    [Fact]
    public void ConfigFollowsPreferences()
    {
        var ko = Strings.Load(Path.GetFullPath(Path.Combine(VectorFile.Directory, "..", "..", "Resources")), new CultureInfo("ko-KR"));
        var prefs = new AppPreferences { UsageInTerminal = false, UsageUnderOwnLine = true, SessionThresholds = [90, 80], WeeklyThresholds = [] };
        var config = StatusLineConfigs.For(prefs, ko);
        Assert.False(config.ShowInTerminal);
        Assert.True(config.AppendToPrevious);
        Assert.Equal("세션", config.SessionLabel);
        Assert.Equal("주간", config.WeeklyLabel);
        Assert.Equal(80, config.SessionWarnAt);
        Assert.Null(config.WeeklyWarnAt);
    }

    [Fact]
    public void SaveWritesOnlyWhenDifferent()
    {
        var path = Path.Combine(Path.GetTempPath(), "pinch-sl-" + Guid.NewGuid().ToString("N"), "statusline.json");
        try
        {
            var config = new StatusLineConfig { SessionLabel = "세션" };
            StatusLineConfigs.Save(config, path);
            Assert.Equal("세션", StatusLineConfig.Load(path)!.SessionLabel);
            var stamp = new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            File.SetLastWriteTimeUtc(path, stamp);
            StatusLineConfigs.Save(config, path);
            Assert.Equal(stamp, File.GetLastWriteTimeUtc(path));
            StatusLineConfigs.Save(new StatusLineConfig { SessionLabel = "x" }, path);
            Assert.Equal("x", StatusLineConfig.Load(path)!.SessionLabel);
        }
        finally { try { Directory.Delete(Path.GetDirectoryName(path)!, true); } catch (IOException) { } }
    }
}
