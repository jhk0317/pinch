namespace Pinch.Core;

/// <summary>Frame timings from the approved mockup (Mac spec §5.9). Port of <c>ClawdMotions</c> in ClawdMotions.swift.</summary>
public static class ClawdMotions
{
    static FrameMotion Motion(bool loops, params (string Frame, double Duration)[] steps) =>
        new(steps.Select(s => new MotionStep(s.Frame, s.Duration)).ToList(), loops);

    /// <summary>Taskbar, nothing working: the mockup's blinking and glancing, spread out because it is always on.</summary>
    public static readonly FrameMotion MenuIdle = Motion(true,
        ("idle", 4.0), ("blink", 0.14), ("idle", 5.0), ("lookLeft", 0.7), ("idle", 0.3), ("lookRight", 0.7),
        ("idle", 4.5), ("blink", 0.12), ("idle", 0.16), ("blink", 0.12));

    /// <summary>Taskbar, a session working.</summary>
    public static readonly FrameMotion Typing = Motion(true, ("typeA", 0.15), ("typeB", 0.15));

    /// <summary>On screen, resting after finished sessions.</summary>
    public static readonly FrameMotion ScreenIdle = Motion(true,
        ("idle", 1.4), ("blink", 0.14), ("idle", 0.9), ("lookLeft", 0.7), ("idle", 0.3), ("lookRight", 0.7),
        ("idle", 0.9), ("blink", 0.12), ("idle", 0.16), ("blink", 0.12), ("idle", 1.2));

    /// <summary>Arms up on every rise of a bounce, down on every fall, then a happy face.</summary>
    public static FrameMotion Cheer(int bounces, double duration)
    {
        var n = Math.Max(1, bounces);
        var half = duration / (n * 2);
        var steps = Enumerable.Range(0, n).SelectMany(_ => new[] { new MotionStep("cheerUp", half), new MotionStep("cheerDown", half) });
        return new FrameMotion([.. steps, new MotionStep("happy", 0.9)], false);
    }

    /// <summary>"?" bobbing over the head while the feet tap, with a glance every few taps.</summary>
    public static readonly FrameMotion Wait = new(
        [.. Enumerable.Range(0, 3).SelectMany(_ => new[] { "waitA", "waitB", "waitC", "waitD" }.Select(f => new MotionStep(f, 0.22))),
         new MotionStep("waitLook", 0.7)],
        true);

    public static FrameMotion Wave(Gaze gaze)
    {
        var side = gaze == Gaze.Left ? "Left" : "Right";
        return Motion(true, ($"wave{side}B", 0.26), ($"wave{side}A", 0.26));
    }

    /// <summary>Eyes closed for the bow, then a happy face.</summary>
    public static readonly FrameMotion Bow = Motion(false, ("blink", 1.1), ("happy", 0.5));

    public static readonly FrameMotion Doze = Motion(true, ("dozeA", 0.6), ("dozeB", 0.6));

    /// <summary>Woken by the next bounce.</summary>
    public static readonly FrameMotion Startled = Motion(false, ("startled", 0.36));

    public static readonly FrameMotion Dance = Motion(false,
        ("danceB", 0.33), ("danceA", 0.33), ("danceB", 0.33), ("danceA", 0.33), ("danceB", 0.33),
        ("danceHeart1", 0.33), ("danceHeart2", 0.33), ("danceHeart3", 0.33), ("danceEnd", 0.9));

    public static FrameMotion Resting(RestingMood mood) => mood switch
    {
        RestingMood.Waiting => Wait,
        RestingMood.Dozing => Doze,
        _ => ScreenIdle,
    };
}
