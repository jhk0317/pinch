namespace Pinch.Core;

/// <summary>A cubic Bézier easing (CSS/Core Animation control points).</summary>
public readonly record struct CubicBezier(double X1, double Y1, double X2, double Y2);

/// <summary>
/// One animation phase for the landed sprite: positions are its bottom centre (panel-local, y down), scales
/// are absolute (1 = landed size, 64×40). <see cref="Timing"/> has one easing per segment between key times.
/// </summary>
public sealed record MotionPhase(double Duration, double[] KeyTimes, PointD[] Positions, SizeD[] Scales, CubicBezier[] Timing)
{
    public PointD FinalPosition => Positions[^1];
    public SizeD FinalScale => Scales.Length > 0 ? Scales[^1] : new SizeD(1, 1);
}

/// <summary>
/// The Windows counterpart of the Mac's MotionScript.swift: the same timings, squash and stretch, with the
/// direction reversed (Windows spec §5.2). The leap rises out of the taskbar past the landing spot and drops
/// onto it; the way back hops up and drops into the taskbar; bounces go up.
/// </summary>
public static class MotionPhases
{
    /// <summary>The taskbar sprite is 32×20 DIPs, half the landed size.</summary>
    public const double MenuScale = 0.5;
    public const double CrouchDuration = 0.15;
    public const double LeapDuration = 0.56;
    public const double SettleDuration = 0.3;
    public const double FadeDuration = 0.25;
    /// <summary>The leap's peak is this far above the landing spot, the way back's this far.</summary>
    public const double LeapRise = 24;
    public const double LeapBackRise = 16;

    public static readonly (double[] Heights, double Duration) LandingBounce = ([32, 32, 32, 32], 1.9);
    public static readonly (double[] Heights, double Duration) HopBounce = ([26, 26, 26], 1.35);
    public static readonly (double[] Heights, double Duration) ReducedHop = ([12], 0.35);

    /// <summary>The mockup's easing (0.2, 0.7, 0.4, 1) and its counterpart (0.6, 0, 0.8, 0.3).</summary>
    public static readonly CubicBezier EaseOut = new(0.2, 0.7, 0.4, 1);
    public static readonly CubicBezier EaseIn = new(0.6, 0, 0.8, 0.3);
    /// <summary>Core Animation's standard ease-out (0, 0, 0.58, 1).</summary>
    public static readonly CubicBezier StandardEaseOut = new(0, 0, 0.58, 1);

    static SizeD Scaled(double s, double sx = 1, double sy = 1) => new(s * sx, s * sy);

    /// <summary>The taskbar Clawd's size relative to the landed one (0.5 at 100%; a little more at 125%).</summary>
    public static double StartScale(double taskbarSpriteWidth) => StartScale(taskbarSpriteWidth, TaskbarGeometry.LandedSize.Width);

    /// <summary>As <see cref="StartScale(double)"/>, for a character drawn <paramref name="landedWidth"/> wide on screen.</summary>
    public static double StartScale(double taskbarSpriteWidth, double landedWidth) => taskbarSpriteWidth / landedWidth;

    /// <param name="startScale">The taskbar Clawd's size relative to the landed one (<see cref="StartScale"/>).</param>
    public static MotionPhase Crouch(PointD at, double startScale = MenuScale) => new(
        CrouchDuration, [0, 1], [at, at], [Scaled(startScale), Scaled(startScale, 1.25, 0.68)], [StandardEaseOut]);

    public static MotionPhase Leap(PointD start, PointD landing, double startScale = MenuScale)
    {
        var peak = new PointD(start.X + (landing.X - start.X) * 0.35, landing.Y - LeapRise);
        return new MotionPhase(LeapDuration, [0, 0.55, 1], [start, peak, landing],
            [Scaled(startScale, 1.25, 0.68), Scaled(startScale * 1.5, 0.9, 1.15), Scaled(1, 1.22, 0.78)], [EaseOut, EaseIn]);
    }

    public static MotionPhase LeapBack(PointD landing, PointD start, double startScale = MenuScale)
    {
        var peak = new PointD(landing.X + (start.X - landing.X) * 0.45, landing.Y - LeapBackRise);
        return new MotionPhase(LeapDuration, [0, 0.4, 1], [landing, peak, start],
            [Scaled(1, 1.22, 0.78), Scaled(startScale * 1.5, 0.9, 1.12), Scaled(startScale)], [EaseOut, EaseIn]);
    }

    /// <summary>Dock-style bounce in place: squash on each landing, stretch at each peak.</summary>
    public static MotionPhase Bounce(PointD at, double[] heights, double duration)
    {
        var times = new List<double>();
        var positions = new List<PointD>();
        var scales = new List<SizeD>();
        var timing = new List<CubicBezier>();
        var n = (double)heights.Length;
        for (var i = 0; i < heights.Length; i++)
        {
            times.Add(i / n);
            positions.Add(at);
            scales.Add(Scaled(1, 1.18, 0.8));
            times.Add((i + 0.5) / n);
            positions.Add(new PointD(at.X, at.Y - heights[i]));
            scales.Add(Scaled(1, 0.95, 1.07));
            timing.Add(EaseOut);
            timing.Add(EaseIn);
        }
        times.Add(1);
        positions.Add(at);
        scales.Add(Scaled(1));
        return new MotionPhase(duration, [.. times], [.. positions], [.. scales], [.. timing]);
    }
}
