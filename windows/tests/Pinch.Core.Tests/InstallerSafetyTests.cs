namespace Pinch.Core.Tests;

/// <summary>Hand-edited settings files Windows refuses to touch, with the installer's own error codes (review I1).</summary>
public class InstallerSafetyTests
{
    const string Helper = "C:/Users/me/AppData/Local/Pinch/bin/notifier-hook.exe";

    [Theory]
    [InlineData("{\"model\": \"a\", \"model\": \"b\"}")]
    [InlineData("{\"hooks\": {\"Stop\": [], \"Stop\": []}}")]
    [InlineData("{\"a\": \"\\ud800\"}")]
    public void UnusableSettingsAreReportedNotThrown(string settings)
    {
        Assert.Equal("invalidJSON", Assert.Throws<InstallerException>(() => HookInstaller.Install(settings, HookInstaller.WindowsEntry(Helper))).Code);
        Assert.Equal("invalidJSON", Assert.Throws<InstallerException>(() => HookInstaller.Uninstall(settings)).Code);
        Assert.Equal("invalidJSON", Assert.Throws<InstallerException>(() => StatusLineInstaller.Install(settings, Helper, new MacStatusLineCommand())).Code);
        Assert.Equal(HookHealth.Unreadable, HealthCheck.Evaluate(settings, Helper));
        Assert.False(HookInstaller.IsInstalled(settings, Helper));
        Assert.False(HookInstaller.NeedsUpgrade(settings, Helper, Helper));
        Assert.False(StatusLineInstaller.IsInstalled(settings, "x", new MacStatusLineCommand()));
        Assert.Null(StatusLineInstaller.Previous(settings, new MacStatusLineCommand()));
    }
}
