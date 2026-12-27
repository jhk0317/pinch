namespace Pinch.Core;

/// <summary>A <c>codex</c> program running in a terminal.</summary>
public sealed record TerminalProcess(int Pid, string Folder, IReadOnlyDictionary<string, string> Environment);

/// <summary>
/// Finds the terminal a Codex session shows in when Codex's shared server ran the hook. The server passes on the terminal
/// that first started it, which is usually another tab (docs/verification.md, 2026-12-27). Port of <c>CodexTerminal.swift</c>;
/// Windows has no tty, so an origin whose terminal was found no longer says <c>via_server</c>.
/// </summary>
public static class CodexTerminal
{
    /// <param name="known">Where this session was found before.</param>
    /// <param name="claimed">The terminals of other sessions.</param>
    public static Origin Resolve(Origin origin, string cwd, IReadOnlyList<TerminalProcess> terminals, IReadOnlySet<int> claimed, Origin? known)
    {
        if (origin.ViaServer != true) return origin;
        var result = origin with { TermProgram = null, WtSession = null };
        // VS Code and the Codex app start their own server: the session shows there.
        if (origin.Entrypoint is { } entrypoint && entrypoint != "codex-cli") return result;
        var found = known is { ViaServer: not true, ClaudePid: not null } ? known with { Entrypoint = origin.Entrypoint } : null;
        if (found is not null && terminals.Any(t => t.Pid == found.ClaudePid)) return found;
        var here = terminals.Where(t => IsIn(t, cwd)).ToList();
        var free = here.Where(t => !claimed.Contains(t.Pid)).ToList();
        // Its terminal was closed; the server still reports the end of the turn. Keep the process that is gone, so the
        // session goes too: the server's own lives on.
        if (found is not null && free.Count != 1) return found;
        // All taken: one of them moved on to this session (`/new`, `/resume`).
        var matches = free.Count == 0 ? here : free;
        if (matches is [var match])
            return result with { TermProgram = Env(match, "TERM_PROGRAM"), WtSession = Env(match, "WT_SESSION"), ClaudePid = match.Pid, ViaServer = null };
        // Several in this folder: only what they all run in. Windows Terminal's tab is then picked by its title.
        if (matches.Count > 0 && matches.All(t => Env(t, "WT_SESSION") is not null)) result = result with { WtSession = Env(matches[0], "WT_SESSION") };
        if (matches.Select(t => Env(t, "TERM_PROGRAM")).Distinct().ToList() is [{ } program]) result = result with { TermProgram = program };
        return result;
    }

    /// <summary>
    /// The rest of a turn whose terminal was closed and whose session is gone already: the server ran on. Taken as news it
    /// would bring the session back for good, as the server's own process lives on, with an alert that leads nowhere.
    /// </summary>
    public static bool IsLeftover(HookEvent e, bool known, IReadOnlyList<TerminalProcess> terminals) =>
        !known && e.Origin.ViaServer == true && e.Origin.Entrypoint is null or "codex-cli" && e.Event is not ("SessionStart" or "UserPromptSubmit")
        && !terminals.Any(t => IsIn(t, e.Cwd ?? ""));

    /// <summary>Not a server, <c>codex exec</c> or one of Codex's own helpers.</summary>
    public static bool IsInteractive(IReadOnlyList<string> arguments) =>
        !arguments.Any(a => a is "app-server" or "exec" or "e" or "mcp-server" or "exec-server" || a.StartsWith("--codex-run-as", StringComparison.Ordinal));

    static string? Env(TerminalProcess terminal, string name) => terminal.Environment.TryGetValue(name, out var value) && value.Length > 0 ? value : null;

    static bool IsIn(TerminalProcess terminal, string folder) => Canonical(terminal.Folder).Equals(Canonical(folder), StringComparison.OrdinalIgnoreCase);

    static string Canonical(string path)
    {
        var plain = path.Replace('/', '\\');
        if (plain.StartsWith(@"\\?\", StringComparison.Ordinal)) plain = plain[4..];
        return plain.TrimEnd('\\');
    }
}
