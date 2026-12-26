namespace Pinch.Core;

/// <summary>
/// When Pinch starts the next 5-hour session itself (Settings › Usage › Start the next session right away): as
/// soon as the session it last saw has ended, so the next one starts at once and the reset after it comes sooner.
/// Always, also while nobody is at the computer; a sleeping PC sends when it wakes. Port of
/// <c>SessionKickoff.swift</c> (docs/superpowers/specs/2026-12-11-session-kickoff-design.md).
/// </summary>
public sealed class SessionKickoffPolicy
{
    /// <summary>The wait after the first failure; it doubles per failure up to <see cref="MaxBackoff"/>.</summary>
    public const double FirstRetry = 60;
    public const double MaxBackoff = 1800;
    /// <summary>
    /// How long after a session's end the send waits: the end is known to the second at best (<c>/usage</c> cuts
    /// it), and a message before the real reset lands in the session that is ending and starts nothing.
    /// </summary>
    public const double AfterReset = 60;

    public bool Running { get; private set; }
    public int Failures { get; private set; }
    /// <summary>When the last send went through.</summary>
    public DateTimeOffset? LastSent { get; private set; }
    /// <summary>
    /// The end of the newest session seen in any reading. Kept because <c>/usage</c> stops reporting a session once
    /// it has ended, and the send is due for that ended session.
    /// </summary>
    public DateTimeOffset? SessionEnd { get; private set; }
    DateTimeOffset? lastAttempt;

    /// <param name="reading">The newest usage reading as saved (ended windows included, not <c>Current(now)</c>); its session end is remembered.</param>
    /// <param name="enabled">The setting, usage tracking, and an account with a plan.</param>
    public bool IsDue(DateTimeOffset now, UsageReading? reading, bool enabled)
    {
        if (reading?.Session?.ResetsAt is { } seen && (SessionEnd is not { } known || seen > known)) SessionEnd = seen;
        // No session seen at all: nothing yet, or an API key account, which has none.
        if (!enabled || Running || SessionEnd is not { } end || (now - end).TotalSeconds < AfterReset) return false;
        // A week at its limit refuses the message until it resets.
        if (reading?.Weekly is { } weekly && weekly.ResetsAt > now && weekly.UsedPercentage >= 100) return false;
        // Sent already for this ended session: wait for a newer one, or until the one the send started is surely
        // over (the /usage check after the send didn't bring it).
        if (LastSent is { } sent && end <= sent && now - sent < UsageWindowKind.Session.Duration()) return false;
        if (Failures > 0 && lastAttempt is { } last)
        {
            var wait = Math.Min(FirstRetry * Math.Pow(2, Failures - 1), MaxBackoff);
            if ((now - last).TotalSeconds < wait) return false;
        }
        return true;
    }

    /// <summary>Starts a send; false while one is running.</summary>
    public bool Begin(DateTimeOffset now)
    {
        if (Running) return false;
        Running = true;
        lastAttempt = now;
        return true;
    }

    /// <param name="sent"><c>claude</c> exited 0. A failure (offline, logged out, timed out) waits before the next try.</param>
    public void Finish(bool sent, DateTimeOffset now)
    {
        Running = false;
        lastAttempt = now;
        if (sent)
        {
            Failures = 0;
            LastSent = now;
        }
        else Failures++;
    }
}

/// <summary>
/// The message that starts a session: the user's own <c>claude</c> with the smallest model, a one-word prompt and
/// answer, no tools, isolated like <c>/usage</c> (no hooks, MCP servers, saved session, prompt history or update)
/// but without its guard model, since this one has to reach a model. The answer is ignored.
/// </summary>
public static class SessionKickoffCommand
{
    public const double Timeout = 60;

    /// <param name="settings">The settings JSON, or a file holding it (a <c>.cmd</c> shim re-parses quotes).</param>
    public static IReadOnlyList<string> Arguments(string settings = UsageCommand.Settings) =>
        ["-p", "hi", "--model", "haiku", "--tools", "", "--system-prompt", "Reply with one word.",
         "--no-session-persistence", "--strict-mcp-config", "--settings", settings];

    /// <summary>Claude Code's config folder too when it isn't the default, so the send uses the same account.</summary>
    public static IReadOnlyDictionary<string, string> EnvironmentFor(string settingsPath, string home, Func<string, bool> fileExists)
    {
        var result = new Dictionary<string, string> { ["CLAUDE_CODE_SKIP_PROMPT_HISTORY"] = "1", ["DISABLE_AUTOUPDATER"] = "1" };
        if (ClaudeConfig.CustomConfigDir(settingsPath, home, fileExists) is { } dir) result["CLAUDE_CONFIG_DIR"] = dir;
        return result;
    }
}
