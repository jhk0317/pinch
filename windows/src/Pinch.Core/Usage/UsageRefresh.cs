using System.Diagnostics;
using System.Text;

namespace Pinch.Core;

/// <summary>What one <c>/usage</c> run came to. Port of <c>UsageRefresh.swift</c>.</summary>
public enum UsageRefreshOutcome
{
    /// <summary>It printed usage and Claude Code saved new numbers.</summary>
    Refreshed,
    /// <summary>Not logged in, offline, timed out, or no new numbers: try again later, waiting longer each time.</summary>
    Failed,
    /// <summary>
    /// It printed something that isn't usage (a model's answer, an API-key account's cost view): automatic
    /// runs stop until a manual refresh works, so Pinch can never use the plan on its own.
    /// </summary>
    Unrecognized,
}

/// <summary>The menu's orange note after a run that didn't refresh (Mac spec §5.11 "새로고침", menu).</summary>
public enum UsageRefreshProblem
{
    /// <summary>"Refresh failed": try again later.</summary>
    Failed,
    /// <summary>"Claude Code not found".</summary>
    NotFound,
    /// <summary>"Auto refresh stopped": it printed something that isn't usage.</summary>
    Stopped,
}

public static class UsageRefreshProblems
{
    /// <summary>What a run's outcome shows (Mac <c>finishUsageRefresh</c>): nothing after a refresh.</summary>
    public static UsageRefreshProblem? From(UsageRefreshOutcome outcome, bool claudeFound) => outcome switch
    {
        UsageRefreshOutcome.Refreshed => null,
        UsageRefreshOutcome.Unrecognized => UsageRefreshProblem.Stopped,
        _ => claudeFound ? UsageRefreshProblem.Failed : UsageRefreshProblem.NotFound,
    };
}

/// <summary>
/// When Pinch runs <c>claude -p /usage</c> on its own. Claude Code's status line already confirms the numbers
/// after every response, so a run is due only when they're older than the interval, while someone is at the
/// computer (usage elsewhere shows up within a minute of coming back).
/// </summary>
public sealed class UsageRefreshPolicy
{
    /// <summary>No automatic runs after this long without keyboard or mouse input.</summary>
    public const double IdlePause = 300;
    /// <summary>The longest wait after failures (the interval doubles per failure up to this).</summary>
    public const double MaxBackoff = 1800;
    public const double DefaultInterval = 60;
    public static readonly IReadOnlyList<double> Intervals = [60, 300, 600];

    /// <summary>A saved interval as one of the choices in Settings (0 or less: off).</summary>
    public static double NormalizedInterval(double seconds) =>
        seconds <= 0 ? 0 : Intervals.MinBy(choice => Math.Abs(choice - seconds));

    public bool Running { get; private set; }
    public DateTimeOffset? LastAttempt { get; private set; }
    public int Failures { get; private set; }
    public bool Stopped { get; private set; }

    /// <summary><paramref name="newest"/>: when the shown numbers were last confirmed. <paramref name="interval"/> 0 means off.</summary>
    public bool IsDue(DateTimeOffset now, DateTimeOffset? newest, double interval, double userIdle, bool locked)
    {
        if (interval <= 0 || Running || Stopped || locked || userIdle >= IdlePause) return false;
        if (newest is { } n && (now - n).TotalSeconds < interval) return false;
        if (LastAttempt is not { } last) return true;
        var wait = Failures == 0 ? interval : Math.Min(interval * Math.Pow(2, Failures), MaxBackoff);
        return (now - last).TotalSeconds >= wait;
    }

    /// <summary>Starts a run (automatic or the refresh button); false while one is running.</summary>
    public bool Begin(DateTimeOffset now)
    {
        if (Running) return false;
        Running = true;
        LastAttempt = now;
        return true;
    }

    public void Finish(UsageRefreshOutcome outcome, DateTimeOffset now)
    {
        Running = false;
        LastAttempt = now;
        switch (outcome)
        {
            case UsageRefreshOutcome.Refreshed: Failures = 0; Stopped = false; break;
            case UsageRefreshOutcome.Failed: Failures++; break;
            case UsageRefreshOutcome.Unrecognized: Failures++; Stopped = true; break;
        }
    }
}

/// <summary>
/// <c>claude -p /usage</c>, run the way Pinch runs it: the user's own Claude Code, no hooks, MCP servers, saved
/// session or prompt history, and a model name that doesn't exist, so the run can only ever answer locally.
/// </summary>
public static class UsageCommand
{
    public const string GuardModel = "pinch-usage-only";
    public const string Settings = """{"disableAllHooks":true,"autoMemoryEnabled":false}""";
    public const double Timeout = 30;
    public const string UsageMarker = "% used";
    /// <summary>Claude Code saves what <c>/usage</c> fetched at most this often: younger saved numbers stay as they are.</summary>
    public const double ClaudeSaveInterval = 60;
    /// <summary>No prompt history; Claude Code's background calls to its small model hit the guard too; no update starts inside a run.</summary>
    public static readonly IReadOnlyDictionary<string, string> Environment = new Dictionary<string, string>
    {
        ["CLAUDE_CODE_SKIP_PROMPT_HISTORY"] = "1",
        ["ANTHROPIC_DEFAULT_HAIKU_MODEL"] = GuardModel,
        ["ANTHROPIC_SMALL_FAST_MODEL"] = GuardModel,
        ["DISABLE_AUTOUPDATER"] = "1",
    };

    /// <summary>
    /// The environment for a run: Claude Code's config folder too when it isn't the default, so the run uses the
    /// same account and saves into the state file Pinch reads (<see cref="ClaudeConfig.StatePath"/>).
    /// </summary>
    public static IReadOnlyDictionary<string, string> EnvironmentFor(string settingsPath, string home, Func<string, bool> fileExists)
    {
        var result = new Dictionary<string, string>(Environment);
        if (ClaudeConfig.CustomConfigDir(settingsPath, home, fileExists) is { } dir) result["CLAUDE_CONFIG_DIR"] = dir;
        return result;
    }

    /// <summary><paramref name="settings"/>: the settings JSON, or a file holding it (a <c>.cmd</c> shim re-parses quotes).</summary>
    public static IReadOnlyList<string> Arguments(string settings = Settings) =>
        ["-p", "/usage", "--model", GuardModel, "--no-session-persistence", "--strict-mcp-config", "--settings", settings];

    /// <summary>
    /// <paramref name="saved"/>: Claude Code's state file read after the run. It must hold numbers this run fetched, or numbers
    /// under a minute old when it started, which Claude Code keeps (<see cref="ClaudeSaveInterval"/>).
    /// </summary>
    public static UsageRefreshOutcome Outcome(int exitCode, string output, UsageReading? saved, DateTimeOffset startedAt)
    {
        if (exitCode != 0) return UsageRefreshOutcome.Failed;
        if (!output.Contains(UsageMarker, StringComparison.Ordinal)) return UsageRefreshOutcome.Unrecognized;
        return saved is not null && (startedAt - saved.ObservedAt).TotalSeconds < ClaudeSaveInterval ? UsageRefreshOutcome.Refreshed : UsageRefreshOutcome.Failed;
    }
}

public static class ClaudeConfig
{
    /// <summary>
    /// The folder Claude Code was given as <c>CLAUDE_CONFIG_DIR</c>, or null for the default. The settings file's folder
    /// counts only when it holds Claude Code's state file (<c>.claude.json</c>), which Claude Code keeps there in that
    /// case: a project's <c>.claude</c> folder doesn't, and must not get another account or a new state file.
    /// </summary>
    public static string? CustomConfigDir(string settingsPath, string home, Func<string, bool> fileExists)
    {
        var (dir, separator) = Folder(settingsPath);
        return fileExists(dir + separator + ".claude.json") ? dir : null;
    }

    /// <summary>Claude Code's state file: <c>~/.claude.json</c> by default, inside <c>CLAUDE_CONFIG_DIR</c> when that is set. Either separator, kept as given.</summary>
    public static string StatePath(string settingsPath, string home, Func<string, bool> fileExists) =>
        (CustomConfigDir(settingsPath, home, fileExists) ?? home) + Folder(settingsPath).Separator + ".claude.json";

    /// <summary>
    /// Where Claude Code keeps its settings: <c>%CLAUDE_CONFIG_DIR%\settings.json</c>, else
    /// <c>%USERPROFILE%\.claude\settings.json</c> (port of <c>ClaudeConfig.settingsPath</c> in Health.swift, Windows separators).
    /// </summary>
    public static string SettingsPath(string? configDir, string home)
    {
        if (string.IsNullOrEmpty(configDir)) return home + @"\.claude\settings.json";
        var dir = configDir.StartsWith('~') ? home + configDir[1..] : configDir;
        while (dir.Length > 1 && (dir.EndsWith('\\') || dir.EndsWith('/'))) dir = dir[..^1];
        return dir + @"\settings.json";
    }

    static (string Dir, char Separator) Folder(string path)
    {
        var cut = path.LastIndexOfAny(['/', '\\']);
        return cut < 0 ? ("", '/') : (path[..cut], path[cut]);
    }
}

/// <summary>Which Claude Code settings file Pinch uses (Plan 4 Global Constraints).</summary>
public static class ClaudeSettingsPaths
{
    /// <summary>
    /// <c>NOTIFIER_CLAUDE_SETTINGS</c> (development and tests) &gt; the preference <c>claudeSettingsPath</c> &gt;
    /// <c>CLAUDE_CONFIG_DIR</c> from Pinch's own environment, else from the user environment (<c>HKCU\Environment</c>,
    /// which a copy started before the variable was set doesn't see) &gt; <c>%USERPROFILE%\.claude\settings.json</c>.
    /// </summary>
    public static string Choose(string? overridePath, string? pref, string? processConfigDir, string? userConfigDir, string home)
    {
        if (!string.IsNullOrWhiteSpace(overridePath)) return overridePath;
        if (!string.IsNullOrWhiteSpace(pref)) return pref;
        var dir = !string.IsNullOrWhiteSpace(processConfigDir) ? processConfigDir
            : !string.IsNullOrWhiteSpace(userConfigDir) ? userConfigDir : null;
        return ClaudeConfig.SettingsPath(dir?.Trim(), home);
    }
}

/// <summary>Where <c>claude</c> is on Windows (native installer first, then npm, then PATH). Plan 4 settles this from the probe report.</summary>
public static class ClaudeLocator
{
    public static string? Find(IReadOnlyDictionary<string, string> environment, Func<string, bool> exists)
    {
        string? Env(string name) => environment.TryGetValue(name, out var v) && v.Length > 0 ? v : null;
        var candidates = new List<string>();
        if (Env("USERPROFILE") is { } profile) candidates.Add(Path.Combine(profile, ".local", "bin", "claude.exe"));
        if (Env("APPDATA") is { } appData) candidates.Add(Path.Combine(appData, "npm", "claude.cmd"));
        foreach (var dir in (Env("PATH") ?? Env("Path") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            candidates.Add(Path.Combine(dir.Trim('"'), "claude.exe"));
            candidates.Add(Path.Combine(dir.Trim('"'), "claude.cmd"));
        }
        return candidates.FirstOrDefault(exists);
    }
}

/// <summary>
/// Runs <c>claude -p /usage</c> (or other <c>arguments</c>, such as <see cref="SessionKickoffCommand.Arguments"/>) with a time
/// limit and returns what it printed; a timeout stops everything it started.
/// </summary>
public static class UsageCommandRunner
{
    public sealed record Result(int ExitCode, string Output);

    /// <param name="arguments">What <c>claude</c> gets; <c>/usage</c> with <paramref name="settingsFile"/> when not given.</param>
    /// <param name="extra">Added to Pinch's own environment (<see cref="UsageCommand.EnvironmentFor"/>); defaults to <see cref="UsageCommand.Environment"/>.</param>
    public static async Task<Result> RunAsync(string executable, string directory, double timeoutSeconds, string? settingsFile = null,
        IReadOnlyDictionary<string, string>? extra = null, IReadOnlyList<string>? arguments = null)
    {
        var start = new ProcessStartInfo(executable)
        {
            WorkingDirectory = directory,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (var argument in arguments ?? UsageCommand.Arguments(settingsFile ?? UsageCommand.Settings)) start.ArgumentList.Add(argument);
        start.Environment.Remove("CLAUDE_CONFIG_DIR");
        foreach (var (key, value) in extra ?? UsageCommand.Environment) start.Environment[key] = value;
        Process process;
        try { process = Process.Start(start) ?? throw new InvalidOperationException(); }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or FileNotFoundException)
        {
            return new Result(-1, "");
        }
        using (process)
        {
            process.StandardInput.Close();
            var output = new StringBuilder();
            var gate = new object();
            process.OutputDataReceived += (_, e) => { if (e.Data is { } line) lock (gate) output.AppendLine(line); };
            process.ErrorDataReceived += (_, e) => { if (e.Data is { } line) lock (gate) output.AppendLine(line); };
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(timeoutSeconds));
            try
            {
                await process.WaitForExitAsync(limit.Token).ConfigureAwait(false);
                process.WaitForExit();   // flush the redirected streams
            }
            catch (OperationCanceledException)
            {
                try { process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
                try { process.WaitForExit(2000); } catch (InvalidOperationException) { }
                lock (gate) return new Result(-1, output.ToString());
            }
            lock (gate) return new Result(process.ExitCode, output.ToString());
        }
    }
}
