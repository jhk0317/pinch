using Pinch.Core;

namespace Pinch.Hook;

/// <summary>One hook event: slimmed, stamped with where the session runs, dropped into the spool.</summary>
static class HookMode
{
    public static void Run(AppPaths paths, byte[] input, IReadOnlyDictionary<string, string> environment, DateTimeOffset now, Agent agent)
    {
        // Codex runs its hooks under a shell: the nearest codex above it is the session's process, or the server's.
        var pid = agent == Agent.Codex
            ? ProcessAncestry.Find(Environment.ProcessId, name => name.Equals("codex.exe", StringComparison.OrdinalIgnoreCase))
            : ClaudePid(environment);
        var viaServer = agent == Agent.Codex && pid is { } codex && ProcessDetails.IsCodexServer(codex);
        var e = HookPayload.MakeEvent(input, environment, pid, tty: null, now, agent, viaServer);
        Directory.CreateDirectory(paths.Events);
        new EventSpool(paths.Events).Write(e);
    }

    /// <summary>
    /// <c>CLAUDE_PID</c> when Claude Code sets it; else the nearest <c>claude.exe</c> above this process, else the
    /// nearest <c>node.exe</c> (an npm install). Inside WSL there is no Windows process to find: the Linux PID
    /// travels in <c>PINCH_WSL_PID</c> instead (Origin.WslPid).
    /// </summary>
    static int? ClaudePid(IReadOnlyDictionary<string, string> environment)
    {
        if (environment.TryGetValue("CLAUDE_PID", out var raw) && int.TryParse(raw, out var pid)) return pid;
        if (environment.ContainsKey("PINCH_WSL_DISTRO")) return null;
        return ProcessAncestry.Find(Environment.ProcessId, name => name.Equals("claude.exe", StringComparison.OrdinalIgnoreCase))
            ?? ProcessAncestry.Find(Environment.ProcessId, name => name.Equals("node.exe", StringComparison.OrdinalIgnoreCase));
    }
}
