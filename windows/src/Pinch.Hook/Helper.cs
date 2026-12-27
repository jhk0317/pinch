using Pinch.Core;

namespace Pinch.Hook;

/// <summary>The helper's modes (a Claude Code hook, a Codex hook with <c>codex</c>, the status line), with stdin, stdout, environment, clock and paths passed in (so tests can run it in-process).</summary>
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
                HookMode.Run(paths, input, environment, now, args.Length > 0 && args[0] == "codex" ? Agent.Codex : Agent.Claude);
        }
        catch
        {
            // Exit 0 whatever happened; a lost event is better than a failed hook.
        }
        return 0;
    }

    /// <summary>
    /// A helper installed in a data folder (<c>&lt;root&gt;\bin\notifier-hook.exe</c>) always writes there:
    /// <c>NOTIFIER_ROOT</c> can leak into a long-lived terminal and must not send a real session's events
    /// elsewhere. The override only steers a helper run from outside a data folder (a build folder in tests).
    /// Mirrors the Mac <c>AppPaths.forHelper</c>.
    /// </summary>
    static AppPaths? Paths(IReadOnlyDictionary<string, string> environment, string? executablePath)
    {
        var installed = executablePath is not null && string.Equals(
            Path.GetFileName(Path.GetDirectoryName(Path.GetFullPath(executablePath))), "bin", StringComparison.OrdinalIgnoreCase);
        if (!installed && environment.TryGetValue(AppPaths.RootOverrideKey, out var root) && !string.IsNullOrEmpty(root)) return new AppPaths(root);
        return executablePath is null ? null : AppPaths.FromHelper(executablePath);
    }

    static byte[] ReadAll(Stream stdin)
    {
        using var buffer = new MemoryStream();
        stdin.CopyTo(buffer);
        var bytes = buffer.ToArray();
        // Windows PowerShell 5.1 (and some shells and scripts) put a UTF-8 BOM in front of piped text; the JSON parser rejects it.
        return bytes is [0xEF, 0xBB, 0xBF, ..] ? bytes[3..] : bytes;
    }
}
