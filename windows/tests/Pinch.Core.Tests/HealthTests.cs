namespace Pinch.Core.Tests;

public class HealthTests
{
    const string Helper = @"C:\Users\홍 길동\AppData\Local\Pinch\bin\notifier-hook.exe";
    const string Home = @"C:\Users\홍 길동";

    [Fact]
    public void WindowsHooksCountAsInstalled()
    {
        var settings = HookInstaller.Install(null, HookInstaller.WindowsEntry(Helper));
        Assert.Equal(HookHealth.Ok, HealthCheck.Evaluate(settings, HookInstaller.WindowsCommand(Helper)));
    }

    [Fact]
    public void ForeignHooksOnlyAreNotInstalled()
    {
        const string settings = """{"hooks":{"Stop":[{"hooks":[{"type":"command","command":"say done"}]}]}}""";
        Assert.Equal(HookHealth.NotInstalled, HealthCheck.Evaluate(settings, HookInstaller.WindowsCommand(Helper)));
        Assert.Equal(HookHealth.NotInstalled, HealthCheck.Evaluate(null, HookInstaller.WindowsCommand(Helper)));
    }

    [Fact]
    public void DisableAllHooksIsDisabled() =>
        Assert.Equal(HookHealth.Disabled, HealthCheck.Evaluate("""{"disableAllHooks": true}""", HookInstaller.WindowsCommand(Helper)));

    [Theory]
    [InlineData(null, @"C:\Users\홍 길동\.claude\settings.json")]
    [InlineData("", @"C:\Users\홍 길동\.claude\settings.json")]
    [InlineData(@"D:\claude-work", @"D:\claude-work\settings.json")]
    [InlineData(@"D:\claude-work\\", @"D:\claude-work\settings.json")]
    [InlineData("D:/claude-work/", @"D:/claude-work\settings.json")]
    [InlineData(@"~\work", @"C:\Users\홍 길동\work\settings.json")]
    public void SettingsPathFollowsClaudeConfigDir(string? configDir, string expected) =>
        Assert.Equal(expected, ClaudeConfig.SettingsPath(configDir, Home));
}
