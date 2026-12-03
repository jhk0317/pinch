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

/// <summary>A status line form unlike the Mac's must still carry and give back the user's own line (review I3).</summary>
public class StatusLineFormTests
{
    /// <summary>A made-up shape with no quote before "statusline", like a Windows form might be.</summary>
    sealed class ArrowForm : IStatusLineCommand
    {
        public string Build(string helperPath, string? previous) =>
            $"{helperPath} => {StatusLineInstaller.Mode}" + (previous is null ? "" : " " + Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(previous)));

        public bool IsOurs(string command, string marker) => command.StartsWith(marker + " => ", StringComparison.Ordinal);

        public bool IsPinch(string command) => command.Contains(" => " + StatusLineInstaller.Mode, StringComparison.Ordinal);

        public string? Carried(string command)
        {
            var parts = command.Split(" => " + StatusLineInstaller.Mode + " ");
            return parts.Length == 2 ? StatusLineInstaller.CarriedText(parts[1]) : null;
        }
    }

    [Fact]
    public void AnotherFormRoundTripsTheUsersStatusLine()
    {
        const string helper = "C:/Users/me/AppData/Local/Pinch/bin/notifier-hook.exe";
        const string theirs = "{\n  \"model\": \"opus\",\n  \"statusLine\": {\n    \"type\": \"command\",\n    \"command\": \"mine.ps1\"\n  }\n}\n";
        var form = new ArrowForm();
        var installed = StatusLineInstaller.Install(theirs, helper, form);
        Assert.Contains("\"command\": \"mine.ps1\"", StatusLineInstaller.Previous(installed, form));
        Assert.Equal(theirs, StatusLineInstaller.Uninstall(installed, helper, form));
    }
}
