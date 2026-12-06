using System.Windows;
using Pinch.Core;

namespace Pinch.App.Menu;

/// <summary>One line of the menu: an action, a greyed note, a submenu, or a separator.</summary>
public sealed record MenuEntry(string Text, Action? Action = null, IReadOnlyList<MenuEntry>? Children = null, bool Checked = false)
{
    public static readonly MenuEntry Separator = new("-");
    public bool IsSeparator => ReferenceEquals(this, Separator);
    public bool Enabled => Action is not null || Children is not null;
}

/// <summary>
/// The menu under the widget and the tray icon (the Mac's MenuBuilder, spec §5.5): the hooks' health, "go to the
/// newest" and "dismiss all" while alerts wait, the sessions (those needing a look first, with state, time and
/// terminal on the right), snooze, the taskbar style, quit. Settings, updates and uninstall come with their plans;
/// the usage section with Plan 4. Shown as a native Windows menu (<see cref="MenuHost"/>).
/// </summary>
public static class MenuBuilder
{
    public static IReadOnlyList<MenuEntry> Build(AppModel model, DateTimeOffset now)
    {
        var s = model.Strings;
        model.CheckHealth();
        var menu = new List<MenuEntry> { HealthItem(model, now) };
        if (model.Attention.BadgeCount > 0) menu.Add(new(s.T("menu.jumpNewest"), model.JumpToNewest));
        if (model.Attention.BadgeCount > 1) menu.Add(new(s.T("menu.dismissAll"), model.AcknowledgeAll));
        menu.Add(MenuEntry.Separator);
        var sessions = model.Store.OrderedForMenu;
        if (sessions.Count == 0) menu.Add(new(s.T("menu.empty")));
        foreach (var session in sessions)
        {
            var id = session.Id;
            menu.Add(new(SessionRow(session, model.DisplayName(id), s, now), () => model.Acknowledge(id)));
        }
        menu.Add(MenuEntry.Separator);
        menu.Add(SnoozeItem(model, now));
        menu.Add(StyleItem(model));
        menu.Add(new(s.T("menu.quit"), () => Application.Current.Shutdown()));
        return menu;
    }

    // MARK: rows

    /// <summary>"✓  name" on the left; "Done · 1m · Windows Terminal" right-aligned (a tab in a native menu item).</summary>
    public static string SessionRow(Session session, string name, Strings s, DateTimeOffset now)
    {
        var meta = new List<string> { s.T("state." + Camel(session.State)) };
        if (session.State != SessionState.Idle) meta.Add(Elapsed(session.StateSince, now, s));
        meta.Add(AppLabel.For(session.Origin));
        var shown = name.Length > 48 ? name[..47] + "…" : name;
        return $"{Symbol(session.State)}  {shown}\t{string.Join(" · ", meta)}";
    }

    public static string Symbol(SessionState state) => state switch
    {
        SessionState.Done => "✓",
        SessionState.Waiting => "?",
        SessionState.Working => "⌨",
        SessionState.BackgroundWait => "⏳",
        SessionState.Looping => "↻",
        _ => "·",
    };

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
        if (key is not null) return new("⚠️ " + s.T(key));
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

    // MARK: taskbar style (until the settings window in Plan 3)

    static MenuEntry StyleItem(AppModel model)
    {
        var s = model.Strings;
        var current = model.Preferences.Windows.TaskbarStyle;
        MenuEntry Option(TaskbarStyle style, string key) =>
            new(s.T(key), () => model.Preferences.UpdateWindows(w => w.TaskbarStyle = style), Checked: current == style);
        return new(s.T("menu.style"), Children: [Option(TaskbarStyle.Detailed, "menu.style.detailed"), Option(TaskbarStyle.Compact, "menu.style.compact")]);
    }
}
