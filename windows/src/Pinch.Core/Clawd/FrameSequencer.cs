namespace Pinch.Core;

/// <summary>
/// Plays a <see cref="FrameMotion"/> through two host hooks: <c>show</c> puts a frame up, and <c>wait</c>
/// calls back once after a delay and returns a way to cancel that. One wake-up per frame change, nothing in
/// between. A one-shot motion holds its last frame and then runs its completion.
/// While dark (screens off) nothing waits: a loop shows its first frame and stays there, and a one-shot
/// jumps to its last frame and completes at once, so whatever waits for a bow or a dance is never left
/// stranded. Port of FrameSequencer.swift; single-threaded (the UI thread).
/// </summary>
public sealed class FrameSequencer(Action<string> show, Func<double, Action, Action> wait)
{
    FrameMotion? motion;
    int index;
    Action? cancel;
    Action? completion;
    bool isDark;

    public FrameMotion? Motion => motion;
    public bool IsPlaying => motion is not null;

    /// <summary>Going dark finishes whatever is playing; nothing runs until it is light again.</summary>
    public bool IsDark
    {
        get => isDark;
        set
        {
            var was = isDark;
            isDark = value;
            if (value && !was) Finish();
        }
    }

    public void Play(FrameMotion played, Action? then = null)
    {
        Stop();
        if (played.Steps.Count == 0)
        {
            then?.Invoke();
            return;
        }
        if (isDark)
        {
            show(played.Loops ? played.Steps[0].Frame : played.Steps[^1].Frame);
            if (!played.Loops) then?.Invoke();
            return;
        }
        motion = played;
        completion = then;
        index = 0;
        show(played.Steps[0].Frame);
        Schedule();
    }

    /// <summary>Stops without running the completion; the current frame stays.</summary>
    public void Stop()
    {
        cancel?.Invoke();
        cancel = null;
        motion = null;
        completion = null;
    }

    /// <summary>Ends the motion now: a one-shot jumps to its last frame and runs its completion; a loop stops where it is.</summary>
    public void Finish()
    {
        if (motion is not { } m) return;
        var done = completion;
        Stop();
        if (m.Loops) return;
        show(m.Steps[^1].Frame);
        done?.Invoke();
    }

    /// <summary>Shows one frame and stops any motion.</summary>
    public void Hold(string frame)
    {
        Stop();
        show(frame);
    }

    void Schedule()
    {
        if (motion is not { } m || index < 0 || index >= m.Steps.Count) return;
        var scheduledFor = m;
        cancel = wait(m.Steps[index].Duration, () =>
        {
            if (ReferenceEquals(motion, scheduledFor)) Advance();
        });
    }

    void Advance()
    {
        if (motion is not { } m) return;
        cancel = null;
        index++;
        if (index >= m.Steps.Count)
        {
            if (!m.Loops)
            {
                var done = completion;
                motion = null;
                completion = null;
                done?.Invoke();
                return;
            }
            index = 0;
        }
        show(m.Steps[index].Frame);
        Schedule();
    }
}
