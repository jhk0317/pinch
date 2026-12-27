namespace Pinch.Core;

/// <summary>Tells a session's VS Code window apart by title ("file - folder - Visual Studio Code").</summary>
public static class VsCodeWindows
{
    const string WorkspaceSuffix = " (Workspace)";

    /// <summary>
    /// The index of the window open on the session's folder, else on its nearest parent folder (claude can run in a
    /// subfolder of what is open). null when no title says so, except when <paramref name="hostsTheSession"/> (the
    /// windows are those of the VS Code that claude runs under) leaves only one.
    /// </summary>
    /// <param name="titles">The windows' titles, front first.</param>
    public static int? Pick(IReadOnlyList<string> titles, string folder, bool hostsTheSession)
    {
        if (hostsTheSession && titles.Count == 1) return 0;
        var parts = titles.Select(Parts).ToList();
        var names = folder.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries).Where(n => !n.EndsWith(':'));
        foreach (var name in names.Reverse())
        {
            var index = parts.FindIndex(p => p.Contains(name, StringComparer.OrdinalIgnoreCase));
            if (index >= 0) return index;
        }
        return null;
    }

    static List<string> Parts(string title) =>
        title.Split([" - ", " — "], StringSplitOptions.TrimEntries)
            .Select(p => p.EndsWith(WorkspaceSuffix, StringComparison.Ordinal) ? p[..^WorkspaceSuffix.Length] : p).ToList();
}
