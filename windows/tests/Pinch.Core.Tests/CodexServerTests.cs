using System.Text.Json;

namespace Pinch.Core.Tests;

/// <summary>Codex's usage and the trust of Pinch's hooks, asked over <c>codex app-server</c> (port of CodexTests.swift).</summary>
[Collection(ChildProcessTests.Name)]
public sealed class CodexServerTests : IDisposable
{
    static readonly DateTimeOffset Now = UnixTime.FromSeconds(1_798_297_000);
    readonly string folder = Directory.CreateTempSubdirectory("pinch-codex server-").FullName;

    public void Dispose() => Directory.Delete(folder, recursive: true);

    static JsonElement Message(string json) => JsonDocument.Parse(json).RootElement;

    [Fact]
    public void UsageIsReadByWindowLength()
    {
        var both = CodexServer.ParseUsage(Message("""{"id":3,"result":{"rateLimits":{"primary":{"usedPercent":5,"windowDurationMins":300,"resetsAt":1798307221},"secondary":{"usedPercent":1,"windowDurationMins":10080,"resetsAt":1798894021}}}}"""), Now)!;
        Assert.Equal(new UsageWindow(5, UnixTime.FromSeconds(1_798_307_221)), both.Session);
        Assert.Equal((1, Now), (both.Weekly!.UsedPercentage, both.ObservedAt));
        var week = CodexServer.ParseUsage(Message("""{"id":3,"result":{"rateLimits":{"primary":{"usedPercent":9,"windowDurationMins":10080,"resetsAt":1798894021},"secondary":null}}}"""), Now)!;
        Assert.Null(week.Session);
        Assert.Equal(9, week.Weekly!.UsedPercentage);
        Assert.Null(CodexServer.ParseUsage(Message("""{"id":3,"error":{"code":-32600,"message":"sign in"}}"""), Now));
    }

    [Theory]
    [InlineData("trusted", "true", CodexTrust.Trusted)]
    [InlineData("untrusted", "true", CodexTrust.Untrusted)]
    [InlineData("modified", "true", CodexTrust.Untrusted)]
    [InlineData("trusted", "false", CodexTrust.Disabled)]
    public void TrustIsReadForPinchsHooksOnly(string status, string enabled, CodexTrust expected)
    {
        const string ours = """cmd /c if exist \"C:/x y/a.exe\" codex""";
        var reply = Message($$$"""{"result":{"data":[{"hooks":[{"command":"other","trustStatus":"untrusted","enabled":true},{"command":"{{{ours}}}","trustStatus":"trusted","enabled":true},{"command":"{{{ours}}}","trustStatus":"{{{status}}}","enabled":{{{enabled}}}}]}]}}""");
        Assert.Equal(expected, CodexServer.ParseTrust(reply, """cmd /c if exist "C:/x y/a.exe" codex"""));
        Assert.Equal(CodexTrust.Unknown, CodexServer.ParseTrust(reply, "absent"));
    }

    string Fake(string script)
    {
        var path = Path.Combine(folder, "codex.cmd");
        File.WriteAllText(path, "@echo off\r\n" + script.ReplaceLineEndings("\r\n"));
        return path;
    }

    [Fact]
    public async Task TheServerIsAskedAndStopped()
    {
        if (!OperatingSystem.IsWindows()) return;
        var executable = Fake("""
            if not "%~1"=="app-server" exit /b 1
            if not "%CODEX_HOME%"=="C:\h" exit /b 1
            set /p asked=
            if not defined asked exit /b 1
            echo {"method":"note","id":3}
            echo {"id":3,"result":{"rateLimits":{"primary":{"usedPercent":5,"windowDurationMins":300,"resetsAt":1798307221}}}}
            echo {"id":2,"result":{"data":[{"hooks":[{"command":"c","trustStatus":"trusted","enabled":true}]}]}}
            ping -n 30 127.0.0.1 >nul
            """);
        var started = DateTimeOffset.Now;
        var reply = await CodexServer.QueryAsync(executable, @"C:\h", "c", "1", 10);
        Assert.Equal((5, CodexTrust.Trusted), (reply?.Usage?.Session?.UsedPercentage, reply?.Trust));
        Assert.InRange((DateTimeOffset.Now - started).TotalSeconds, 0, 8);
    }

    [Fact]
    public async Task AServerThatHangsExitsOrIsMissingGivesNothing()
    {
        if (!OperatingSystem.IsWindows()) return;
        Assert.Null(await CodexServer.QueryAsync(Fake("ping -n 30 127.0.0.1 >nul"), null, "c", "1", 0.5));
        Assert.Null(await CodexServer.QueryAsync(Fake("exit /b 1"), null, "c", "1", 5));
        Assert.Null(await CodexServer.QueryAsync(Path.Combine(folder, "nope.exe"), null, "c", "1", 0.5));
    }

    // MARK: finding codex

    static readonly Dictionary<string, string> Env = new(StringComparer.OrdinalIgnoreCase)
    {
        ["USERPROFILE"] = @"C:\Users\me", ["APPDATA"] = @"C:\Users\me\AppData\Roaming", ["LOCALAPPDATA"] = @"C:\Users\me\AppData\Local", ["PATH"] = @"C:\tools;""C:\more tools""",
    };

    [Theory]
    [InlineData(@"C:\more tools\codex.exe")]
    [InlineData(@"C:\tools\codex.cmd")]
    [InlineData(@"C:\Users\me\AppData\Local\Programs\OpenAI\Codex\bin\codex.exe")]
    [InlineData(@"C:\Users\me\AppData\Roaming\npm\codex.cmd")]
    [InlineData(@"C:\Users\me\.vscode\extensions\openai.chatgpt-26.1218.9-win32-x64\bin\windows-x86_64\codex.exe")]
    public void CodexIsFoundWhereItsInstallersPutIt(string only) => Assert.Equal(only, CodexLocator.Find(Env, only.Equals, _ => [Extension("26.1218.9")]));

    static string Extension(string version) => $@"C:\Users\me\.vscode\extensions\openai.chatgpt-{version}-win32-x64";

    [Fact]
    public void TheInstalledCodexWinsOverTheExtensionsNewest()
    {
        IReadOnlyList<string> extensions(string pattern) => [Extension("26.99.1"), Extension("26.1218.10"), Extension("26.1218.9")];
        Assert.Equal(Extension("26.1218.10") + @"\bin\windows-x86_64\codex.exe", CodexLocator.Find(Env, p => p.StartsWith(@"C:\Users\me\.vscode", StringComparison.Ordinal), extensions));
        Assert.Equal(@"C:\tools\codex.exe", CodexLocator.Find(Env, _ => true, extensions));
        Assert.Null(CodexLocator.Find(Env, _ => false, extensions));
    }
}
