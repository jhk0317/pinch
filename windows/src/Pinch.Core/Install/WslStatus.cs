namespace Pinch.Core;

/// <summary>What a WSL distro's probe said (<see cref="WslStatus.ProbeScript"/>).</summary>
public sealed record WslProbe(string? Home, bool HasClaude, bool Interop);

/// <summary>
/// How a distro took the probe: <see cref="Answered"/> (its home is known), <see cref="CannotRun"/> (it finished in time
/// without a home: no <c>/bin/sh</c>, e.g. <c>docker-desktop-data</c>, so Claude Code can't run there either), or
/// <see cref="NoAnswer"/> (nothing in time: it may be starting, and may hold Pinch's hooks).
/// </summary>
public enum WslReach { Answered, CannotRun, NoAnswer }

/// <summary>A probe's outcome: how the distro answered, and what it said.</summary>
public sealed record WslProbeResult(WslReach Reach, WslProbe Probe);

/// <summary>One distro as the last look saw it: how it answered, and whether Pinch's hooks are in its settings file.</summary>
public sealed record WslHookRow(string Distro, WslReach Reach, bool HooksInstalled);

/// <summary>One distro as uninstall sees it: how it answered the probe, its settings file mentions this copy's helper.</summary>
public sealed record WslUninstallRow(string Distro, WslReach Reach, bool Mentioned, string SettingsFile);

/// <summary>The WSL files uninstall cleans, and the distros that didn't answer in time (any of them stops the uninstall).</summary>
public sealed record WslUninstallFiles(IReadOnlyList<string> Files, IReadOnlyList<string> Unanswered)
{
    public bool CanProceed => Unanswered.Count == 0;
}

/// <summary>
/// The rules behind the WSL rows (Windows spec §6.3, inventory §3 and §10): which distros Pinch can install into, and
/// how the answers of <c>wsl.exe</c> read. Running <c>wsl.exe</c> is the app's job (<c>WslEnvironments</c>).
/// </summary>
public static class WslStatus
{
    public const string NoInteropKey = "settings.environments.wsl.noInterop";
    public const string NoClaudeKey = "settings.environments.wsl.noClaude";

    /// <summary>
    /// The read-only probe, run with plain <c>sh -c</c> (no rc files) and <see cref="ClaudeLookup"/> as <c>$1</c>: the home
    /// folder, whether <c>~/.local/bin/claude</c> or <c>~/.claude/</c> is there, and whether Windows programs can run there
    /// (the WSLInterop binfmt entry; <c>-late</c> on newer WSL) come first, so they are known even when the user's shell
    /// files misbehave (a <c>~/.bashrc</c> ending in <c>exec zsh</c>). Then claude's path through <c>bash -lic</c> when bash
    /// is there (login and interactive, so ~/.profile and ~/.bashrc set PATH, e.g. nvm's), else <c>sh -lc</c> (Ubuntu's sh
    /// is dash and reads neither).
    /// </summary>
    public const string ProbeScript =
        "printf 'home=%s\n' \"$HOME\"; "
        + "if [ -x \"$HOME/.local/bin/claude\" ] || [ -d \"$HOME/.claude\" ]; then echo claudeHome=yes; else echo claudeHome=; fi; "
        + "printf 'interop=%s\n' \"$(cat /proc/sys/fs/binfmt_misc/WSLInterop /proc/sys/fs/binfmt_misc/WSLInterop-late 2>/dev/null | head -n 1)\"; "
        + "if command -v bash >/dev/null 2>&1; then bash -lic \"$1\" </dev/null; else sh -lc \"$1\" </dev/null; fi";

    /// <summary>The part of the probe that needs the user's shell setup: where <c>claude</c> is on its PATH.</summary>
    public const string ClaudeLookup = "printf 'claude=%s\n' \"$(command -v claude)\"";

    /// <summary>
    /// Reads a probe run: answered when it printed the home (even if the claude lookup then ran out of time); else
    /// no answer when it ran out of time; else it finished without a home and can't run the probe at all.
    /// </summary>
    public static WslProbeResult ReadProbe(int? exitCode, string output, bool timedOut)
    {
        var probe = ParseProbe(output);
        var reach = probe.Home is not null ? WslReach.Answered : timedOut ? WslReach.NoAnswer : WslReach.CannotRun;
        return new WslProbeResult(reach, probe);
    }

    /// <summary>
    /// Uninstall's WSL files: every answered distro whose file mentions this copy's helper. A distro that didn't answer
    /// in time can't be checked, and its hooks would point at the helper uninstall deletes: then uninstall must stop
    /// before removing anything (<see cref="WslUninstallFiles.Unanswered"/>). A distro that can't run the probe can't run
    /// Claude Code (or have been given Pinch's hooks) either: it is passed over.
    /// </summary>
    public static WslUninstallFiles UninstallFiles(IEnumerable<WslUninstallRow> rows)
    {
        var list = rows.ToList();
        return new WslUninstallFiles([.. list.Where(r => r.Reach == WslReach.Answered && r.Mentioned).Select(r => r.SettingsFile)],
            [.. list.Where(r => r.Reach == WslReach.NoAnswer).Select(r => r.Distro)]);
    }

    /// <summary>
    /// The distros known to have Pinch's hooks after a look (kept across launches, since looking starts a stopped distro):
    /// each that answered with the hooks, and each remembered one that didn't answer this time. One that answered
    /// without them, can't run the probe, or is gone from the list is forgotten.
    /// </summary>
    public static IReadOnlyList<string> RememberHookDistros(IReadOnlyList<string> previous, IEnumerable<WslHookRow> rows) =>
        [.. rows.Where(r => r.Reach == WslReach.Answered ? r.HooksInstalled
            : r.Reach == WslReach.NoAnswer && previous.Contains(r.Distro, StringComparer.OrdinalIgnoreCase)).Select(r => r.Distro)];

    /// <summary>
    /// A distro gets Pinch's hooks only when its hooks can run the Windows helper (interop on) and Claude Code is there.
    /// Otherwise the row is shown, not chosen, with the reason (a <c>Localizable.strings</c> key).
    /// </summary>
    public static (bool Installable, string? ReasonKey) Installable(bool interop, bool hasClaude) =>
        !interop ? (false, NoInteropKey) : !hasClaude ? (false, NoClaudeKey) : (true, null);

    /// <summary>The names <c>wsl.exe -l -q</c> printed (decoded from UTF-16), one per line.</summary>
    public static IReadOnlyList<string> ParseDistros(string output) =>
        [.. output.Replace("\0", "").Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0)];

    /// <summary>Reads the probe's <c>key=value</c> lines; the last of each wins (a login shell may print banners first).</summary>
    public static WslProbe ParseProbe(string output)
    {
        string? home = null, claude = null, claudeHome = null, interop = null;
        foreach (var raw in output.Replace("\r", "").Split('\n'))
        {
            if (raw.StartsWith("home=", StringComparison.Ordinal)) home = raw[5..];
            else if (raw.StartsWith("claudeHome=", StringComparison.Ordinal)) claudeHome = raw[11..];
            else if (raw.StartsWith("claude=", StringComparison.Ordinal)) claude = raw[7..];
            else if (raw.StartsWith("interop=", StringComparison.Ordinal)) interop = raw[8..];
        }
        return new WslProbe(string.IsNullOrWhiteSpace(home) ? null : home.Trim(),
            !string.IsNullOrWhiteSpace(claude) || claudeHome?.Trim() == "yes", interop?.Trim() == "enabled");
    }

    /// <summary>
    /// <c>\wsl.localhost\&lt;distro&gt;\home\&lt;user&gt;\.claude\settings.json</c>; with <paramref name="overrideDir"/>
    /// (dev aid <c>NOTIFIER_WSL_SETTINGS_DIR</c>) <c>&lt;dir&gt;\&lt;distro&gt;\settings.json</c> instead, so a test never
    /// touches the distro's real file.
    /// </summary>
    public static string SettingsUncPath(string distro, string home, string? overrideDir = null)
    {
        if (!string.IsNullOrEmpty(overrideDir)) return Path.Combine(overrideDir, distro, "settings.json");
        var linux = home.TrimEnd('/').Replace('/', '\\');
        return $@"\\wsl.localhost\{distro}{linux}\.claude\settings.json";
    }
}
