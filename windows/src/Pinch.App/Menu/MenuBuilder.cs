using System.Windows;
using System.Windows.Media;
using Pinch.Core;

namespace Pinch.App.Menu;

/// <summary>
/// One line of the menu: an action, a greyed note, a submenu, a separator, or a view of its own (<see cref="Custom"/>,
/// the usage section). <see cref="Shortcut"/> is the grey text on the right (a session's state, time and terminal);
/// <see cref="Marker"/> and <see cref="Dot"/> are the drawn marks at the left (Mac SessionMarkerImage), <see cref="Face"/>
/// a session's tool when there are two.
/// </summary>
public sealed record MenuEntry(string Text, Action? Action = null, IReadOnlyList<MenuEntry>? Children = null, bool Checked = false,
                               UIElement? Custom = null, string? Shortcut = null, SessionMarker? Marker = null, StatusDot? Dot = null,
                               string? ToolTip = null, ImageSource? Face = null)
{
    public static readonly MenuEntry Separator = new("-");
    public bool IsSeparator => ReferenceEquals(this, Separator);
    public bool Enabled => Action is not null || Children is not null;
}

/// <summary>
/// The menu under the widget and the tray icon (the Mac's MenuBuilder, spec §5.5, §5.11): the usage section (or the
/// offer to turn it on) of each tool with its web page, a problem with a tool's hooks, "go to the newest" and "dismiss all" while alerts
/// wait, the sessions (those needing a look first, a drawn marker at the left, state, time and terminal on the right),
/// the sharing note, snooze, Settings…, "Check for Updates…", uninstall, quit. A ready update ("Restart to Update") or
/// one waiting for the user ("Update available") comes first. Shown in Pinch's own window (<see cref="MenuWindow"/>).
/// </summary>
public static class MenuBuilder
{
    /// <param name="faces">Each tool's character, for the session rows.</param>
    public static IReadOnlyList<MenuEntry> Build(AppModel model, IReadOnlyDictionary<Agent, ImageSource> faces, DateTimeOffset now)
    {
        var s = model.Strings;
        model.CheckHealth();
        var menu = new List<MenuEntry>();
        if (model.Updater is { } updater)
        {
            if (updater.ReadyVersion is { } version)
                menu.Add(new(s.F("menu.restartToUpdate", AppPaths.AppName, version), updater.InstallNowFromMenu));
            else if (updater.WaitingUpdate is { } waiting)
                menu.Add(new(s.F("menu.updateAvailable", AppPaths.AppName, waiting), updater.CheckNow));
        }
        var usage = UsageItems(model);
        if (usage.Count > 0)
        {
            menu.AddRange(usage);
            menu.Add(MenuEntry.Separator);
        }
        menu.AddRange(model.Prefs.Agents.Select(agent => HealthItem(model, agent)).OfType<MenuEntry>());
        if (model.OffersCodex) menu.Add(new(s.T("menu.connectCodex"), model.OfferCodex));
        if (model.BadgeCount > 0) menu.Add(new(s.T("menu.jumpNewest"), model.JumpToNewest));
        if (model.BadgeCount > 1) menu.Add(new(s.T("menu.dismissAll"), model.AcknowledgeAll));
        if (menu.Count > 0 && !menu[^1].IsSeparator) menu.Add(MenuEntry.Separator);
        var sessions = model.Store.OrderedForMenu;
        var both = model.Prefs.Agents.Count > 1;
        if (sessions.Count == 0) menu.Add(new(s.T("menu.empty", model.Prefs.Agents)));
        foreach (var session in sessions)
        {
            var id = session.Id;
            menu.Add(SessionRow(session, model.MenuName(id), s, now) with { Action = () => model.Activate(id), Face = both ? faces[session.Agent] : null });
        }
        menu.Add(MenuEntry.Separator);
        if (model.IsQuietForSharing) menu.Add(new(s.T("menu.sharingQuiet")));
        menu.Add(SnoozeItem(model, now));
        menu.Add(new(s.T("menu.settings"), () => model.OpenSettings()));
        if (model.Updater is { } check) menu.Add(new(s.T("menu.checkForUpdates"), check.CheckNow));
        menu.Add(new(s.F("menu.uninstall", AppPaths.AppName), model.ConfirmUninstall));
        menu.Add(new(s.T("menu.quit"), model.Quit));
        return menu;
    }

    // MARK: rows

    /// <summary>
    /// The drawn marker and the name on the left; "Done · 1m · Windows Terminal" on the right. The window cuts the name
    /// to end before the state (<see cref="MenuRowText"/>).
    /// </summary>
    public static MenuEntry SessionRow(Session session, string name, Strings s, DateTimeOffset now)
    {
        var meta = new List<string> { s.T("state." + Camel(session.State)) };
        if (session.State != SessionState.Idle) meta.Add(Elapsed(session.StateSince, now, s));
        meta.Add(AppLabel.For(session.Origin, session.Agent));
        return new(name, Shortcut: string.Join(" · ", meta), Marker: SessionMarkers.For(session.State));
    }

    public static string Elapsed(DateTimeOffset since, DateTimeOffset now, Strings s)
    {
        var seconds = Math.Max(0, (now - since).TotalSeconds);
        if (seconds < 60) return s.T("elapsed.now");
        if (seconds < 3600) return s.F("elapsed.minutes", (int)(seconds / 60));
        return s.F("elapsed.hours", (int)(seconds / 3600));
    }

    static string Camel(SessionState state)
    {
        var name = state.ToString();
        return char.ToLowerInvariant(name[0]) + name[1..];
    }

    // MARK: usage (spec §5.11)

    /// <summary>Each tool's usage, under its name when there are two.</summary>
    static List<MenuEntry> UsageItems(AppModel model)
    {
        var both = model.Prefs.Agents.Count > 1;
        var items = new List<MenuEntry>();
        foreach (var agent in model.Prefs.Agents)
        {
            var own = agent == Agent.Codex ? CodexUsageItems(model) : ClaudeUsageItems(model);
            if (own.Count == 0) continue;
            if (both) items.Add(new("", Custom: new UsageHeader(model, agent, link: agent == Agent.Codex || model.UsageInstalled)));
            items.AddRange(own);
            // With two tools the header links to the page.
            if (!both && (agent == Agent.Codex || model.UsageInstalled)) items.Add(new(model.Strings.T("menu.usageDetails", agent), () => model.OpenUsagePage(agent)));
        }
        return items;
    }

    /// <summary>
    /// The bars; before the first reading a note, the problem, and "Refresh Usage"; while off, the offer to turn it on
    /// (until "Not Now"). Reads <see cref="AppModel.UsageInstalled"/> after the health check, so a menu opened right after
    /// Pinch's status line came or went is not stale.
    /// </summary>
    static List<MenuEntry> ClaudeUsageItems(AppModel model)
    {
        var s = model.Strings;
        if (!model.UsageInstalled)
            return model.Prefs.UsageOfferDismissed ? [] : [new(s.T("menu.usageTurnOn"), model.OfferUsage)];
        if (model.Usage is not null) return [new("", Custom: new UsageSection(model.UsageMenu, model))];
        var items = new List<MenuEntry> { new(s.T("menu.usageWaiting")) };
        if (model.UsageMenu.Refreshing) items.Add(new(s.T("usage.refreshing")));
        else
        {
            if (model.UsageMenu.Problem is { } problem)
            {
                var key = UsageSection.ProblemKey(problem);
                items.Add(new(s.T("menu." + key), ToolTip: s.T(key + ".help")));
            }
            items.Add(new(s.T("menu.usageRefresh"), () => model.RefreshUsage(Agent.Claude)));
        }
        return items;
    }

    /// <summary>Codex answers with its usage when asked: nothing to turn on in Codex.</summary>
    static List<MenuEntry> CodexUsageItems(AppModel model)
    {
        var s = model.Strings;
        if (!model.Prefs.CodexUsage) return [];
        var state = model.UsageMenuFor(Agent.Codex);
        if (state.Reading is not null) return [new("", Custom: new UsageSection(state, model, agent: Agent.Codex))];
        if (state.Refreshing) return [new(s.T("usage.refreshing"))];
        var note = state.Problem is { } problem ? new MenuEntry(s.T("menu." + UsageSection.ProblemKey(problem), Agent.Codex),
            ToolTip: s.T(UsageSection.ProblemKey(problem) + ".help", Agent.Codex)) : new MenuEntry(s.T("menu.usageWaiting", Agent.Codex));
        return [note, new(s.T("menu.usageRefresh"), () => model.RefreshUsage(Agent.Codex))];
    }

    // MARK: health

    /// <summary>What is wrong with a tool's hooks, as a key (<see cref="Strings.Key"/>); null while they work.</summary>
    public static string? HealthKey(HookHealth health) => health switch
    {
        HookHealth.NotInstalled => "health.notConnected",
        HookHealth.Disabled => "health.disabled",
        HookHealth.Unreadable => "health.unreadable",
        HookHealth.Untrusted => "health.untrusted",
        _ => null,
    };

    /// <summary>Nothing while the hooks work (Settings has the last signal): a problem, or that no signal has come yet.</summary>
    static MenuEntry? HealthItem(AppModel model, Agent agent)
    {
        var tool = model.Of(agent);
        // "click to fix": opens Settings on General.
        if (HealthKey(tool.Health) is { } key) return new(model.Strings.T(key, agent), () => model.OpenSettings(0), Dot: StatusDot.Warning);
        return tool.LastEventAt is null ? new(model.Strings.T("health.noEventYet", agent)) : null;
    }

    // MARK: snooze

    static MenuEntry SnoozeItem(AppModel model, DateTimeOffset now)
    {
        var s = model.Strings;
        var items = new List<MenuEntry>();
        if (model.Prefs.IsSnoozed(now) && model.Prefs.SnoozeUntil is { } until)
        {
            items.Add(new(s.F("menu.snooze.active", until.ToLocalTime().ToString("t", model.Culture))));
            items.Add(new(s.T("menu.snooze.end"), model.EndSnooze));
            items.Add(MenuEntry.Separator);
        }
        items.Add(new(s.T("menu.snooze.soundOnly"), () => model.Snooze(SnoozeMode.SoundOnly, DateTimeOffset.Now.AddHours(1))));
        items.Add(new(s.T("menu.snooze.soundAndJump"), Children:
        [
            new(s.T("menu.snooze.30m"), () => model.Snooze(SnoozeMode.SoundAndJump, DateTimeOffset.Now.AddMinutes(30))),
            new(s.T("menu.snooze.1h"), () => model.Snooze(SnoozeMode.SoundAndJump, DateTimeOffset.Now.AddHours(1))),
            new(s.T("menu.snooze.morning"), () => model.Snooze(SnoozeMode.SoundAndJump, NextMorning(DateTimeOffset.Now))),
        ]));
        return new(s.T("menu.snooze"), Children: items);
    }

    /// <summary>The next 09:00 local time.</summary>
    public static DateTimeOffset NextMorning(DateTimeOffset now)
    {
        var local = now.ToLocalTime();
        var today = new DateTimeOffset(local.Year, local.Month, local.Day, 9, 0, 0, local.Offset);
        return today > local ? today : today.AddDays(1);
    }
}
