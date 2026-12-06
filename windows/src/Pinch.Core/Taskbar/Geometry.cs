namespace Pinch.Core;

/// <summary>A point in DIPs, y growing down (Windows screen coordinates).</summary>
public readonly record struct PointD(double X, double Y);

public readonly record struct SizeD(double Width, double Height);

/// <summary>A rectangle in DIPs, y growing down. <c>Pinch.Core</c> builds on macOS too, so it has its own types instead of WPF's.</summary>
public readonly record struct RectD(double X, double Y, double Width, double Height)
{
    public double Left => X;
    public double Top => Y;
    public double Right => X + Width;
    public double Bottom => Y + Height;
    public double MidX => X + Width / 2;
    public double MidY => Y + Height / 2;
    public bool Contains(PointD p) => p.X >= Left && p.X <= Right && p.Y >= Top && p.Y <= Bottom;

    public static RectD FromEdges(double left, double top, double right, double bottom) => new(left, top, right - left, bottom - top);
}
