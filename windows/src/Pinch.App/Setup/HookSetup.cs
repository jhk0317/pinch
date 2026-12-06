using System.IO;
using Pinch.Core;

namespace Pinch.App;

/// <summary>
/// The helper isn't in the data folder and none ships next to Pinch.exe: hooks or a status line pointing at it would
/// make every Claude Code event fail, so nothing is written (<c>error.helperMissing</c>).
/// </summary>
public sealed class HelperMissingException(string helperPath)
    : IOException("The hook helper is missing: " + helperPath)
{
    public string HelperPath { get; } = helperPath;
}

/// <summary>What <see cref="HookSetup.RefreshHelper"/> did (logged at start).</summary>
public enum HelperRefresh { NoBundledHelper, UpToDate, Copied, Skipped }

/// <summary>
/// Puts the hook helper in the data folder and adds or removes Pinch's hooks in Claude Code's settings (port of the
/// Mac's <c>HookSetup.swift</c>, inventory §3). The helper is copied from the app folder to
/// <c>&lt;root&gt;\bin\notifier-hook.exe</c>, so app updates reach the hooks and moving the app never breaks them.
/// </summary>
public sealed class HookSetup(AppPaths paths, string settingsPath, string? bundledHelper = null)
{
    const int CopyAttempts = 3;
    static readonly TimeSpan RetryDelay = TimeSpan.FromMilliseconds(200);

    public AppPaths Paths { get; } = paths;
    public string SettingsPath { get; } = settingsPath;
    /// <summary>The helper shipped next to Pinch.exe.</summary>
    public string BundledHelper { get; } = bundledHelper ?? Path.Combine(AppContext.BaseDirectory, AppPaths.HelperFileName);

    /// <summary>The installed command (exec form: the helper's path with forward slashes).</summary>
    public string Command => HookInstaller.WindowsCommand(Paths.HelperExecutable);
    /// <summary>Finds this copy's entries only, so removing a dev copy's hooks leaves the real app's alone.</summary>
    public string Marker => Command;

    /// <summary>
    /// Copies the shipped helper over the installed one when it is missing or differs (SHA-256), through a temporary
    /// file and an atomic replace, so a running hook never sees half a file. A hook running right now can hold the
    /// target: retried, then skipped with a log line; this never fails the launch.
    /// </summary>
    public HelperRefresh RefreshHelper()
    {
        if (!File.Exists(BundledHelper)) return HelperRefresh.NoBundledHelper;
        var source = File.ReadAllBytes(BundledHelper);
        byte[]? installed = null;
        try { if (File.Exists(Paths.HelperExecutable)) installed = File.ReadAllBytes(Paths.HelperExecutable); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { installed = null; }
        if (!HelperFiles.NeedsCopy(source, installed)) return HelperRefresh.UpToDate;
        Directory.CreateDirectory(Paths.Bin);
        var temporary = Path.Combine(Paths.Bin, $".notifier-hook.tmp-{Guid.NewGuid():N}");
        try
        {
            File.WriteAllBytes(temporary, source);
            for (var attempt = 1; ; attempt++)
            {
                try
                {
                    File.Move(temporary, Paths.HelperExecutable, overwrite: true);
                    return HelperRefresh.Copied;
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    if (attempt >= CopyAttempts)
                    {
                        Log.Write($"helper: could not replace {Paths.HelperExecutable} ({e.Message}); skipped");
                        return HelperRefresh.Skipped;
                    }
                    Thread.Sleep(RetryDelay);
                }
            }
        }
        finally
        {
            try { if (File.Exists(temporary)) File.Delete(temporary); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }

    /// <summary>Refreshes the helper; throws <see cref="HelperMissingException"/> when it still isn't in the data folder.</summary>
    public void EnsureHelper()
    {
        RefreshHelper();
        if (!File.Exists(Paths.HelperExecutable)) throw new HelperMissingException(Paths.HelperExecutable);
    }

    public bool IsInstalled
    {
        get
        {
            try { return new SettingsFile(SettingsPath).Read() is { } current && HookInstaller.IsInstalled(current.Text, Command); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InstallerException) { return false; }
        }
    }

    /// <summary>
    /// Copies the helper, then adds the hooks. Returns the backup of the previous settings (null when there was no file).
    /// Throws <see cref="HelperMissingException"/> without touching the settings when the helper still isn't there.
    /// </summary>
    public string? Install()
    {
        EnsureHelper();
        var file = new SettingsFile(SettingsPath);
        var current = file.Read();
        var updated = HookInstaller.Install(current?.Text, HookInstaller.WindowsEntry(Paths.HelperExecutable));
        return file.Write(updated, current, DateTimeOffset.Now);
    }

    /// <summary>Removes this copy's hooks. Returns the backup, or null when nothing changed (no file, or no entries of ours).</summary>
    public string? Uninstall() => RemoveHooks(SettingsPath, Marker);

    /// <summary>Removes the entries containing <paramref name="marker"/> from <paramref name="path"/>; the backup, or null when nothing changed.</summary>
    public static string? RemoveHooks(string path, string marker)
    {
        var file = new SettingsFile(path);
        if (file.Read() is not { } current) return null;
        var updated = HookInstaller.Uninstall(current.Text, marker);
        // Compared with the file as Pinch would write it, so a hand-formatted file without our entries isn't rewritten.
        var unchanged = updated == current.Text || updated == OrderedJson.Serialize(HookInstaller.Load(current.Text));
        return unchanged ? null : file.Write(updated, current, DateTimeOffset.Now);
    }

    /// <summary>Rewrites this copy's hooks when they use an older command form. Returns the backup when it changed the file.</summary>
    public string? UpgradeIfNeeded()
    {
        if (new SettingsFile(SettingsPath).Read() is not { } current || !HookInstaller.NeedsUpgrade(current.Text, Marker, Command)) return null;
        return Install();
    }

    /// <summary>The words for a failed install or removal: <c>error.invalidJSON</c>, <c>error.shape</c>, else <c>error.generic</c>.</summary>
    public static string Message(Exception error, Strings strings) => StatusLineSetup.Message(error, strings);
}
