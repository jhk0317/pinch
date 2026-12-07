namespace Pinch.Core;

/// <summary>
/// Where the overlay window, the taskbar start point, the landing spot and the bubble go (Windows spec §5.2:
/// the Mac's layout with the direction reversed — Clawd pops up out of the taskbar and lands just above it).
/// DIPs, y growing down. <see cref="Panel"/> is in screen coordinates; <see cref="Start"/>,
/// <see cref="Landing"/> and <see cref="SpriteRect"/> are panel-local. Start and landing are the sprite's
/// bottom centre (where Clawd stands).
/// </summary>
public sealed record TaskbarGeometry(RectD Panel, PointD Start, PointD Landing)
{
    /// <summary>Landed sprite: 16×10 art pixels at 4 DIPs each.</summary>
    public static readonly SizeD LandedSize = new(64, 40);
    /// <summary>The landing spot is this far left of the taskbar Clawd.</summary>
    public const double LandingLeft = 40;
    /// <summary>Clawd's feet sit this far above the taskbar (the work area's bottom).</summary>
    public const double LandingAbove = 24;
    /// <summary>Widest bubble row; longer rows end in "…".</summary>
    public const double BubbleRowMaxWidth = 420;
    /// <summary>The widest bubble: the widest row plus the bubble's side padding (11 + 11).</summary>
    public const double MaxBubbleWidth = BubbleRowMaxWidth + 22;
    /// <summary>Room for five rows plus "+N" (the Mac's value).</summary>
    public const double MaxBubbleHeight = 160;
    public const double BubbleGap = 10;
    const double EdgeMargin = 4;

    public RectD SpriteRect => new(Landing.X - LandedSize.Width / 2, Landing.Y - LandedSize.Height, LandedSize.Width, LandedSize.Height);

    public PointD ToScreen(PointD local) => new(local.X + Panel.X, local.Y + Panel.Y);

    /// <param name="screen">The monitor's bounds.</param>
    /// <param name="workArea">The monitor's work area (without the taskbar).</param>
    /// <param name="widgetClawd">The taskbar Clawd's screen rectangle, when the widget is on this monitor.</param>
    public static TaskbarGeometry Compute(RectD screen, RectD workArea, RectD? widgetClawd)
    {
        var start = widgetClawd is { } w ? new PointD(w.MidX, w.Bottom) : new PointD(screen.Right - 200, workArea.Bottom + 34);
        var half = LandedSize.Width / 2 + EdgeMargin;
        var landing = new PointD(Math.Clamp(start.X - LandingLeft, screen.Left + half, screen.Right - half), workArea.Bottom - LandingAbove);
        // Room for the widest bubble on either side of Clawd, and for the tallest one above its feet.
        var side = LandedSize.Width / 2 + BubbleGap + MaxBubbleWidth + EdgeMargin;
        var panel = RectD.FromEdges(
            Math.Max(screen.Left, landing.X - side),
            landing.Y - MaxBubbleHeight - 2 * EdgeMargin,
            Math.Min(screen.Right, Math.Max(start.X + 80, landing.X + side)),
            screen.Bottom);
        return new TaskbarGeometry(panel, new PointD(start.X - panel.X, start.Y - panel.Y), new PointD(landing.X - panel.X, landing.Y - panel.Y));
    }

    /// <summary>Left of Clawd with its bottom at Clawd's feet, growing up; on the right when the left side is too narrow.</summary>
    public PointD BubbleOrigin(SizeD size)
    {
        var sprite = SpriteRect;
        var x = sprite.Left - BubbleGap - size.Width;
        if (x < EdgeMargin) x = sprite.Right + BubbleGap;
        return new PointD(x, Math.Max(EdgeMargin, sprite.Bottom - size.Height));
    }
}
