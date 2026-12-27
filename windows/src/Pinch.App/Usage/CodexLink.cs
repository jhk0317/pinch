using System.IO;
using System.Windows.Threading;
using Pinch.Core;

namespace Pinch.App;

/// <summary>
/// What Pinch asks Codex itself (<see cref="CodexServer"/>): its usage, and whether it trusts Pinch's hooks yet. Port of
/// the Mac's <c>CodexLink.swift</c>. Everything here runs on the UI thread, except the question itself.
/// </summary>
public sealed class CodexLink(Dispatcher dispatcher, IReadOnlyDictionary<string, string> environment)
{
    /// <summary>How often to ask while the person hasn't trusted the hooks: often right after connecting, then rarely.</summary>
    public const double TrustInterval = 15, TrustPatience = 600, TrustSlowInterval = 300;

    readonly UsageRefreshPolicy policy = new();
    /// <summary>Where <c>codex</c> was found last; kept while the file is there.</summary>
    string? location;
    DateTimeOffset connectedAt = DateTimeOffset.MinValue;
    bool asked, fresh;
    string? lastLogged;

    public UsageReading? Usage { get; private set; }
    public CodexTrust Trust { get; private set; }
    public UsageMenuState Menu { get; } = new() { Installed = true };
    public UsageMonitor Monitor { get; set; } = new();
    /// <summary>An answer came in: the hooks' health may read differently now.</summary>
    public event Action? Changed;

    /// <summary>The hooks were just installed: Codex skips them until they are trusted.</summary>
    public void Connected(DateTimeOffset now)
    {
        Trust = CodexTrust.Untrusted;
        connectedAt = now;
        asked = false;
    }

    /// <summary>Codex ran one of the hooks. True when that is news.</summary>
    public bool Heard()
    {
        if (Trust == CodexTrust.Trusted) return false;
        Trust = CodexTrust.Trusted;
        return true;
    }

    public void Forget()
    {
        Usage = null;
        Trust = CodexTrust.Unknown;
        UpdateMenu(null);
    }

    public IReadOnlyList<UsageNotice> Tick(DateTimeOffset now, HookSetup hooks, AppPreferences prefs, double userIdle, bool locked)
    {
        var wantsUsage = prefs.CodexUsage;
        if (!wantsUsage && Usage is not null)
        {
            Usage = null;
            UpdateMenu(null);
        }
        var due = !asked || (wantsUsage && policy.IsDue(now, Usage?.ObservedAt, UsageRefreshPolicy.NormalizedInterval(prefs.UsageRefreshInterval), userIdle, locked));
        if (Trust == CodexTrust.Untrusted && !locked)
        {
            var interval = (now - connectedAt).TotalSeconds > TrustPatience ? TrustSlowInterval : TrustInterval;
            due |= policy.LastAttempt is not { } last || (now - last).TotalSeconds >= interval;
        }
        if (due) Refresh(hooks, wantsUsage);
        if (!wantsUsage) return [];
        var notices = new List<UsageNotice>();
        if (fresh && Usage is { } usage)
        {
            fresh = false;
            notices.AddRange(Monitor.Observe(usage.Current(now), prefs.SessionThresholds, prefs.WeeklyThresholds));
        }
        notices.AddRange(Monitor.Tick(now, prefs.UsageLimitBack));
        return notices;
    }

    /// <summary>Asks now (the menu's refresh button too), unless a question is still open.</summary>
    public void Refresh(HookSetup hooks, bool wantsUsage)
    {
        if (!policy.Begin(DateTimeOffset.Now)) return;
        asked = true;
        UpdateMenu(Menu.Problem);
        var known = location;
        var command = hooks.Command;
        var home = Path.GetDirectoryName(hooks.SettingsPath)!;
        var custom = home.Equals(CodexHomeLocator.Standard(environment), StringComparison.OrdinalIgnoreCase) ? null : home;
        Task.Run(async () =>
        {
            string? found = null;
            CodexServer.Reply? reply = null;
            try
            {
                found = known is not null && File.Exists(known) ? known : CodexHomeLocator.Program(environment);
                if (found is not null) reply = await CodexServer.QueryAsync(found, custom, command, Settings.AboutTab.Version);
            }
            catch (Exception e)
            {
                // Whatever went wrong, the question must finish (or none would ever be asked again).
                Log.Write("codex: " + e.GetType().Name + ": " + e.Message);
            }
            await dispatcher.BeginInvoke(() => Finish(reply, found, wantsUsage));
        });
    }

    void Finish(CodexServer.Reply? reply, string? found, bool wantsUsage)
    {
        location = found;
        // Without usage (signed out, an API key), the next tries wait longer, like Claude's.
        policy.Finish(reply?.Usage is not null || !wantsUsage ? UsageRefreshOutcome.Refreshed : UsageRefreshOutcome.Failed, DateTimeOffset.Now);
        if (reply is { Trust: not CodexTrust.Unknown }) Trust = reply.Trust;
        if (wantsUsage && reply?.Usage is { } usage)
        {
            Usage = usage;
            fresh = true;
        }
        UpdateMenu(!wantsUsage || reply?.Usage is not null ? null : found is null ? UsageRefreshProblem.NotFound : UsageRefreshProblem.Failed);
        var line = found is null ? "codex: not found"
            : $"codex: {(reply is null ? "no answer" : $"trust {reply.Trust}, usage {(reply.Usage is null ? "none" : "received")}")} ({Path.GetFileName(found)})";
        if (line != lastLogged) Log.Write(line);
        lastLogged = line;
        Changed?.Invoke();
    }

    void UpdateMenu(UsageRefreshProblem? problem)
    {
        Menu.Reading = Usage;
        Menu.Refreshing = policy.Running;
        Menu.Problem = problem;
    }
}
