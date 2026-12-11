using System.Windows;
using Pinch.Core;

namespace Pinch.App.Menu;

/// <summary>
/// One line of the menu: an action, a greyed note, a submenu, a separator, or a view of its own (<see cref="Custom"/>,
/// the usage section). <see cref="Shortcut"/> is the grey text on the right (a session's state, time and terminal);
/// <see cref="Marker"/> and <see cref="Dot"/> are the drawn marks at the left (Mac SessionMarkerImage).
/// </summary>
public sealed record MenuEntry(string Text, Action? Action = null, IReadOnlyList<MenuEntry>? Children = null, bool Checked = false,
                               UIElement? Custom = null, string? Shortcut = null, SessionMarker? Marker = null, StatusDot? Dot = null,
                               string? ToolTip = null)
{
    public static readonly MenuEntry Separator = new("-");
    public bool IsSeparator => ReferenceEquals(this, Separator);
    public bool Enabled => Action is not null || Children is not null;
}

/// <summary>
/// The menu under the widget and the tray icon (the Mac's MenuBuilder, spec §5.5, §5.11): the usage section (or the
/// offer to turn it on) with the claude.ai link, the hooks' health, "go to the newest" and "dismiss all" while alerts
/// wait, the sessions (those needing a look first, a drawn marker at the left, state, time and terminal on the right),
/// the sharing note, snooze, Settings…, "Check for Updates…", uninstall, quit. A ready update ("Restart to Update") or
/// one waiting for the user ("Update available") comes first. Shown in Pinch's own window (<see cref="MenuWindow"/>).
/// </summary>
public static class MenuBuilder
{
    public static IReadOnlyList<MenuEntry> Build(AppModel model, DateTimeOffset now)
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
        menu.Add(HealthItem(model, now));
        if (model.Attention.BadgeCount > 0) menu.Add(new(s.T("menu.jumpNewest"), model.JumpToNewest));
        if (model.Attention.BadgeCount > 1) menu.Add(new(s.T("menu.dismissAll"), model.AcknowledgeAll));
        menu.Add(MenuEntry.Separator);
        var sessions = model.Store.OrderedForMenu;
        if (sessions.Count == 0) menu.Add(new(s.T("menu.empty")));
        foreach (var session in sessions)
        {
            var id = session.Id;
            menu.Add(SessionRow(session, model.MenuName(id), s, now) with { Action = () => model.Activate(id) });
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
        meta.Add(AppLabel.For(session.Origin));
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

    /// <summary>
    /// The bars and "Usage details on claude.ai…"; before the first reading a note, the problem, and "Refresh Usage";
    /// while off, the offer to turn it on (until "Not Now"). Reads <see cref="AppModel.UsageInstalled"/> after the
    /// health check, so a menu opened right after Pinch's status line came or went is not stale.
    /// </summary>
    static List<MenuEntry> UsageItems(AppModel model)
    {
        var s = model.Strings;
        if (!model.UsageInstalled)
            return model.Prefs.UsageOfferDismissed ? [] : [new(s.T("menu.usageTurnOn"), model.OfferUsage)];
        var details = new MenuEntry(s.T("menu.usageDetails"), model.OpenUsagePage);
        if (model.Usage is not null) return [new("", Custom: new UsageSection(model.UsageMenu, model)), details];
        var items = new List<MenuEntry> { new(s.T("menu.usageWaiting")) };
        if (model.UsageMenu.Refreshing) items.Add(new(s.T("usage.refreshing")));
        else
        {
            if (model.UsageMenu.Problem is { } problem)
            {
                var key = UsageSection.ProblemKey(problem);
                items.Add(new(s.T("menu." + key), ToolTip: s.T(key + ".help")));
            }
            items.Add(new(s.T("menu.usageRefresh"), model.RefreshUsage));
        }
        items.Add(details);
        return items;
    }

    // MARK: health

    static MenuEntry HealthItem(AppModel model, DateTimeOffset now)
    {
        var s = model.Strings;
        var key = model.Health switch
        {
            HookHealth.NotInstalled => "health.notInstalled",
            HookHealth.Disabled => "health.disabled",
            HookHealth.Unreadable => "health.unreadable",
            _ => null,
        };
        // "click to fix": opens Settings on General.
        if (key is not null) return new(s.T(key), () => model.OpenSettings(0), Dot: StatusDot.Warning);
        return new(model.LastEventAt is { } at ? s.F("health.lastEvent", Elapsed(at, now, s)) : s.T("health.noEventYet"));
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
