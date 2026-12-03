namespace Pinch.Core;

/// <summary>What Clawd does between bounces while it is out (Mac spec §5.9).</summary>
public enum RestingMood
{
    /// <summary>Finished sessions: blinks and looks around.</summary>
    Content,
    /// <summary>A session waits for approval: "?" over the head, tapping its feet.</summary>
    Waiting,
    /// <summary>Nobody has checked for a while: sits and dozes until the next bounce.</summary>
    Dozing,
}

/// <summary>How Clawd leaves for the taskbar.</summary>
public enum Farewell { Leap, Bow, Dance }

public enum Hat { Nightcap, Santa }

public enum Gaze { Left, Right }

/// <summary>The pure rules behind Clawd's moods (Mac spec §5.9). Port of <c>ClawdMood.swift</c>.</summary>
public static class ClawdMood
{
    /// <summary>How long the newest alert goes unchecked before Clawd dozes off, in seconds.</summary>
    public const double DozeAfter = 600;

    public static RestingMood Resting(IReadOnlyList<AttentionLine> lines, DateTimeOffset now)
    {
        if (lines.Count == 0) return RestingMood.Content;
        if ((now - lines.Max(l => l.RaisedAt)).TotalSeconds >= DozeAfter) return RestingMood.Dozing;
        return lines.Any(l => l.Kind == AlertKind.Waiting) ? RestingMood.Waiting : RestingMood.Content;
    }

    public static Farewell FarewellFor(ReturnReason reason, bool clicked, bool anyoneWorking)
    {
        if (reason != ReturnReason.Acknowledged) return Farewell.Leap;
        if (!anyoneWorking) return Farewell.Dance;
        return clicked ? Farewell.Bow : Farewell.Leap;
    }

    /// <summary>A Santa hat all December; a nightcap from 23:00 to 04:59 the rest of the year (local time).</summary>
    public static Hat? HatAt(DateTimeOffset date, TimeSpan utcOffset)
    {
        var local = date.ToOffset(utcOffset);
        if (local.Month == 12) return Hat.Santa;
        return local.Hour >= 23 || local.Hour < 5 ? Hat.Nightcap : null;
    }

    public static Hat? HatAt(DateTimeOffset date, TimeZoneInfo zone) => HatAt(date, zone.GetUtcOffset(date));

    public static Gaze GazeAt(double pointerX, double spriteMidX) => pointerX < spriteMidX ? Gaze.Left : Gaze.Right;

    /// <summary>
    /// Brings something new to notice: a jump, a hop, or a sound. A bow or a dance in progress gives way to it.
    /// Bubble refreshes, reminders and returns wait their turn.
    /// </summary>
    public static bool IsNewAlertCommand(PresentationCommand command) => command switch
    {
        PresentationCommand.JumpOut or PresentationCommand.SoundCue or PresentationCommand.Notice => true,
        PresentationCommand.Update u => u.Hop || u.Sound is not null,
        _ => false,
    };
}
