using System.Windows.Threading;
using Pinch.App.Native;
using Pinch.Core;

namespace Pinch.App.Taskbar;

/// <summary>
/// Drives the taskbar widget and the tray icon from the model (the Mac's StatusItemController): Clawd blinks and
/// glances when idle, types while any session works, sleeps during a jump snooze, looks worried with a red "!"
/// when the hooks are broken (and shivers when they first break), and shows the count of unchecked sessions;
/// beside it the usage in the form that fits the taskbar.
/// </summary>
public sealed class WidgetController : IDisposable
{
    readonly AppModel model;
    readonly SpriteImages images;
    readonly WidgetView view = new();
    readonly TaskbarHost host;
    readonly TrayIcon tray;
    readonly FrameSequencer sequencer;
    string? playing;
    bool wasBroken;
    bool hiddenForJump;
    string? usageKey;
    double lastWidth;

    public TaskbarHost Host => host;
    public WidgetView View => view;
    /// <summary>The widget or the tray icon was clicked: open the menu. The point is in physical screen pixels when it came from the tray.</summary>
    public event Action<WidgetView, System.Drawing.Point?>? MenuRequested;

    public WidgetController(AppModel model, Skin skin, Dispatcher dispatcher)
    {
        this.model = model;
        images = new SpriteImages(skin);
        host = new TaskbarHost(view, dispatcher);
        tray = new TrayIcon(skin);
        sequencer = new FrameSequencer(frame => view.SetSprite(images.Body(frame)), (delay, wake) =>
        {
            var timer = new DispatcherTimer(DispatcherPriority.Normal, dispatcher) { Interval = TimeSpan.FromSeconds(delay) };
            timer.Tick += (_, _) =>
            {
                timer.Stop();
                wake();
            };
            timer.Start();
            return timer.Stop;
        });
        view.Clicked += () => MenuRequested?.Invoke(view, null);
        tray.MenuRequested += point => MenuRequested?.Invoke(view, point);
        model.StateChanged += Refresh;
        model.ScreensAsleepChanged += asleep =>
        {
            sequencer.IsDark = asleep;
            Refresh();
        };
        // The usage key includes the free width, so only a real change of room rebuilds the usage.
        host.Located += Refresh;
    }

    public void Start()
    {
        Refresh();
        host.Start();
        if (Environment.GetEnvironmentVariable("PINCH_SNAPSHOT") is { Length: > 0 } folder) Snapshots.Every(view, folder, "widget", view.Dispatcher);
    }

    /// <summary>While Clawd is out on the screen its taskbar spot is left empty (the width stays).</summary>
    public void SetHiddenForJump(bool hidden)
    {
        hiddenForJump = hidden;
        Refresh();
    }

    void Refresh()
    {
        var now = DateTimeOffset.Now;
        var broken = model.HooksBroken;
        view.SetTheme(TaskbarTheme.Current());
        view.SetSlot(model.Attention.BadgeCount, broken, hiddenForJump);
        if (broken && !wasBroken && Win32.AnimationsEnabled()) view.Shake();
        wasBroken = broken;
        UpdateSprite();
        UpdateUsage(now);
        tray.SetFrame(broken ? "worried" : "idle");
        var tooltip = Tooltip(now);
        tray.SetTooltip(tooltip);
        view.ToolTip = tooltip;
        // The window is as wide as it was placed, so compare what the content now wants (badge, usage, style).
        view.Measure(new System.Windows.Size(double.PositiveInfinity, double.PositiveInfinity));
        if (Math.Abs(view.DesiredSize.Width - lastWidth) > 0.5)
        {
            lastWidth = view.DesiredSize.Width;
            host.Place();
        }
    }

    /// <summary>Broken hooks first (a silent failure is the worst case), then snooze, work, and idle.</summary>
    void UpdateSprite()
    {
        (string Name, FrameMotion? Motion) state = model.HooksBroken ? ("worried", null)
            : model.JumpSnoozed ? ("sleep", null)
            : model.IsAnySessionWorking ? ("typing", ClawdMotions.Typing)
            : ("idle", ClawdMotions.MenuIdle);
        if (state.Motion is null || hiddenForJump || model.ScreensAsleep)
        {
            if (playing is not null || sequencer.IsPlaying) sequencer.Stop();
            playing = null;
            sequencer.Hold(state.Motion is null ? state.Name : "idle");
            return;
        }
        if (playing == state.Name && sequencer.IsPlaying) return;
        playing = state.Name;
        sequencer.Play(state.Motion);
    }

    void UpdateUsage(DateTimeOffset now)
    {
        var usage = TaskbarContent.For(model.Usage, model.Prefs.UsageMenuBar, now);
        var style = model.Preferences.Windows.TaskbarStyle;
        var text = usage is null ? null : UsageWords(usage, now);
        var key = usage is null ? "none" : string.Join('|', usage.Rows.Select(r => $"{r.Percent},{r.Pace},{text!.Reset(r)}")) + $"|{text!.Compact}|{style}|{host.FreeWidth:0}|{TaskbarTheme.Current().Light}|{model.Attention.BadgeCount}|{model.HooksBroken}";
        if (key == usageKey) return;
        usageKey = key;
        if (usage is null || text is null)
        {
            view.SetUsage(null);
            return;
        }
        var detailed = view.Detailed(usage, text);
        var compact = view.Compact(usage, text);
        var form = WidgetLayout.Choose(style, host.FreeWidth, view.Measure(detailed, compact));
        view.SetUsage(form switch
        {
            WidgetForm.Detailed => detailed,
            WidgetForm.Compact => compact,
            _ => null,
        });
    }

    WidgetUsageText UsageWords(TaskbarUsage usage, DateTimeOffset now)
    {
        var s = model.Strings;
        string Reset(TaskbarRow row) => row.Kind == UsageWindowKind.Session
            ? UsageText.Duration(row.ResetsAt - now, s)
            : UsageText.Day(row.ResetsAt.ToLocalTime(), model.Culture);
        var compact = s.F(usage.Compact.Weekly ? "usage.menuBar.weekly" : "usage.menuBar.session", usage.Compact.Percent);
        return new WidgetUsageText(s.T("taskbar.session"), s.T("taskbar.weekly"), Reset, compact);
    }

    /// <summary>"Pinch", then the usage and when each limit resets.</summary>
    string Tooltip(DateTimeOffset now)
    {
        var s = model.Strings;
        var lines = new List<string> { "Pinch" };
        if (model.Usage?.Current(now) is { } reading)
        {
            foreach (var kind in new[] { UsageWindowKind.Session, UsageWindowKind.Weekly })
            {
                if (reading.Window(kind) is not { } w) continue;
                var name = s.T(kind == UsageWindowKind.Session ? "usage.session" : "usage.weekly");
                var reset = UsageText.Reset(kind, w.ResetsAt.ToLocalTime(), now, s, model.Culture);
                lines.Add($"{name} {Math.Floor(w.UsedPercentage)}% · {reset}");
            }
        }
        return string.Join('\n', lines);
    }

    public void Dispose()
    {
        sequencer.Stop();
        host.Dispose();
        tray.Dispose();
    }
}
