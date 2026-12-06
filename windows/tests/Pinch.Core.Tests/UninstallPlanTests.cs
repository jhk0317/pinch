namespace Pinch.Core.Tests;

public class UninstallPlanTests
{
    sealed class Fake(params string[] files) : IUninstallActions
    {
        public List<string> Calls = [];
        public HashSet<string> Fail = [];
        public IReadOnlyList<string> SettingsFiles => files;
        void Do(string name) { Calls.Add(name); if (Fail.Contains(name)) throw new IOException("boom " + name); }
        public string? RemoveHooks(string file) { Do("hooks:" + file); return file + ".bak"; }
        public void DisableLoginItem() => Do("login");
        public void DeletePreferences() => Do("prefs");
        public void DeleteData() => Do("data");
        public void MoveAppAway() => Do("app");
    }

    [Fact]
    public void UninstallFilesChosenFirstNoDuplicates()
    {
        Assert.Equal(["D:/c/settings.json", "C:/h/settings.json", "//wsl/x"],
            UninstallPlan.SettingsFiles("D:/c/settings.json", "C:/h/settings.json", false, ["//wsl/x", "c:/H/SETTINGS.json"]));
        Assert.Equal(["c:/H/settings.JSON"], UninstallPlan.SettingsFiles("c:/H/settings.JSON", "C:/h/settings.json", false, []));
        Assert.Equal(["T/s.json"], UninstallPlan.SettingsFiles("T/s.json", "C:/h/settings.json", true, ["//wsl/x"]));
        Assert.Equal([UninstallStep.Hooks, UninstallStep.LoginItem, UninstallStep.Preferences, UninstallStep.Data, UninstallStep.App], UninstallPlan.Steps);
    }

    [Fact]
    public void UninstallStopsOnHookFailure()
    {
        var a = new Fake("a", "b") { Fail = ["hooks:a"] };
        var r = UninstallPlan.Run(a, e => e.Message);
        Assert.Equal(["hooks:a"], a.Calls);
        Assert.Equal("a", r.FailedFile);
        Assert.Equal("boom hooks:a", r.FailedMessage);
        Assert.Empty(r.Problems);
    }

    [Fact]
    public void LaterStepsRunAfterAFailure()
    {
        var a = new Fake("a", "b") { Fail = ["login", "data"] };
        var r = UninstallPlan.Run(a, e => e.Message);
        Assert.Equal(["hooks:a", "hooks:b", "login", "prefs", "data", "app"], a.Calls);
        Assert.Equal(["a.bak", "b.bak"], r.Backups);
        Assert.Null(r.FailedFile);
        Assert.Equal([UninstallStep.LoginItem, UninstallStep.Data], r.Problems);
    }
}
