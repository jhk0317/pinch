using System.Windows.Threading;
using Pinch.App.Native;
using Pinch.Core;

namespace Pinch.App.Taskbar;

/// <summary>What the widget shows, taken from the model on the app's thread and handed to the widget's thread.</summary>
public sealed record WidgetState(
    int Badge, bool Broken, bool JumpSnoozed, bool Working, bool ScreensAsleep,
    UsageReading? Usage, UsageMenuBarMode UsageMode, UsageMenuBarFigure UsageFigure, TaskbarStyle Style, Strings Strings,
    System.Globalization.CultureInfo Culture)
{
    public static WidgetState From(AppModel model) => new(
        model.Attention.BadgeCount, model.HooksBroken, model.JumpSnoozed, model.IsAnySessionWorking, model.ScreensAsleep,
        model.Usage, model.Prefs.UsageMenuBar, model.Prefs.UsageMenuBarFigure, model.Preferences.Windows.TaskbarStyle, model.Strings, model.Culture);
}

/// <summary>
/// Drives the taskbar widget (the Mac's StatusItemController): Clawd blinks and glances when idle, types while any
/// session works, sleeps during a jump snooze, looks worried with a red "!" when the hooks are broken (and shivers
/// when they first break), and shows the count of unchecked sessions; beside it the usage in the form that fits.
/// Lives on the widget's own thread (<see cref="WidgetThread"/>): everything here runs there.
/// </summary>
public sealed class WidgetController : IDisposable
{
    readonly SpriteImages images;
    readonly WidgetView view = new();
    readonly TaskbarHost host;
    readonly FrameSequencer sequencer;
    WidgetState? state;
    string? playing;
    bool wasBroken;
    bool hiddenForJump;
    string? usageKey;
    double lastWidth;

    public TaskbarHost Host => host;
    public WidgetView View => view;
    /// <summary>The widget was clicked; the point is its top-left corner in physical screen pixels.</summary>
    public event Action<RectD>? Clicked;

    public WidgetController(Skin skin, Dispatcher dispatcher)
    {
        images = new SpriteImages(skin);
        host = new TaskbarHost(view, dispatcher);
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
        view.Clicked += () =>
        {
            try
            {
                var topLeft = view.PointToScreen(new System.Windows.Point(0, 0));
                var bottomRight = view.PointToScreen(new System.Windows.Point(view.ActualWidth, view.ActualHeight));
                Clicked?.Invoke(RectD.FromEdges(topLeft.X, topLeft.Y, bottomRight.X, bottomRight.Y));
            }
            catch (InvalidOperationException) { }
        };
        // The usage key includes the free width, so only a real change of room rebuilds the usage.
        host.Located += Refresh;
    }

    public void Start(bool attach)
    {
        Refresh();
        if (!attach) return;
        host.Start();
        if (Environment.GetEnvironmentVariable("PINCH_SNAPSHOT") is { Length: > 0 } folder) Snapshots.Every(view, folder, "widget", view.Dispatcher);
    }

    public void Apply(WidgetState next)
    {
        if (state is { } old && old.ScreensAsleep != next.ScreensAsleep) sequencer.IsDark = next.ScreensAsleep;
        state = next;
        Refresh();
    }

    /// <summary>While Clawd is out on the screen its taskbar spot is left empty (the width stays).</summary>
    public void SetHiddenForJump(bool hidden)
    {
        hiddenForJump = hidden;
        Refresh();
    }

    void Refresh()
    {
        if (state is not { } s) return;
        host.SetStyle(s.Style);
        var now = DateTimeOffset.Now;
        view.SetTheme(TaskbarTheme.Current());
        view.SetSlot(s.Badge, s.Broken, hiddenForJump);
        if (s.Broken && !wasBroken && Win32.AnimationsEnabled()) view.Shake();
        wasBroken = s.Broken;
        UpdateSprite(s);
        UpdateUsage(s, now);
        view.ToolTip = Tooltip(s, now);
        // The window is as wide as it was placed, so compare what the content now wants (badge, usage, style).
        view.Measure(new System.Windows.Size(double.PositiveInfinity, double.PositiveInfinity));
        if (Math.Abs(view.DesiredSize.Width - lastWidth) > 0.5)
        {
            lastWidth = view.DesiredSize.Width;
            host.Place();
        }
    }

    /// <summary>Broken hooks first (a silent failure is the worst case), then snooze, work, and idle.</summary>
    void UpdateSprite(WidgetState s)
    {
        (string Name, FrameMotion? Motion) sprite = s.Broken ? ("worried", null)
            : s.JumpSnoozed ? ("sleep", null)
            : s.Working ? ("typing", ClawdMotions.Typing)
            : ("idle", ClawdMotions.MenuIdle);
        if (sprite.Motion is null || hiddenForJump || s.ScreensAsleep)
        {
            if (playing is not null || sequencer.IsPlaying) sequencer.Stop();
            playing = null;
            sequencer.Hold(sprite.Motion is null ? sprite.Name : "idle");
            return;
        }
        if (playing == sprite.Name && sequencer.IsPlaying) return;
        playing = sprite.Name;
        sequencer.Play(sprite.Motion);
    }

    void UpdateUsage(WidgetState s, DateTimeOffset now)
    {
        var usage = TaskbarContent.For(s.Usage, s.UsageMode, s.UsageFigure, now);
        var text = usage is null ? null : UsageWords(s, usage, now);
        var key = usage is null ? "none" : string.Join('|', usage.Rows.Select(r => $"{r.Percent},{r.Pace},{text!.Reset(r)}")) + $"|{string.Join(',', text!.Compact.Select(c => c.Text + c.Pace))}|{s.Style}|{host.FreeWidth:0}|{TaskbarTheme.Current().Light}|{s.Badge}|{s.Broken}";
        if (key == usageKey) return;
        usageKey = key;
        if (usage is null || text is null)
        {
            view.SetUsage(null);
            return;
        }
        var detailed = view.Detailed(usage, text);
        var compact = view.Compact(usage, text);
        var form = WidgetLayout.Choose(s.Style, host.FreeWidth, view.Measure(detailed, compact));
        view.SetUsage(form switch
        {
            WidgetForm.Detailed => detailed,
            WidgetForm.Compact => compact,
            _ => null,
        });
    }

    static WidgetUsageText UsageWords(WidgetState s, TaskbarUsage usage, DateTimeOffset now)
    {
        string Reset(TaskbarRow row) => row.Kind == UsageWindowKind.Session
            ? UsageText.Duration(row.ResetsAt - now, s.Strings)
            : UsageText.Day(row.ResetsAt.ToLocalTime(), s.Culture);
        var compact = usage.Compact
            .Select(c => (s.Strings.F(c.Weekly ? "usage.menuBar.weekly" : "usage.menuBar.session", c.Percent), c.Pace)).ToList();
        return new WidgetUsageText(s.Strings.T("taskbar.session"), s.Strings.T("taskbar.weekly"), Reset, compact);
    }

    /// <summary>"Pinch", then the usage and when each limit resets.</summary>
    public static string Tooltip(WidgetState s, DateTimeOffset now)
    {
        var lines = new List<string> { "Pinch" };
        if (s.Usage?.Current(now) is { } reading)
        {
            foreach (var kind in new[] { UsageWindowKind.Session, UsageWindowKind.Weekly })
            {
                if (reading.Window(kind) is not { } w) continue;
                var name = s.Strings.T(kind == UsageWindowKind.Session ? "usage.session" : "usage.weekly");
                var reset = UsageText.Reset(kind, w.ResetsAt.ToLocalTime(), now, s.Strings, s.Culture);
                lines.Add($"{name} {Math.Floor(w.UsedPercentage)}% · {reset}");
            }
        }
        return string.Join('\n', lines);
    }

    public void Dispose()
    {
        sequencer.Stop();
        host.Dispose();
    }
}
