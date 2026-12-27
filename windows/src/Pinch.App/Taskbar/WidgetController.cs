using System.Windows.Threading;
using Pinch.App.Native;
using Pinch.Core;

namespace Pinch.App.Taskbar;

/// <summary>One character in the taskbar, and what it speaks for.</summary>
public sealed record CharacterState(Agent Agent, int Badge, bool Broken, bool Working, UsageReading? Usage);

/// <summary>What the widget shows, taken from the model on the app's thread and handed to the widget's thread.</summary>
public sealed record WidgetState(
    IReadOnlyList<CharacterState> Characters, bool JumpSnoozed, bool ScreensAsleep,
    UsageMenuBarMode UsageMode, UsageMenuBarFigure UsageFigure, TaskbarStyle Style, Strings Strings, System.Globalization.CultureInfo Culture)
{
    public bool Broken => Characters.Any(c => c.Broken);

    public static WidgetState From(AppModel model)
    {
        var shown = model.Shown;
        // One character for both tools speaks for both: their sessions, their work, a problem with either.
        var shared = shown.Count == 1 && model.Prefs.Agents.Count > 1;
        return new([.. shown.Select(agent => new CharacterState(agent,
                shared ? model.BadgeCount : model.Of(agent).Attention.BadgeCount,
                (shared ? model.Prefs.Agents : [agent]).Any(model.HooksBroken),
                model.IsAnySessionWorking(shared ? null : agent), model.UsageFor(agent)))],
            model.JumpSnoozed, model.ScreensAsleep, model.Prefs.UsageMenuBar, model.Prefs.UsageMenuBarFigure, model.Preferences.Windows.TaskbarStyle,
            model.Strings, model.Culture);
    }
}

/// <summary>
/// Drives the taskbar widget (the Mac's StatusItemController): each character blinks and glances when idle, types while a
/// session of its tool works, sleeps during a jump snooze, looks worried with a red "!" when the hooks are broken (and shivers
/// when they first break), and shows the count of unchecked sessions; beside it the usage in the form that fits.
/// Lives on the widget's own thread (<see cref="WidgetThread"/>): everything here runs there.
/// </summary>
public sealed class WidgetController : IDisposable
{
    /// <summary>One character's art, motion and what it last showed.</summary>
    sealed class Character
    {
        public required SpriteImages Images { get; init; }
        public required CharacterView View { get; init; }
        public required FrameSequencer Sequencer { get; init; }
        public string? Playing;
        public bool WasBroken, HiddenForJump;
    }

    readonly Dictionary<Agent, Character> characters = [];
    readonly WidgetView view = new();
    readonly TaskbarHost host;
    WidgetState? state;
    string? usageKey;
    double lastWidth;

    public TaskbarHost Host => host;
    public WidgetView View => view;
    /// <summary>The widget was clicked; the point is its top-left corner in physical screen pixels.</summary>
    public event Action<RectD>? Clicked;

    public WidgetController(IReadOnlyDictionary<Agent, Skin> skins, Dispatcher dispatcher)
    {
        host = new TaskbarHost(view, dispatcher);
        foreach (var (agent, skin) in skins)
        {
            var images = new SpriteImages(skin);
            var shown = new CharacterView(agent);
            characters[agent] = new Character
            {
                Images = images, View = shown,
                Sequencer = new FrameSequencer(frame => shown.SetSprite(images.Body(frame)), (delay, wake) =>
                {
                    var timer = new DispatcherTimer(DispatcherPriority.Normal, dispatcher) { Interval = TimeSpan.FromSeconds(delay) };
                    timer.Tick += (_, _) =>
                    {
                        timer.Stop();
                        wake();
                    };
                    timer.Start();
                    return timer.Stop;
                }),
            };
        }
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
        if (state is { } old && old.ScreensAsleep != next.ScreensAsleep)
            foreach (var c in characters.Values) c.Sequencer.IsDark = next.ScreensAsleep;
        state = next;
        Refresh();
    }

    /// <summary>While a character is out on the screen its taskbar spot is left empty (the width stays).</summary>
    public void SetHiddenForJump(Agent agent, bool hidden)
    {
        characters[agent].HiddenForJump = hidden;
        Refresh();
    }

    /// <summary>The character's rectangle on screen in physical pixels; one that isn't in the taskbar leaps from the shown one's place.</summary>
    public RectD? ScreenRect(Agent agent) =>
        (view.Characters.FirstOrDefault(c => c.Agent == agent) ?? view.Characters.FirstOrDefault()) is { } shown ? host.ScreenRect(shown.Slot) : null;

    /// <summary>The character's width in the taskbar in DIPs (whole physical pixels per art pixel, so it varies a little with the display scale).</summary>
    public double SpriteWidth(Agent agent)
    {
        var skin = characters[agent].Images.Skin;
        return CharacterLook.Of(agent).Taskbar(skin.Width, skin.Height, view.Scale).Width;
    }

    void Refresh()
    {
        if (state is not { } s) return;
        host.SetStyle(s.Style);
        var now = DateTimeOffset.Now;
        view.SetTheme(TaskbarTheme.Current());
        foreach (var (agent, c) in characters)
        {
            if (s.Characters.FirstOrDefault(x => x.Agent == agent) is not { } own)
            {
                c.Sequencer.Stop();
                c.Playing = null;
                continue;
            }
            c.View.SetSlot(own.Badge, own.Broken, c.HiddenForJump);
            if (own.Broken && !c.WasBroken && Win32.AnimationsEnabled()) c.View.Shake();
            c.WasBroken = own.Broken;
            UpdateSprite(s, own, c);
        }
        UpdateUsage(s, now);
        view.Show([.. s.Characters.Select(x => characters[x.Agent].View)]);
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
    static void UpdateSprite(WidgetState s, CharacterState own, Character c)
    {
        (string Name, FrameMotion? Motion) sprite = own.Broken ? ("worried", null)
            : s.JumpSnoozed ? ("sleep", null)
            : own.Working ? ("typing", ClawdMotions.Typing)
            : ("idle", ClawdMotions.MenuIdle);
        if (sprite.Motion is null || c.HiddenForJump || s.ScreensAsleep)
        {
            if (c.Playing is not null || c.Sequencer.IsPlaying) c.Sequencer.Stop();
            c.Playing = null;
            c.Sequencer.Hold(sprite.Motion is null ? sprite.Name : "idle");
            return;
        }
        if (c.Playing == sprite.Name && c.Sequencer.IsPlaying) return;
        c.Playing = sprite.Name;
        c.Sequencer.Play(sprite.Motion);
    }

    /// <summary>Every character shows its usage in the same form, the widest that fits them all.</summary>
    void UpdateUsage(WidgetState s, DateTimeOffset now)
    {
        var all = s.Characters.Select(own =>
        {
            var usage = TaskbarContent.For(own.Usage, s.UsageMode, s.UsageFigure, now);
            return (Own: own, Usage: usage, Text: usage is null ? null : UsageWords(s, usage, now));
        }).ToList();
        var key = string.Join(';', all.Select(x => $"{x.Own.Agent}|{x.Own.Badge}|{x.Own.Broken}|" + (x.Usage is null ? "none"
                : string.Join('|', x.Usage.Rows.Select(r => $"{r.Percent},{r.Pace},{x.Text!.Reset(r)}")) + $"|{string.Join(',', x.Text!.Compact.Select(c => c.Text + c.Pace))}")))
            + $"|{s.Style}|{host.FreeWidth:0}|{TaskbarTheme.Current().Light}";
        if (key == usageKey) return;
        usageKey = key;
        var parts = all.Select(x => (View: characters[x.Own.Agent].View, Detailed: x.Usage is null ? null : view.Detailed(x.Usage, x.Text!),
            Compact: x.Usage is null ? null : view.Compact(x.Usage, x.Text!))).ToList();
        var form = WidgetLayout.Choose(s.Style, host.FreeWidth, WidgetLayout.Widths([.. parts.Select(p => new WidgetCharacter(p.View.SlotWidth,
            p.Detailed is null ? null : WidgetView.WidthOf(p.Detailed), p.Compact is null ? null : WidgetView.WidthOf(p.Compact)))]));
        foreach (var p in parts)
            p.View.SetUsage(form switch
            {
                WidgetForm.Detailed => p.Detailed,
                WidgetForm.Compact => p.Compact,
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

    /// <summary>"Pinch", then the usage and when each limit resets, under each tool's name when there are two.</summary>
    public static string Tooltip(WidgetState s, DateTimeOffset now)
    {
        var lines = new List<string> { "Pinch" };
        foreach (var own in s.Characters)
        {
            if (own.Usage?.Current(now) is not { } reading) continue;
            if (s.Characters.Count > 1) lines.Add(Strings.Name(own.Agent));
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

    /// <summary>The tray icon's hover text: one short line per tool when there are two (Windows keeps 127 characters).</summary>
    public static string TrayTooltip(WidgetState s, DateTimeOffset now)
    {
        if (s.Characters.Count < 2) return Tooltip(s, now);
        var lines = new List<string> { "Pinch" };
        foreach (var own in s.Characters)
        {
            if (own.Usage?.Current(now) is not { } reading) continue;
            var figures = new[] { (UsageWindowKind.Session, "usage.menuBar.session"), (UsageWindowKind.Weekly, "usage.menuBar.weekly") }
                .Where(f => reading.Window(f.Item1) is not null).Select(f => s.Strings.F(f.Item2, (int)Math.Floor(reading.Window(f.Item1)!.UsedPercentage)));
            lines.Add($"{Strings.Name(own.Agent)} {string.Join(" · ", figures)}");
        }
        return string.Join('\n', lines);
    }

    public void Dispose()
    {
        foreach (var c in characters.Values) c.Sequencer.Stop();
        host.Dispose();
    }
}
