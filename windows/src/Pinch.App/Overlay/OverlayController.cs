using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Pinch.App.Native;
using Pinch.App.Taskbar;
using Pinch.Core;

namespace Pinch.App.Overlay;

/// <summary>
/// Performs one tool's presentation commands (the Mac's OverlayController, spec §5.2, §5.9, Windows spec §5.2): Clawd (or Codex) pops up
/// out of the taskbar, bounces like a Dock icon, shows the bubble, rebounces, and drops back, with the moods:
/// cheering or tapping while it bounces, blinking, tapping or dozing while it rests, waving at the pointer, bowing
/// when clicked, dancing when everything is done, and a hat at night or in December.
/// </summary>
public sealed class OverlayController : IDisposable
{
    static readonly TimeSpan[] NoticeHops = [TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(6)];
    static readonly TimeSpan NoticeStay = TimeSpan.FromSeconds(10);
    static readonly SolidColorBrush ClickableClear = Frozen(Color.FromArgb(1, 0, 0, 0));

    abstract record Step
    {
        public sealed record Command(PresentationCommand Value) : Step;
        public sealed record NoticeHop(int Id) : Step;
        public sealed record NoticeEnd(int Id, bool Clicked) : Step;
    }

    enum Performance { Bow, Dance }

    readonly AppModel model;
    readonly CharacterLook look;
    readonly BubbleDesk desk;
    readonly WidgetThread widget;
    readonly Dispatcher dispatcher;
    readonly Skin skin;
    readonly SpriteImages images;
    readonly OverlayWindow window = new();
    readonly ClawdSprite sprite;
    readonly BubbleView bubble = new() { Visibility = Visibility.Hidden };
    readonly Rectangle spriteHit = new() { Fill = ClickableClear, Cursor = System.Windows.Input.Cursors.Hand };
    readonly SoundPlayer sounds;
    readonly FrameSequencer sequencer;
    readonly DispatcherTimer hoverTimer;
    readonly Queue<Step> queue = new();
    readonly List<DispatcherTimer> noticeTimers = [];

    (int Id, IReadOnlyList<UsageNotice> Value)? notice;
    int noticeSerial;
    bool busy, landed, hovering, screensAsleep, performing;
    PointD start, landing;
    RectD panelPhysical;
    double scale = 1;
    /// <summary>The taskbar Clawd's size relative to the landed one, so the leap starts and ends at the size it has there.</summary>
    double startScale = MotionPhases.MenuScale;
    RectD spriteHitRect;
    RestingMood restingMood = RestingMood.Content;
    Gaze? gaze;
    DateTimeOffset? clickedAt;

    /// <summary>The tool whose character this is; the desk shares one bubble between them.</summary>
    public Agent Agent { get; }
    public bool IsOut { get; private set; }
    /// <summary>Landed and not leaving yet: its rows belong in the bubble.</summary>
    public bool WantsBubble { get; private set; }
    public IReadOnlyList<AttentionLine> Lines { get; private set; } = [];
    public int Overflow { get; private set; }
    public IReadOnlyList<UsageNotice> Notices => notice?.Value ?? [];
    public TaskbarGeometry? Geometry { get; private set; }
    /// <summary>The monitor it was last laid out on.</summary>
    public IntPtr Monitor { get; private set; }

    /// <summary>A session was clicked (Clawd for the newest, or its bubble row).</summary>
    public event Action<string>? Selected;

    public OverlayController(AppModel model, Agent agent, Skin skin, WidgetThread widget, SoundPlayer sounds, BubbleDesk desk, Dispatcher dispatcher)
    {
        this.model = model;
        Agent = agent;
        look = CharacterLook.Of(agent);
        this.sounds = sounds;
        this.desk = desk;
        this.skin = skin;
        this.widget = widget;
        this.dispatcher = dispatcher;
        images = new SpriteImages(skin);
        sprite = new ClawdSprite(skin, look.LandedPixel);
        sequencer = new FrameSequencer(frame => sprite.Image.Source = images.Stage(frame), (delay, wake) =>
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
        hoverTimer = new DispatcherTimer(DispatcherPriority.Input, dispatcher) { Interval = TimeSpan.FromMilliseconds(50) };
        hoverTimer.Tick += (_, _) => EvaluateHover();

        window.Stage.Children.Add(sprite.Image);
        window.Stage.Children.Add(spriteHit);
        window.Stage.Children.Add(bubble);
        sprite.Image.Source = images.Stage("idle");
        bubble.Selected += id =>
        {
            desk.Clicked(id);
            Selected?.Invoke(id);
        };
        bubble.NoticeClicked += desk.DismissNotices;
        spriteHit.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            if (Lines.Count == 0)
            {
                DismissNotice();
                return;
            }
            clickedAt = DateTimeOffset.Now;
            Selected?.Invoke(Lines[^1].SessionId);
        };
        if (Environment.GetEnvironmentVariable("PINCH_SNAPSHOT") is { Length: > 0 } folder)
            Snapshots.Every(window.Stage, folder, agent == Agent.Codex ? "overlay-codex" : "overlay", dispatcher, onlyWhile: () => IsOut);
    }

    static bool ReduceMotion => !Win32.AnimationsEnabled();

    /// <summary>One of its rows was clicked, in whichever window the bubble hangs.</summary>
    public void NoteClick() => clickedAt = DateTimeOffset.Now;

    // MARK: frames and moods

    /// <summary>The motion in tonight's (or December's) hat, when the skin has one for every frame of it.</summary>
    FrameMotion Dressed(FrameMotion motion) => motion.Wearing(ClawdMood.HatAt(DateTimeOffset.Now, TimeZoneInfo.Local), skin.HasStageFrame);

    string FrameName(string name) => Dressed(new FrameMotion([new MotionStep(name, 1)], false)).Steps[0].Frame;

    /// <summary>Done alerts cheer on every bounce; a waiting one taps its feet under a "?". A usage notice on its own startles ("!"), or cheers when a limit has reset.</summary>
    FrameMotion AlertMotion(int bounces, double duration)
    {
        if (Lines.Count == 0 && notice is { } n)
        {
            if (n.Value.All(v => v.Event is UsageEvent.LimitBack)) return ClawdMotions.Cheer(bounces, duration);
            return new FrameMotion([new MotionStep("startled", duration), new MotionStep("idle", 0.3)], false);
        }
        return Lines.Any(l => l.Kind == AlertKind.Waiting) ? ClawdMotions.Wait : ClawdMotions.Cheer(bounces, duration);
    }

    /// <summary>Between bounces: blinking, tapping or dozing, or waving while the pointer is over Clawd.</summary>
    void Rest()
    {
        if (!IsOut || !landed || performing || screensAsleep) return;
        sequencer.Play(Dressed(gaze is { } g ? ClawdMotions.Wave(g) : ClawdMotions.Resting(restingMood)));
    }

    public void SetRestingMood(RestingMood mood)
    {
        if (mood == restingMood) return;
        restingMood = mood;
        if (!busy) Rest();
    }

    /// <summary>A click within the last two seconds counts for the acknowledgement it caused.</summary>
    bool TakeClick()
    {
        var clicked = clickedAt is { } at && DateTimeOffset.Now - at < TimeSpan.FromSeconds(2);
        clickedAt = null;
        return clicked;
    }

    // MARK: presenter

    public void Perform(IReadOnlyList<PresentationCommand> commands)
    {
        foreach (var c in commands) queue.Enqueue(new Step.Command(c));
        // A new alert does not wait out a bow or a dance: the flourish ends here and the queue moves on.
        if (performing && commands.Any(c => c.IsNewAlert)) sequencer.Finish();
        RunNext();
    }

    void RunNext()
    {
        if (busy || queue.Count == 0) return;
        busy = true;
        void Done()
        {
            busy = false;
            RunNext();
        }
        switch (queue.Dequeue())
        {
            case Step.Command(var command):
                Execute(command, Done);
                break;
            case Step.NoticeHop(var id):
                if (notice?.Id != id || !IsOut || Lines.Count > 0) Done();
                else Hop(Done);
                break;
            case Step.NoticeEnd(var id, var clicked):
                EndNotice(id, clicked, Done);
                break;
        }
    }

    void Execute(PresentationCommand command, Action done)
    {
        switch (command)
        {
            case PresentationCommand.JumpOut j:
                if (IsOut) Update(j.Lines, j.Overflow, hop: true, j.Sound, done);
                else JumpOut(j.Lines, j.Overflow, j.Sound, done);
                break;
            case PresentationCommand.Update u:
                Update(u.Lines, u.Overflow, u.Hop, u.Sound, done);
                break;
            case PresentationCommand.Rebounce r:
                if (!IsOut)
                {
                    done();
                    return;
                }
                Play(r.Sound);
                Hop(done);
                break;
            case PresentationCommand.ReturnToMenuBar back:
                if (!IsOut)
                {
                    done();
                    return;
                }
                // A usage notice still showing keeps Clawd out until it ends on its own, unless jumps are being
                // held back (snooze, screen sharing): then it ends now.
                if (notice is { } n && back.Reason == ReturnReason.HeldBack)
                {
                    EndNotice(n.Id, false, done);
                    return;
                }
                if (notice is not null)
                {
                    Lines = [];
                    Overflow = 0;
                    ShowBubble();
                    done();
                    return;
                }
                ReturnToTaskbar(back.Reason, done);
                break;
            case PresentationCommand.SoundCue cue:
                Play(cue.Kind);
                done();
                break;
            case PresentationCommand.Notice shown:
                Show(shown.Notices, shown.Sound, done);
                break;
            default:
                done();
                break;
        }
    }

    // MARK: usage notices (Mac spec §5.11)

    /// <summary>Jumps out (or, when already out, adds the row and hops once) with the sound; hops again at 3 and 6 s; leaves after 10 s, or only its row goes when sessions still wait.</summary>
    void Show(IReadOnlyList<UsageNotice> value, AlertKind? sound, Action done)
    {
        CancelNoticeTimers();
        var id = ++noticeSerial;
        notice = (id, value);
        if (!IsOut || Lines.Count == 0)
            foreach (var delay in NoticeHops) Schedule(new Step.NoticeHop(id), delay);
        Schedule(new Step.NoticeEnd(id, false), NoticeStay);
        if (IsOut) Update(Lines, Overflow, hop: true, sound, done);
        else JumpOut([], 0, sound, done);
    }

    public void DismissNotice()
    {
        if (notice is not { } n) return;
        queue.Enqueue(new Step.NoticeEnd(n.Id, true));
        RunNext();
    }

    void EndNotice(int id, bool clicked, Action done)
    {
        if (notice?.Id != id)
        {
            done();
            return;
        }
        CancelNoticeTimers();
        notice = null;
        if (!IsOut)
        {
            done();
            return;
        }
        if (Lines.Count > 0)
        {
            ShowBubble();
            done();
            return;
        }
        LeaveScreen();
        if (!clicked || !landed || screensAsleep)
        {
            LeapBack(done);
            return;
        }
        Settle();
        Perform(Performance.Bow, () => LeapBack(done));
    }

    void Schedule(Step step, TimeSpan delay)
    {
        var timer = new DispatcherTimer(DispatcherPriority.Normal, dispatcher) { Interval = delay };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            queue.Enqueue(step);
            RunNext();
        };
        timer.Start();
        noticeTimers.Add(timer);
    }

    void CancelNoticeTimers()
    {
        foreach (var t in noticeTimers) t.Stop();
        noticeTimers.Clear();
    }

    // MARK: commands

    void JumpOut(IReadOnlyList<AttentionLine> newLines, int newOverflow, AlertKind? sound, Action done)
    {
        Lines = newLines;
        Overflow = newOverflow;
        if (!LayoutForCurrentScreen())
        {
            Play(sound); // no screen: the sound and the badge still tell
            done();
            return;
        }
        IsOut = true;
        landed = false;
        performing = false;
        gaze = null;
        window.ClickThrough = true;
        sequencer.Stop();
        HideBubble();
        SetSprite(FrameName("idle"), start, new SizeD(startScale, startScale));
        sprite.Opacity = 1;
        window.ShowFront();
        widget.SetHiddenForJump(Agent, true);
        Play(sound);

        if (ReduceMotion)
        {
            SetSprite(FrameName("idle"), landing, new SizeD(1, 1));
            sprite.Opacity = 0;
            sprite.Fade(1, () => Land(done));
            return;
        }
        sprite.Run(MotionPhases.Crouch(start, startScale), () => sprite.Run(MotionPhases.Leap(start, landing, startScale), () => Land(done)));
    }

    void Land(Action done)
    {
        ShowBubble();
        StartHoverTracking(); // from the landing on, so the first bounces can already be calmed by hovering
        void Finish()
        {
            landed = true;
            Rest();
            done();
        }
        if (hovering)
        {
            Finish();
            return;
        }
        var bounce = ReduceMotion ? MotionPhases.ReducedHop : MotionPhases.LandingBounce;
        sequencer.Play(Dressed(AlertMotion(bounce.Heights.Length, bounce.Duration)));
        sprite.Run(MotionPhases.Bounce(landing, bounce.Heights, bounce.Duration), Finish);
    }

    void Update(IReadOnlyList<AttentionLine> newLines, int newOverflow, bool hop, AlertKind? sound, Action done)
    {
        Lines = newLines;
        Overflow = newOverflow;
        if (!IsOut)
        {
            done();
            return;
        }
        ShowBubble();
        if (hop)
        {
            Play(sound);
            Hop(done);
        }
        else if (TakeClick() && landed)
        {
            // Clicked, and other sessions still need you: a thank-you bow, then back to resting.
            Perform(Performance.Bow, () =>
            {
                Rest();
                done();
            });
        }
        else
        {
            Rest();
            done();
        }
    }

    /// <summary>In the dark nothing animates: a bow or dance in progress finishes at once, and motions started meanwhile hold one frame.</summary>
    public void SetScreensAsleep(bool asleep)
    {
        screensAsleep = asleep;
        sequencer.IsDark = asleep;
        if (!asleep) Rest();
    }

    void Hop(Action done)
    {
        if (hovering || screensAsleep || performing)
        {
            done(); // hold still under the pointer or in the dark
            return;
        }
        var bounce = ReduceMotion ? MotionPhases.ReducedHop : MotionPhases.HopBounce;
        var motion = AlertMotion(bounce.Heights.Length, bounce.Duration);
        if (restingMood == RestingMood.Dozing)
        {
            // Woken with a start for the first bounce, then the usual cheer or tapping.
            var first = bounce.Duration / bounce.Heights.Length;
            var rest = AlertMotion(Math.Max(1, bounce.Heights.Length - 1), bounce.Duration - first);
            motion = new FrameMotion([new MotionStep("startled", first), .. rest.Steps], false);
        }
        sequencer.Play(Dressed(motion));
        sprite.Run(MotionPhases.Bounce(landing, bounce.Heights, bounce.Duration), () =>
        {
            Rest();
            done();
        });
    }

    // MARK: bow and dance

    /// <summary>Plays a bow or a dance in place (frames, plus a tilt or a wiggle unless animations are off).</summary>
    void Perform(Performance performance, Action done)
    {
        performing = true;
        var frames = performance == Performance.Bow ? ClawdMotions.Bow : ClawdMotions.Dance;
        if (!ReduceMotion)
        {
            if (performance == Performance.Bow) sprite.Bow();
            else sprite.Wiggle(8, 0.33);
        }
        sequencer.Play(Dressed(frames), () =>
        {
            performing = false;
            sprite.EndPerformance(); // already over unless cut short
            done();
        });
    }

    void ReturnToTaskbar(ReturnReason reason, Action done)
    {
        var farewell = ClawdMood.FarewellFor(reason, TakeClick(), model.IsAnySessionWorking());
        LeaveScreen();
        if (!landed || screensAsleep || farewell == Farewell.Leap)
        {
            LeapBack(done);
            return;
        }
        Settle();
        Perform(farewell == Farewell.Dance ? Performance.Dance : Performance.Bow, () => LeapBack(done));
    }

    /// <summary>Stops listening to the pointer and hides the bubble before Clawd goes back.</summary>
    void LeaveScreen()
    {
        StopHoverTracking();
        hovering = false;
        gaze = null;
        window.ClickThrough = true;
        HideBubble();
    }

    void LeapBack(Action done)
    {
        landed = false;
        performing = false;
        sequencer.Stop();
        void Finish()
        {
            window.Hide();
            widget.SetHiddenForJump(Agent, false);
            IsOut = false;
            Lines = [];
            notice = null;
            CancelNoticeTimers();
            done();
        }
        if (ReduceMotion)
        {
            sprite.Fade(0, Finish);
            return;
        }
        SetSprite(FrameName("idle"), landing, new SizeD(1, 1));
        sprite.Run(MotionPhases.LeapBack(landing, start, startScale), Finish);
    }

    // MARK: layout

    /// <summary>
    /// Picks the monitor under the pointer and lays the window out over the taskbar Clawd, the landing spot and room
    /// for the widest bubble (<see cref="TaskbarGeometry"/>). False when no monitor is found: Clawd then stays put.
    /// </summary>
    bool LayoutForCurrentScreen()
    {
        if (!Win32.GetCursorPos(out var cursor)) cursor = default;
        var monitor = Win32.MonitorFromPoint(cursor, Win32.MONITOR_DEFAULTTONEAREST);
        if (monitor == IntPtr.Zero) return false;
        var info = Win32.MonitorInfo(monitor);
        scale = Win32.MonitorScale(monitor);
        RectD Dip(RECT r) => new(r.Left / scale, r.Top / scale, r.Width / scale, r.Height / scale);
        var screen = Dip(info.Monitor);
        RectD? Anchor(Agent character) => widget.ScreenRect(character) is { } r && r.MidX >= info.Monitor.Left && r.MidX < info.Monitor.Right
            && r.MidY >= info.Monitor.Top && r.MidY < info.Monitor.Bottom ? new RectD(r.X / scale, r.Y / scale, r.Width / scale, r.Height / scale) : null;
        var anchor = Anchor(Agent);
        startScale = anchor is null ? MotionPhases.MenuScale : MotionPhases.StartScale(widget.SpriteWidth(Agent), look.LandedSize.Width);
        // The other character is out already: stand beside it, though the widget has moved since (its badge).
        var lead = desk.SharedSpot(this, monitor) ?? Anchor(Agent.Claude) ?? anchor;
        var layout = TaskbarGeometry.Compute(screen, Dip(info.Work), anchor, look.LandedSize, model.Prefs.Agents.Count > 1 ? Agent : null, lead);
        panelPhysical = new RectD(layout.Panel.X * scale, layout.Panel.Y * scale, layout.Panel.Width * scale, layout.Panel.Height * scale);
        window.Place(panelPhysical);
        sprite.Layout(scale);
        window.Stage.Width = layout.Panel.Width;
        window.Stage.Height = layout.Panel.Height;
        start = layout.Start;
        landing = layout.Landing;
        // Taller than the sprite so Clawd can be caught (and calmed) at the top of a bounce too.
        var s = layout.SpriteRect;
        var bounceHeight = MotionPhases.LandingBounce.Heights.Max();
        spriteHitRect = new RectD(s.Left - 6, s.Top - bounceHeight - 4, s.Width + 12, s.Height + bounceHeight + 6);
        Canvas.SetLeft(spriteHit, spriteHitRect.X);
        Canvas.SetTop(spriteHit, spriteHitRect.Y);
        spriteHit.Width = spriteHitRect.Width;
        spriteHit.Height = spriteHitRect.Height;
        Geometry = layout;
        Monitor = monitor;
        return true;
    }

    void ShowBubble()
    {
        WantsBubble = true;
        desk.Refresh();
    }

    void HideBubble()
    {
        WantsBubble = false;
        desk.Refresh();
    }

    /// <summary>Called by the desk: this window carries the bubble, beside <paramref name="characters"/>.</summary>
    public void HangBubble(IReadOnlyList<AttentionLine> lines, int overflow, IReadOnlyList<(string Text, bool Good)> notices, RectD characters)
    {
        if (Geometry is not { } geometry) return;
        bubble.Show(lines, overflow, notices, geometry.MaxBubbleWidthBeside(characters), model.DisplayName, model.Strings);
        // New rows only mark themselves dirty; without this the bubble would report its old (empty) size.
        bubble.InvalidateMeasure();
        bubble.UpdateLayout();
        bubble.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var size = bubble.DesiredSize;
        var origin = geometry.BubbleOrigin(new SizeD(size.Width, size.Height), characters);
        Canvas.SetLeft(bubble, origin.X);
        Canvas.SetTop(bubble, origin.Y);
        bubble.Visibility = Visibility.Visible;
    }

    /// <summary>Called by the desk: the other character's window carries it, or nobody does.</summary>
    public void TakeDownBubble() => bubble.Visibility = Visibility.Hidden;

    // MARK: animation helpers

    void SetSprite(string frame, PointD position, SizeD size)
    {
        sequencer.Stop();
        sprite.Image.Source = images.Stage(frame);
        sprite.Set(position, size);
    }

    /// <summary>
    /// Clicks pass through everywhere except Clawd and the bubble: the window takes the mouse only while the pointer
    /// is over one of them. Polled every 50 ms while Clawd is out; nothing runs while it is in the taskbar.
    /// </summary>
    void StartHoverTracking()
    {
        hoverTimer.Start();
        EvaluateHover();
    }

    void EvaluateHover()
    {
        if (!IsOut || !Win32.GetCursorPos(out var cursor)) return;
        var local = new PointD((cursor.X - panelPhysical.X) / scale, (cursor.Y - panelPhysical.Y) / scale);
        var bubbleRect = bubble.IsVisible ? new RectD(Canvas.GetLeft(bubble), Canvas.GetTop(bubble), bubble.ActualWidth, bubble.ActualHeight) : default;
        var over = spriteHitRect.Contains(local) || (bubble.IsVisible && bubbleRect.Contains(local));
        window.ClickThrough = !over;
        if (over != hovering)
        {
            hovering = over;
            if (over) Settle();
        }
        // Look toward the pointer and wave while it is over Clawd; go back to resting when it leaves.
        var newGaze = over ? ClawdMood.GazeAt(local.X, landing.X) : (Gaze?)null;
        if (newGaze != gaze)
        {
            gaze = newGaze;
            Rest();
        }
    }

    /// <summary>Eases Clawd from wherever it is mid-bounce back to its resting spot; the bounce's completion runs, so the queue moves on.</summary>
    void Settle() => sprite.Settle(landing);

    void StopHoverTracking() => hoverTimer.Stop();

    void Play(AlertKind? kind)
    {
        if (kind is not { } k) return;
        sounds.Play(k, model.Prefs.SoundId, model.Prefs.Volume);
    }

    static SolidColorBrush Frozen(Color c)
    {
        var brush = new SolidColorBrush(c);
        brush.Freeze();
        return brush;
    }

    public void Dispose()
    {
        hoverTimer.Stop();
        CancelNoticeTimers();
        window.Close();
    }
}
