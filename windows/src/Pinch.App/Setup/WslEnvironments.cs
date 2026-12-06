using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text;
using Pinch.Core;

namespace Pinch.App;

/// <summary>
/// One WSL distro as Pinch sees it (Windows spec §6.3): whether Windows programs run there (interop), whether Claude
/// Code is there, where its settings file is (<c>\\wsl.localhost\&lt;distro&gt;\home\&lt;user&gt;\.claude\settings.json</c>),
/// and whether Pinch's hooks and status line are in it. <see cref="Answered"/> is false when the distro didn't answer
/// the probe in time or couldn't run it (<see cref="Reach"/>; then nothing else is known and nothing is changed there).
/// </summary>
public sealed record WslEnvironment(string Distro, bool Interop, bool HasClaude, string SettingsUncPath, WslReach Reach = WslReach.Answered)
{
    public const string UnreachableKey = "settings.environments.wsl.unreachable";

    public bool Answered => Reach == WslReach.Answered;

    public bool HooksInstalled { get; init; }
    public bool StatusLineInstalled { get; init; }

    /// <summary>Pinch can install here; otherwise <see cref="ReasonKey"/> says why (shown, not chosen).</summary>
    public bool Installable => Status.Installable;
    public string? ReasonKey => Status.ReasonKey;
    (bool Installable, string? ReasonKey) Status => Reach switch
    {
        WslReach.Answered => WslStatus.Installable(Interop, HasClaude),
        WslReach.CannotRun => (false, WslStatus.NoClaudeKey),   // no sh (e.g. docker-desktop-data): no Claude Code either
        _ => (false, UnreachableKey),
    };
}

/// <summary>
/// Finds the WSL distros (<c>wsl.exe -l -q</c>, UTF-16) and asks each for its home and the interop state (plain
/// <c>sh</c>) and, in a login shell, for <c>claude</c> (<see cref="WslStatus.ProbeScript"/>, 5 s each, 20 s for
/// uninstall, in parallel). Read only: nothing is written
/// inside a distro here. Probing starts a stopped distro, so it runs only when the user looks (first run, Settings,
/// uninstall), never at every launch.
/// </summary>
public static class WslEnvironments
{
    /// <summary>Dev aid: each distro's settings file becomes <c>&lt;dir&gt;\&lt;distro&gt;\settings.json</c> (never the distro's own).</summary>
    public const string SettingsDirOverrideKey = "NOTIFIER_WSL_SETTINGS_DIR";
    static readonly TimeSpan ProbeTimeout = TimeSpan.FromSeconds(5);
    static readonly TimeSpan ListTimeout = TimeSpan.FromSeconds(5);

    /// <summary>
    /// A development copy (<c>NOTIFIER_CLAUDE_SETTINGS</c>) changes only test files: WSL distros are left out unless
    /// <see cref="SettingsDirOverrideKey"/> points their settings at test files too.
    /// </summary>
    public static bool Allowed(IReadOnlyDictionary<string, string> env) =>
        !ClaudeSettingsLocator.UsesTestOverride(env) || !string.IsNullOrWhiteSpace(env.GetValueOrDefault(SettingsDirOverrideKey));

    /// <summary>Uninstall waits longer for a distro to start: one that still doesn't answer stops the uninstall.</summary>
    public static readonly TimeSpan UninstallProbeTimeout = TimeSpan.FromSeconds(20);

    public static IReadOnlyList<WslEnvironment> List(IReadOnlyDictionary<string, string> env, TimeSpan? probeTimeout = null)
    {
        var overrideDir = env.GetValueOrDefault(SettingsDirOverrideKey);
        var list = Run(["-l", "-q"], Encoding.Unicode, ListTimeout);
        if (list is not { ExitCode: 0 } listed) return [];
        var distros = WslStatus.ParseDistros(listed.Output);
        var probes = distros.Select(d => Task.Run(() => Probe(d, overrideDir, probeTimeout ?? ProbeTimeout))).ToArray();
        Task.WaitAll(probes);
        return [.. probes.Select(p => p.Result)];
    }

    static WslEnvironment Probe(string distro, string? overrideDir, TimeSpan timeout)
    {
        // sh -c '<script>' pinch-probe '<claude lookup>': the home in plain sh, then claude through bash -lic (or sh -lc).
        var result = Run(["-d", distro, "-e", "sh", "-c", WslStatus.ProbeScript, "pinch-probe", WslStatus.ClaudeLookup], Encoding.UTF8, timeout);
        // wsl.exe missing altogether reads as no answer (nothing is known, nothing may go on).
        var read = WslStatus.ReadProbe(result?.ExitCode, result?.Output ?? "", result is null || result.TimedOut);
        if (read.Probe.Home is not { } home)
        {
            Log.Write(read.Reach == WslReach.NoAnswer
                ? $"wsl: {distro} did not answer the probe in time"
                : $"wsl: {distro} can't run the probe (exit {result?.ExitCode}); passed over");
            return new WslEnvironment(distro, false, false, "", read.Reach);
        }
        if (result!.TimedOut) Log.Write($"wsl: {distro} gave its home but not claude's path in time");
        return new WslEnvironment(distro, read.Probe.Interop, read.Probe.HasClaude, WslStatus.SettingsUncPath(distro, home, overrideDir));
    }

    /// <summary>A run of <c>wsl.exe</c>: its exit code (null when it ran out of time) and what it printed by then.</summary>
    sealed record Result(int? ExitCode, string Output, bool TimedOut);

    /// <summary>
    /// Runs <c>wsl.exe</c> hidden; null when it can't be started. One that doesn't finish in time is ended, and what it
    /// printed until then is kept (<see cref="Result.TimedOut"/>).
    /// </summary>
    static Result? Run(IReadOnlyList<string> arguments, Encoding encoding, TimeSpan timeout)
    {
        var info = new ProcessStartInfo("wsl.exe")
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
            RedirectStandardInput = true, StandardOutputEncoding = encoding, StandardErrorEncoding = encoding,
        };
        foreach (var a in arguments) info.ArgumentList.Add(a);
        try
        {
            using var process = Process.Start(info);
            if (process is null) return null;
            process.StandardInput.Close();
            var output = process.StandardOutput.ReadToEndAsync();
            _ = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(timeout))
            {
                try { process.Kill(entireProcessTree: true); }
                catch (Exception e) when (e is InvalidOperationException or Win32Exception) { }
                var partial = output.Wait(TimeSpan.FromSeconds(2)) ? output.Result : "";
                return new Result(null, partial, TimedOut: true);
            }
            process.WaitForExit();
            return new Result(process.ExitCode, output.Result, TimedOut: false);
        }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException or IOException)
        {
            Log.Write("wsl: could not run wsl.exe: " + e.Message);
            return null;
        }
    }

    /// <summary>Dev aid <c>Pinch.exe --wsl-info</c>: each distro, its interop and claude state, and its settings path.</summary>
    public static string Describe(IReadOnlyDictionary<string, string> env, AppPaths paths)
    {
        var list = List(env);
        if (list.Count == 0) return "no WSL distros (or wsl.exe isn't there)";
        var lines = new List<string>();
        foreach (var e in list)
        {
            var setup = new WslHookSetup(paths, e);
            lines.Add($"{e.Distro}: {e.Reach.ToString().ToLowerInvariant()}, interop {e.Interop}, claude {e.HasClaude}, installable {e.Installable}"
                + (e.ReasonKey is { } reason ? $" ({reason})" : "")
                + $", settings {(e.SettingsUncPath.Length == 0 ? "-" : e.SettingsUncPath)}"
                + (e.Answered ? $", hooks {setup.IsInstalled}, status line {setup.IsStatusLineInstalled}" : ""));
        }
        return string.Join(Environment.NewLine, lines);
    }
}
