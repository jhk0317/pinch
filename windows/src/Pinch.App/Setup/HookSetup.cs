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
/// Puts the hook helper in the data folder and adds or removes Pinch's hooks in Claude Code's settings, or in Codex's
/// <c>hooks.json</c> (port of the Mac's <c>HookSetup.swift</c>, inventory §3). The helper is copied from the app folder to
/// <c>&lt;root&gt;\bin\notifier-hook.exe</c>, so app updates reach the hooks and moving the app never breaks them.
/// </summary>
public sealed class HookSetup(AppPaths paths, string settingsPath, string? bundledHelper = null, Agent agent = Agent.Claude)
{
    const int CopyAttempts = 3;
    static readonly TimeSpan RetryDelay = TimeSpan.FromMilliseconds(200);

    public AppPaths Paths { get; } = paths;
    public string SettingsPath { get; } = settingsPath;
    public Agent Agent { get; } = agent;
    /// <summary>The helper shipped next to Pinch.exe.</summary>
    public string BundledHelper { get; } = bundledHelper ?? Path.Combine(AppContext.BaseDirectory, AppPaths.HelperFileName);

    /// <summary>The installed command: for Claude Code the exec form (the helper's path with forward slashes), for Codex a shell line.</summary>
    public string Command => Agent == Agent.Codex ? HookInstaller.CodexCommand(Paths.HelperExecutable) : HookInstaller.WindowsCommand(Paths.HelperExecutable);
    /// <summary>Finds this copy's entries only, so removing a dev copy's hooks leaves the real app's alone.</summary>
    public string Marker => HookInstaller.WindowsCommand(Paths.HelperExecutable);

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
            try { return new SettingsFile(SettingsPath).Read() is { } current && HookInstaller.IsInstalled(current.Text, Command, Agent); }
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
        var updated = Agent == Agent.Codex ? HookInstaller.InstallCodex(current?.Text, Command)
            : HookInstaller.Install(current?.Text, HookInstaller.WindowsEntry(Paths.HelperExecutable));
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

    /// <summary>
    /// This copy's hooks are in <paramref name="path"/>, whole or in part. A file that can't be parsed counts when it
    /// mentions the helper: uninstall must stop on it, not pass it over.
    /// </summary>
    public static bool Holds(string path, string marker)
    {
        try
        {
            if (new SettingsFile(path).Read() is not { } current) return false;
            return HookInstaller.Uninstall(current.Text, marker) != OrderedJson.Serialize(HookInstaller.Load(current.Text));
        }
        catch (InstallerException)
        {
            try { return File.ReadAllText(path).Contains(marker, StringComparison.Ordinal); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>
    /// Rewrites this copy's hooks when they use an older command form. Returns the backup when it changed the file.
    /// Codex's form never changes: it would have to be trusted again.
    /// </summary>
    public string? UpgradeIfNeeded()
    {
        if (Agent == Agent.Codex) return null;
        if (new SettingsFile(SettingsPath).Read() is not { } current || !HookInstaller.NeedsUpgrade(current.Text, Marker, Command)) return null;
        return Install();
    }

    /// <summary>The words for a failed install or removal: <c>error.invalidJSON</c>, <c>error.shape</c>, else <c>error.generic</c>.</summary>
    public static string Message(Exception error, Strings strings, Agent agent = Agent.Claude) => StatusLineSetup.Message(error, strings, agent);
}

/// <summary>
/// Pinch's hooks and status line in one WSL distro's settings file (Windows spec §6.3), through the same
/// <see cref="SettingsFile"/> rules as Windows (backup, line ends and key order kept, UTF-8 without BOM), read and
/// written at its <c>\\wsl.localhost\…</c> path. The entries are <see cref="WslHookCommand"/>'s shell form, which runs
/// this copy's helper through <c>/mnt/&lt;drive&gt;/…</c>; they are recognised by that path.
/// </summary>
public sealed class WslHookSetup(AppPaths paths, WslEnvironment environment, string? bundledHelper = null)
{
    public WslEnvironment Environment { get; } = environment;
    public string SettingsPath => Environment.SettingsUncPath;
    public WslHookCommand Form { get; } = new(environment.Distro, paths.HelperExecutable);

    public bool IsInstalled => Check(text => HookInstaller.IsInstalled(text, Form.Command));
    public bool IsStatusLineInstalled => Check(text => StatusLineInstaller.IsInstalled(text, Form.Marker, Form));

    /// <summary>The file mentions this copy's helper (hooks or status line, even in a file that no longer parses): uninstall cleans it.</summary>
    public bool Mentioned => Check(text => text.Contains($"'{Form.Marker}'", StringComparison.Ordinal), raw: true);

    bool Check(Func<string, bool> test, bool raw = false)
    {
        if (SettingsPath.Length == 0) return false;
        try { return new SettingsFile(SettingsPath).Read() is { } current && test(current.Text); }
        catch (InstallerException) when (raw)
        {
            try { return test(File.ReadAllText(SettingsPath)); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InstallerException) { return false; }
    }

    /// <summary>Puts the helper in place (as Windows), then the hooks. Returns the backup, if any. Refuses a distro that can't run them.</summary>
    public string? Install()
    {
        if (!Environment.Installable) throw new InvalidOperationException("WSL distro " + Environment.Distro + " can't run Pinch's hooks: " + Environment.ReasonKey);
        new HookSetup(paths, SettingsPath, bundledHelper).EnsureHelper();
        var file = new SettingsFile(SettingsPath);
        var current = file.Read();
        var updated = HookInstaller.Install(current?.Text, Form.Entry(""));
        return file.Write(updated, current, DateTimeOffset.Now);
    }

    /// <summary>Adds Pinch's status line (carrying the distro's own). Returns the backup, if any.</summary>
    public string? InstallStatusLine()
    {
        if (!Environment.Installable) throw new InvalidOperationException("WSL distro " + Environment.Distro + " can't run Pinch's status line: " + Environment.ReasonKey);
        new HookSetup(paths, SettingsPath, bundledHelper).EnsureHelper();
        var file = new SettingsFile(SettingsPath);
        var current = file.Read();
        var updated = StatusLineInstaller.Install(current?.Text, paths.HelperExecutable, Form);
        return file.Write(updated, current, DateTimeOffset.Now);
    }

    /// <summary>
    /// This copy's hooks and status line out (the distro's own status line comes back): the hooks' backup, else the
    /// status line's, else null when nothing changed. Works whether or not the distro can run Windows programs now.
    /// </summary>
    public string? Uninstall()
    {
        if (SettingsPath.Length == 0) return null;
        var hooksBackup = HookSetup.RemoveHooks(SettingsPath, Form.Marker);
        var lineBackup = UninstallStatusLine();
        return hooksBackup ?? lineBackup;
    }

    /// <summary>Only this copy's status line out (the distro's own comes back). The backup, or null when nothing changed.</summary>
    public string? UninstallStatusLine()
    {
        if (SettingsPath.Length == 0) return null;
        var file = new SettingsFile(SettingsPath);
        if (file.Read() is not { } current) return null;
        var updated = StatusLineInstaller.Uninstall(current.Text, Form.Marker, Form);
        return updated == current.Text ? null : file.Write(updated, current, DateTimeOffset.Now);
    }
}
