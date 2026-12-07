namespace Pinch.Core;

/// <summary>The steps of "Uninstall Pinch", in the order they run.</summary>
public enum UninstallStep { Hooks, LoginItem, Preferences, Data, App }

/// <summary>The real work of each step, replaceable so order and failure rules are testable.</summary>
public interface IUninstallActions
{
    /// <summary>The settings files to clean, from <see cref="UninstallPlan.SettingsFiles"/>.</summary>
    IReadOnlyList<string> SettingsFiles { get; }
    /// <summary>Removes this copy's hooks and status line from one file; returns the backup it wrote, if the file changed.</summary>
    string? RemoveHooks(string file);
    void DisableLoginItem();
    void DeletePreferences();
    void DeleteData();
    void MoveAppAway();
}

public sealed record UninstallReport(IReadOnlyList<string> Backups, string? FailedFile, string? FailedMessage, IReadOnlyList<UninstallStep> Problems)
{
    public bool Finished => FailedFile is null;
}

/// <summary>Port of <c>Uninstaller.swift</c>.</summary>
public static class UninstallPlan
{
    public static readonly IReadOnlyList<UninstallStep> Steps =
        [UninstallStep.Hooks, UninstallStep.LoginItem, UninstallStep.Preferences, UninstallStep.Data, UninstallStep.App];

    /// <summary>The file in use first, then the standard one and each WSL file, once each. A test override is the only file.</summary>
    public static IReadOnlyList<string> SettingsFiles(string chosen, string standard, bool testOverride, IEnumerable<string> wslFiles)
    {
        if (testOverride) return [chosen];
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<string>();
        foreach (var f in new[] { chosen, standard }.Concat(wslFiles))
            if (seen.Add(f.Replace('\\', '/').TrimEnd('/'))) result.Add(f);
        return result;
    }

    /// <summary>Hooks first: when a file can't be cleaned, stop before deleting the helper it points at. Later steps each run even after a failure.</summary>
    public static UninstallReport Run(IUninstallActions actions, Func<Exception, string> describe)
    {
        var backups = new List<string>();
        foreach (var file in actions.SettingsFiles)
        {
            try { if (actions.RemoveHooks(file) is { } backup) backups.Add(backup); }
            catch (Exception e) { return new UninstallReport(backups, file, describe(e), []); }
        }
        var problems = new List<UninstallStep>();
        void Try(UninstallStep step, Action action)
        {
            try { action(); } catch { problems.Add(step); }
        }
        Try(UninstallStep.LoginItem, actions.DisableLoginItem);
        Try(UninstallStep.Preferences, actions.DeletePreferences);
        Try(UninstallStep.Data, actions.DeleteData);
        Try(UninstallStep.App, actions.MoveAppAway);
        return new UninstallReport(backups, null, null, problems);
    }
}
