namespace Pinch.Core;

/// <summary>
/// Where a click on a session should take the person. Port of <c>NavigationTarget.swift</c>, in the order the
/// Windows spec gives: WSL distro, the Claude desktop app, VS Code, Windows Terminal, a console or app with a known claude PID, else nothing.
/// </summary>
public abstract record NavigationTarget
{
    public sealed record WindowsTerminal(string WtSession) : NavigationTarget;
    public sealed record VsCode(string Folder) : NavigationTarget;
    public sealed record Wsl(string Distro, string? WtSession) : NavigationTarget;
    /// <summary>A plain console window (conhost) of the process <see cref="ClaudePid"/>.</summary>
    public sealed record Console(int ClaudePid) : NavigationTarget;
    /// <summary>Any other app that hosts the session (JetBrains): raise the process's ancestor window.</summary>
    public sealed record App(int ClaudePid) : NavigationTarget;
    /// <summary>The Claude desktop app (its Code tab). It has one window, so the claude process needn't be alive or known.</summary>
    public sealed record Desktop(int? ClaudePid) : NavigationTarget;
    public sealed record None : NavigationTarget
    {
        public static readonly None Instance = new();
    }

    public static NavigationTarget Resolve(Origin origin, string? cwd)
    {
        if (!string.IsNullOrEmpty(origin.WslDistro)) return new Wsl(origin.WslDistro, Blank(origin.WtSession));
        // Before Windows Terminal: an app started from one of its tabs passes that tab's WT_SESSION on.
        if (origin.IsClaudeDesktop) return new Desktop(origin.ClaudePid);
        if (origin.Entrypoint == "codex-desktop") return origin.ClaudePid is { } app ? new App(app) : None.Instance;
        if (origin.IsVsCode) return new VsCode(cwd ?? "");
        if (Blank(origin.WtSession) is { } wt) return new WindowsTerminal(wt);
        // Codex's shared server ran the hook and the session's own terminal wasn't found: the server's is another session's.
        if (origin.ViaServer == true) return None.Instance;
        if (origin.ClaudePid is { } pid)
        {
            // No terminal program and a command-line entrypoint: the session runs in a plain console.
            var plain = string.IsNullOrEmpty(origin.TermProgram) && (string.IsNullOrEmpty(origin.Entrypoint) || origin.Entrypoint is "cli" or "codex-cli");
            return plain ? new Console(pid) : new App(pid);
        }
        return None.Instance;
    }

    static string? Blank(string? s) => string.IsNullOrEmpty(s) ? null : s;
}
