using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Pinch.Core;

namespace Pinch.App.Menu;

/// <summary>
/// The menu under the widget and the tray icon (the Mac's MenuBuilder, spec §5.5): the hooks' health, "go to the
/// newest" and "dismiss all" while alerts wait, the sessions (those needing a look first), snooze, the taskbar
/// style, quit. Settings, updates and uninstall come with their plans; the usage section with Plan 4.
/// </summary>
public static class MenuBuilder
{
    public static ContextMenu Build(AppModel model, DateTimeOffset now)
    {
        var s = model.Strings;
        var menu = new ContextMenu();
        model.CheckHealth();
        menu.Items.Add(HealthItem(model, now));
        if (model.Attention.BadgeCount > 0) menu.Items.Add(Action(s.T("menu.jumpNewest"), model.JumpToNewest));
        if (model.Attention.BadgeCount > 1) menu.Items.Add(Action(s.T("menu.dismissAll"), model.AcknowledgeAll));
        menu.Items.Add(new Separator());
        var sessions = model.Store.OrderedForMenu;
        if (sessions.Count == 0) menu.Items.Add(Note(s.T("menu.empty")));
        foreach (var session in sessions)
        {
            var id = session.Id;
            var item = new MenuItem { Header = SessionRow(session, model.DisplayName(id), s, now) };
            item.Click += (_, _) => model.Acknowledge(id);
            menu.Items.Add(item);
        }
        menu.Items.Add(new Separator());
        menu.Items.Add(SnoozeItem(model, now));
        menu.Items.Add(StyleItem(model));
        menu.Items.Add(Action(s.T("menu.quit"), () => Application.Current.Shutdown()));
        return menu;
    }

    /// <summary>Opens the menu above the widget, or at the pointer for the tray icon, and takes the keyboard so Esc and the arrows work.</summary>
    public static void Open(ContextMenu menu, UIElement anchor, bool atPointer)
    {
        menu.PlacementTarget = anchor;
        menu.Placement = atPointer ? PlacementMode.MousePoint : PlacementMode.Top;
        menu.Opened += (_, _) =>
        {
            if (PresentationSource.FromVisual(menu) is System.Windows.Interop.HwndSource source)
                Native.Win32Focus.Bring(source.Handle);
            menu.Focus();
        };
        menu.IsOpen = true;
    }

    // MARK: rows

    static UIElement SessionRow(Session session, string name, Strings s, DateTimeOffset now)
    {
        var meta = new List<string> { s.T("state." + Camel(session.State)) };
        if (session.State != SessionState.Idle) meta.Add(Elapsed(session.StateSince, now, s));
        meta.Add(AppLabel.For(session.Origin));
        var grid = new Grid { MinWidth = 360 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var left = new TextBlock { Text = $"{Symbol(session.State)}  {name}", TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 320 };
        var right = new TextBlock { Text = string.Join(" · ", meta), Margin = new Thickness(24, 0, 0, 0), FontSize = 12, Opacity = 0.6 };
        Grid.SetColumn(right, 1);
        grid.Children.Add(left);
        grid.Children.Add(right);
        return grid;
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

    static MenuItem HealthItem(AppModel model, DateTimeOffset now)
    {
        var s = model.Strings;
        var key = model.Health switch
        {
            HookHealth.NotInstalled => "health.notInstalled",
            HookHealth.Disabled => "health.disabled",
            HookHealth.Unreadable => "health.unreadable",
            _ => null,
        };
        if (key is not null) return Note("⚠️ " + s.T(key));
        return Note(model.LastEventAt is { } at ? s.F("health.lastEvent", Elapsed(at, now, s)) : s.T("health.noEventYet"));
    }

    // MARK: snooze

    static MenuItem SnoozeItem(AppModel model, DateTimeOffset now)
    {
        var s = model.Strings;
        var root = new MenuItem { Header = s.T("menu.snooze") };
        if (model.Prefs.IsSnoozed(now) && model.Prefs.SnoozeUntil is { } until)
        {
            root.Items.Add(Note(s.F("menu.snooze.active", until.ToLocalTime().ToString("t", model.Culture))));
            root.Items.Add(Action(s.T("menu.snooze.end"), model.EndSnooze));
            root.Items.Add(new Separator());
        }
        root.Items.Add(Action(s.T("menu.snooze.soundOnly"), () => model.Snooze(SnoozeMode.SoundOnly, DateTimeOffset.Now.AddHours(1))));
        var jump = new MenuItem { Header = s.T("menu.snooze.soundAndJump") };
        jump.Items.Add(Action(s.T("menu.snooze.30m"), () => model.Snooze(SnoozeMode.SoundAndJump, DateTimeOffset.Now.AddMinutes(30))));
        jump.Items.Add(Action(s.T("menu.snooze.1h"), () => model.Snooze(SnoozeMode.SoundAndJump, DateTimeOffset.Now.AddHours(1))));
        jump.Items.Add(Action(s.T("menu.snooze.morning"), () => model.Snooze(SnoozeMode.SoundAndJump, NextMorning(DateTimeOffset.Now))));
        root.Items.Add(jump);
        return root;
    }

    /// <summary>The next 09:00 local time.</summary>
    public static DateTimeOffset NextMorning(DateTimeOffset now)
    {
        var local = now.ToLocalTime();
        var today = new DateTimeOffset(local.Year, local.Month, local.Day, 9, 0, 0, local.Offset);
        return today > local ? today : today.AddDays(1);
    }

    // MARK: taskbar style (until the settings window in Plan 3)

    static MenuItem StyleItem(AppModel model)
    {
        var s = model.Strings;
        var root = new MenuItem { Header = s.T("menu.style") };
        foreach (var (style, key) in new[] { (TaskbarStyle.Detailed, "menu.style.detailed"), (TaskbarStyle.Compact, "menu.style.compact") })
        {
            var item = Action(s.T(key), () => model.Preferences.UpdateWindows(w => w.TaskbarStyle = style));
            item.IsCheckable = true;
            item.IsChecked = model.Preferences.Windows.TaskbarStyle == style;
            root.Items.Add(item);
        }
        return root;
    }

    static MenuItem Action(string title, Action action)
    {
        var item = new MenuItem { Header = title };
        item.Click += (_, _) => action();
        return item;
    }

    static MenuItem Note(string title) => new() { Header = title, IsEnabled = false };
}
