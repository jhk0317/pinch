using Pinch.Core;

namespace Pinch.Hook;

/// <summary>The helper's two modes, with stdin, stdout, environment, clock and paths passed in (so tests can run it in-process).</summary>
public static class Helper
{
    /// <returns>Always 0.</returns>
    public static int Run(string[] args, Stream stdin, TextWriter stdout, IReadOnlyDictionary<string, string> environment,
        string? executablePath, DateTimeOffset now, TimeSpan previousCap)
    {
        try
        {
            if (Paths(environment, executablePath) is not { } paths) return 0;
            var input = ReadAll(stdin);
            if (args.Length > 0 && args[0] == StatusLineInstaller.Mode)
                StatusLineMode.Run(paths, input, args.Length > 1 ? args[1] : null, stdout, environment, now, previousCap);
            else
                HookMode.Run(paths, input, environment, now);
        }
        catch
        {
            // Exit 0 whatever happened; a lost event is better than a failed hook.
        }
        return 0;
    }

    /// <summary><c>NOTIFIER_ROOT</c>, else the data folder two levels above the helper (<c>&lt;root&gt;\bin\notifier-hook.exe</c>).</summary>
    static AppPaths? Paths(IReadOnlyDictionary<string, string> environment, string? executablePath)
    {
        if (environment.TryGetValue(AppPaths.RootOverrideKey, out var root) && !string.IsNullOrEmpty(root)) return new AppPaths(root);
        return executablePath is null ? null : AppPaths.FromHelper(executablePath);
    }

    static byte[] ReadAll(Stream stdin)
    {
        using var buffer = new MemoryStream();
        stdin.CopyTo(buffer);
        return buffer.ToArray();
    }
}
