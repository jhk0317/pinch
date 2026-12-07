namespace Pinch.Core;

/// <summary>
/// Where a click on a session should take the person. Port of <c>NavigationTarget.swift</c>, in the order the
/// Windows spec gives: WSL distro, Windows Terminal, VS Code, a console or app with a known claude PID, else nothing.
/// </summary>
public abstract record NavigationTarget
{
    public sealed record WindowsTerminal(string WtSession) : NavigationTarget;
    public sealed record VsCode(string Folder) : NavigationTarget;
    public sealed record Wsl(string Distro, string? WtSession) : NavigationTarget;
    /// <summary>A plain console window (conhost) of the process <see cref="ClaudePid"/>.</summary>
    public sealed record Console(int ClaudePid) : NavigationTarget;
    /// <summary>Any other app that hosts the session (JetBrains, Claude desktop): raise the process's ancestor window.</summary>
    public sealed record App(int ClaudePid) : NavigationTarget;
    public sealed record None : NavigationTarget
    {
        public static readonly None Instance = new();
    }

    public static NavigationTarget Resolve(Origin origin, string? cwd)
    {
        if (!string.IsNullOrEmpty(origin.WslDistro)) return new Wsl(origin.WslDistro, Blank(origin.WtSession));
        if (Blank(origin.WtSession) is { } wt) return new WindowsTerminal(wt);
        if (origin.TermProgram == "vscode" || origin.Entrypoint == "claude-vscode") return new VsCode(cwd ?? "");
        if (origin.ClaudePid is { } pid)
        {
            // No terminal program and a command-line entrypoint: the session runs in a plain console.
            var plain = string.IsNullOrEmpty(origin.TermProgram) && (string.IsNullOrEmpty(origin.Entrypoint) || origin.Entrypoint == "cli");
            return plain ? new Console(pid) : new App(pid);
        }
        return None.Instance;
    }

    static string? Blank(string? s) => string.IsNullOrEmpty(s) ? null : s;
}
