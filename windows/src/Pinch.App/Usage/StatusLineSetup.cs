using System.IO;
using Pinch.Core;

namespace Pinch.App;

/// <summary>
/// Pinch's status line in Claude Code's settings (Mac spec §5.11, port of <c>StatusLineSetup.swift</c>): added only
/// after the user agrees, with the §6.4 backups. A status line the user already had travels inside Pinch's command
/// (<see cref="StatusLineInstaller"/>), so it keeps running and comes back on removal.
/// </summary>
public sealed class StatusLineSetup(AppPaths paths, string settingsPath, string userProfile, string? bundledHelper = null)
{
    readonly WindowsStatusLineCommand form = new(userProfile);

    public string SettingsPath { get; } = settingsPath;
    string Marker => form.Marker(paths.HelperExecutable);

    public bool IsInstalled
    {
        get
        {
            try { return new SettingsFile(SettingsPath).Read() is { } current && StatusLineInstaller.IsInstalled(current.Text, Marker, form); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InstallerException) { return false; }
        }
    }

    /// <summary>Pinch's status line runs one the user had (Settings then offers "a usage line under your own").</summary>
    public bool ChainsAnother
    {
        get
        {
            try { return new SettingsFile(SettingsPath).Read() is { } current && StatusLineInstaller.Previous(current.Text, form) is not null; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InstallerException) { return false; }
        }
    }

    /// <summary>Puts the helper in place, writes the helper's settings first (they exist before it first runs), then the status line. Returns the backup, if any.</summary>
    /// <remarks>
    /// Like the Mac's <c>StatusLineSetup.install</c>, the helper is put in place first (<see cref="HookSetup.RefreshHelper"/>):
    /// a status line pointing at a missing helper would break Claude Code's status line. Without one, nothing is written.
    /// </remarks>
    public string? Install(AppPreferences prefs, Strings strings)
    {
        new HookSetup(paths, SettingsPath, bundledHelper).EnsureHelper();
        Update(prefs, strings);
        var file = new SettingsFile(SettingsPath);
        var current = file.Read();
        var updated = StatusLineInstaller.Install(current?.Text, paths.HelperExecutable, form);
        return file.Write(updated, current, DateTimeOffset.Now);
    }

    /// <summary>Takes Pinch's status line out (putting the user's back), and forgets the last reading. Returns the backup, if any.</summary>
    public string? Uninstall()
    {
        string? backup = null;
        var file = new SettingsFile(SettingsPath);
        if (file.Read() is { } current)
        {
            var updated = StatusLineInstaller.Uninstall(current.Text, Marker, form);
            if (updated != current.Text) backup = file.Write(updated, current, DateTimeOffset.Now);
        }
        foreach (var path in new[] { paths.UsageFile, paths.StatusLineConfig })
            try { File.Delete(path); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return backup;
    }

    /// <summary>Keeps the helper's copy of the settings it needs current (labels, thresholds, terminal line).</summary>
    public void Update(AppPreferences prefs, Strings strings)
    {
        try
        {
            Directory.CreateDirectory(paths.Root);
            StatusLineConfigs.Save(StatusLineConfigs.For(prefs, strings), paths.StatusLineConfig);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Write("could not write statusline.json: " + e.Message);
        }
    }

    /// <summary>The words for a failed install or removal (the Mac's <c>HookSetup.message(for:)</c>).</summary>
    public static string Message(Exception error, Strings strings, Agent agent = Agent.Claude) => error switch
    {
        HelperMissingException => strings.T("error.helperMissing"),
        InstallerException { Code: "invalidJSON" } => strings.T("error.invalidJSON", agent),
        InstallerException { Code: var code } when code.StartsWith("unexpectedShape:", StringComparison.Ordinal) =>
            strings.F(Strings.Key("error.shape", agent), code["unexpectedShape:".Length..]),
        _ => strings.F("error.generic", error.Message),
    };
}
