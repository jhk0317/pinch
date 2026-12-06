namespace Pinch.Core;

/// <summary>
/// The mark at the left of a session's row in the menu (Mac spec §5.5, 2026-12-07; port of SessionMarker.swift).
/// Drawn, never a font glyph or emoji: glyphs of different widths put the names out of line.
/// </summary>
public enum SessionMarker
{
    /// <summary>Finished or waiting for approval: one Clawd-orange dot. The same sessions as the badge.</summary>
    WaitingOnYou,
    /// <summary>Three dots that hop in turn while the menu is open (<see cref="TypingDots"/>).</summary>
    Working,
    /// <summary>Idle, background wait, looping: nothing; the grey text on the right says the state.</summary>
    None,
}

public static class SessionMarkers
{
    public static SessionMarker For(SessionState state) => state switch
    {
        SessionState.Done or SessionState.Waiting => SessionMarker.WaitingOnYou,
        SessionState.Working => SessionMarker.Working,
        _ => SessionMarker.None,
    };
}

/// <summary>
/// Where the three "working" dots are at a moment: each hops <see cref="Height"/> points in turn, like a typing
/// indicator (the user picked mockup A, "통통 튀기").
/// </summary>
public static class TypingDots
{
    public const double Period = 1.2;
    /// <summary>How long each dot waits after the one on its left.</summary>
    public const double Stagger = 0.15;
    /// <summary>The hop takes this share of a dot's cycle; it rests for the rest.</summary>
    public const double HopShare = 0.55;
    public const double Height = 3.0;

    /// <summary>Lifts in points (device-independent pixels here), left dot first. Any time works, even a negative one. With reduced motion the dots stay level.</summary>
    public static IReadOnlyList<double> Lifts(double time, bool reduceMotion = false)
    {
        var lifts = new double[3];
        if (reduceMotion) return lifts;
        for (var index = 0; index < 3; index++)
        {
            var shifted = time - index * Stagger;
            var wrapped = shifted - Math.Floor(shifted / Period) * Period;
            var phase = Math.Clamp(wrapped / Period, 0, 1);
            lifts[index] = phase < HopShare ? Height * Math.Sin(Math.PI * phase / HopShare) : 0;
        }
        return lifts;
    }
}
