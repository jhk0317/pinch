namespace Pinch.Core;

public sealed record MotionStep(string Frame, double Duration);

/// <summary>
/// A timed run of skin frames. The app plays it with one-shot timers, so the cost is one wake-up per
/// frame change. Port of <c>FrameMotion</c> in ClawdMotions.swift.
/// </summary>
public sealed record FrameMotion(IReadOnlyList<MotionStep> Steps, bool Loops)
{
    public double Duration => Steps.Sum(s => s.Duration);

    /// <summary>The frame showing <paramref name="elapsed"/> seconds in; a loop wraps, a one-shot holds its last frame.</summary>
    public string FrameAt(double elapsed)
    {
        if (Steps.Count == 0) return "idle";
        // C#'s % on doubles truncates like Swift's truncatingRemainder.
        var t = Loops && Duration > 0 ? elapsed % Duration : elapsed;
        foreach (var step in Steps)
        {
            if (t < step.Duration) return step.Frame;
            t -= step.Duration;
        }
        return Steps[^1].Frame;
    }

    /// <summary>
    /// The same motion in a hat, if the skin has the hat version of every frame; otherwise unchanged, so a
    /// hat never pops on and off within one motion.
    /// </summary>
    public FrameMotion Wearing(Hat? hat, Func<string, bool> available)
    {
        if (hat is not { } h) return this;
        var suffix = h == Hat.Santa ? "santa" : "nightcap";
        var named = Steps.Select(s => new MotionStep($"{s.Frame}@{suffix}", s.Duration)).ToList();
        return named.All(s => available(s.Frame)) ? new FrameMotion(named, Loops) : this;
    }
}
