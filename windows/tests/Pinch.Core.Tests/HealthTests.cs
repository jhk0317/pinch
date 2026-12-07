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

public class ClaudeSettingsPathTests
{
    const string Home = @"C:\Users\홍 길동";

    /// <summary>
    /// Plan 4 Global Constraints: NOTIFIER_CLAUDE_SETTINGS > preference claudeSettingsPath > CLAUDE_CONFIG_DIR (Pinch's
    /// own environment, else the user environment in HKCU\Environment) + \settings.json > %USERPROFILE%\.claude\settings.json.
    /// </summary>
    [Fact]
    public void SettingsPathPrefersUserEnvironment()
    {
        const string standard = Home + @"\.claude\settings.json";
        Assert.Equal(@"T:\test.json", ClaudeSettingsPaths.Choose(@"T:\test.json", @"P:\picked.json", @"E:\proc", @"U:\user", Home));
        Assert.Equal(@"P:\picked.json", ClaudeSettingsPaths.Choose(null, @"P:\picked.json", @"E:\proc", @"U:\user", Home));
        Assert.Equal(@"E:\proc\settings.json", ClaudeSettingsPaths.Choose("", "", @"E:\proc", @"U:\user", Home));
        // Set only in the user environment (Pinch started before it was set, or by Explorer without it): still found.
        Assert.Equal(@"U:\user\settings.json", ClaudeSettingsPaths.Choose(null, null, null, @"U:\user", Home));
        Assert.Equal(@"U:\user\settings.json", ClaudeSettingsPaths.Choose(null, "  ", "", @"U:\user\", Home));
        Assert.Equal(Home + @"\work\settings.json", ClaudeSettingsPaths.Choose(null, null, null, @"~\work", Home));
        Assert.Equal(standard, ClaudeSettingsPaths.Choose(null, null, null, null, Home));
        Assert.Equal(standard, ClaudeSettingsPaths.Choose("", "", "", "", Home));
    }
}

public class HelperFilesTests
{
    [Fact]
    public void HelperCopyIsNeededOnlyWhenDifferent()
    {
        byte[] source = [1, 2, 3, 4];
        Assert.True(HelperFiles.NeedsCopy(source, null));
        Assert.True(HelperFiles.NeedsCopy(source, []));
        Assert.True(HelperFiles.NeedsCopy(source, [1, 2, 3, 5]));
        Assert.True(HelperFiles.NeedsCopy(source, [1, 2, 3]));
        Assert.False(HelperFiles.NeedsCopy(source, [1, 2, 3, 4]));
    }
}
