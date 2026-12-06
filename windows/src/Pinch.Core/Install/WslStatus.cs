namespace Pinch.Core;

/// <summary>What a WSL distro's probe said (<see cref="WslStatus.ProbeScript"/>).</summary>
public sealed record WslProbe(string? Home, bool HasClaude, bool Interop);

/// <summary>
/// The rules behind the WSL rows (Windows spec §6.3, inventory §3 and §10): which distros Pinch can install into, and
/// how the answers of <c>wsl.exe</c> read. Running <c>wsl.exe</c> is the app's job (<c>WslEnvironments</c>).
/// </summary>
public static class WslStatus
{
    public const string NoInteropKey = "settings.environments.wsl.noInterop";
    public const string NoClaudeKey = "settings.environments.wsl.noClaude";

    /// <summary>
    /// Run inside the distro with <c>sh -lc</c> (a login shell, so <c>~/.local/bin</c> is on PATH): the home folder,
    /// claude's path, and whether Windows programs can run there (the WSLInterop binfmt entry; <c>-late</c> on newer WSL).
    /// </summary>
    public const string ProbeScript =
        "printf 'home=%s\\n' \"$HOME\"; printf 'claude=%s\\n' \"$(command -v claude)\"; "
        + "printf 'interop=%s\\n' \"$(cat /proc/sys/fs/binfmt_misc/WSLInterop /proc/sys/fs/binfmt_misc/WSLInterop-late 2>/dev/null | head -n 1)\"";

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
        string? home = null, claude = null, interop = null;
        foreach (var raw in output.Replace("\r", "").Split('\n'))
        {
            if (raw.StartsWith("home=", StringComparison.Ordinal)) home = raw[5..];
            else if (raw.StartsWith("claude=", StringComparison.Ordinal)) claude = raw[7..];
            else if (raw.StartsWith("interop=", StringComparison.Ordinal)) interop = raw[8..];
        }
        return new WslProbe(string.IsNullOrWhiteSpace(home) ? null : home.Trim(), !string.IsNullOrWhiteSpace(claude),
            interop?.Trim() == "enabled");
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
