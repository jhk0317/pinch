namespace Pinch.Core;

/// <summary>
/// The data folder shared by the app and the hook helper (Windows spec §6.1): <c>events/</c>, <c>state.json</c>,
/// <c>usage.json</c>, <c>statusline.json</c>, <c>bin/notifier-hook.exe</c>. Mirrors the Mac <c>AppPaths</c>.
/// </summary>
public sealed class AppPaths(string root)
{
    public const string RootOverrideKey = "NOTIFIER_ROOT";
    public const string AppName = "Pinch";

    public static string HelperFileName => OperatingSystem.IsWindows() ? "notifier-hook.exe" : "notifier-hook";

    public string Root { get; } = root;

    /// <summary>The helper lives at <c>&lt;root&gt;/bin/notifier-hook.exe</c>, so it finds the spool without any config.</summary>
    public static AppPaths FromHelper(string helperPath) =>
        new(Path.GetDirectoryName(Path.GetDirectoryName(Path.GetFullPath(helperPath)))!);

    /// <summary><c>NOTIFIER_ROOT</c> if set, else <c>%LOCALAPPDATA%\Pinch</c>.</summary>
    public static AppPaths Default(IReadOnlyDictionary<string, string> environment)
    {
        if (environment.TryGetValue(RootOverrideKey, out var root) && !string.IsNullOrEmpty(root)) return new AppPaths(root);
        return new AppPaths(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), AppName));
    }

    public string Events => Path.Combine(Root, "events");
    public string Bin => Path.Combine(Root, "bin");
    public string HelperExecutable => Path.Combine(Bin, HelperFileName);
    public string StateFile => Path.Combine(Root, "state.json");
    /// <summary>Held while the app runs, so a second copy refuses to start.</summary>
    public string LockFile => Path.Combine(Root, ".lock");
    /// <summary>The latest usage the status line saw, written by the helper.</summary>
    public string UsageFile => Path.Combine(Root, "usage.json");
    /// <summary>What the app tells the helper's status line mode.</summary>
    public string StatusLineConfig => Path.Combine(Root, "statusline.json");

    /// <summary>Deletes what Pinch writes under <see cref="Root"/>, then the folder itself only if nothing else is left.</summary>
    public void RemoveOwnedItems()
    {
        foreach (var dir in new[] { Bin, Events }) if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        foreach (var file in new[] { StateFile, LockFile, UsageFile, StatusLineConfig }) if (File.Exists(file)) File.Delete(file);
        if (Directory.Exists(Root) && !Directory.EnumerateFileSystemEntries(Root).Any()) Directory.Delete(Root);
    }
}
