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
    /// <summary>
    /// Room for the bubble on each side of Clawd, within the screen (the Mac 1.0.3 value). A long name (Settings › Session
    /// name length) makes a bubble wider than the 442 DIPs there were before; such a row lost its end ("끝났어요!").
    /// </summary>
    public const double BubbleRoom = 800;
    /// <summary>Room for five rows plus "+N" (the Mac's value).</summary>
    public const double MaxBubbleHeight = 160;
    public const double BubbleGap = 10;
    const double EdgeMargin = 4;
    /// <summary>Codex, landed: as tall as Clawd, but square.</summary>
    public static readonly SizeD CodexLandedSize = new(40, 40);
    /// <summary>With both tools connected Codex lands this far right of Clawd, so they stand side by side.</summary>
    public const double CompanionOffset = 62;

    /// <summary>The landed character's size.</summary>
    public SizeD Size { get; init; } = LandedSize;

    public RectD SpriteRect => new(Landing.X - Size.Width / 2, Landing.Y - Size.Height, Size.Width, Size.Height);

    /// <summary>Both characters' spots, from Clawd's own geometry: what a shared bubble keeps clear of.</summary>
    public RectD PairRect => RectD.FromEdges(SpriteRect.Left, SpriteRect.Top, Landing.X + CompanionOffset + CodexLandedSize.Width / 2, SpriteRect.Bottom);

    public PointD ToScreen(PointD local) => new(local.X + Panel.X, local.Y + Panel.Y);

    /// <param name="screen">The monitor's bounds.</param>
    /// <param name="workArea">The monitor's work area (without the taskbar).</param>
    /// <param name="widgetClawd">The taskbar character's screen rectangle, when the widget is on this monitor.</param>
    /// <param name="size">The landed character's size (Clawd's when not given).</param>
    /// <param name="paired">Set while both tools are connected: which of the two this is.</param>
    /// <param name="lead">Paired: the first taskbar character's rectangle. The two land around one spot, wherever each starts.</param>
    public static TaskbarGeometry Compute(RectD screen, RectD workArea, RectD? widgetClawd, SizeD? size = null, Agent? paired = null, RectD? lead = null)
    {
        var own = size ?? LandedSize;
        var start = widgetClawd is { } w ? new PointD(w.MidX, w.Bottom) : new PointD(screen.Right - 200, workArea.Bottom + 34);
        var half = LandedSize.Width / 2 + EdgeMargin;
        var x = Math.Clamp(start.X - LandingLeft, screen.Left + half, screen.Right - half);
        if (paired is { } character)
        {
            x = Math.Min((lead?.MidX ?? start.X) - LandingLeft, screen.Right - EdgeMargin - CompanionOffset - CodexLandedSize.Width / 2);
            x = Math.Max(x, screen.Left + half) + (character == Agent.Codex ? CompanionOffset : 0);
        }
        var landing = new PointD(x, workArea.Bottom - LandingAbove);
        // Room for a bubble on either side of Clawd, and for the tallest one above its feet.
        var panel = RectD.FromEdges(
            Math.Max(screen.Left, Math.Min(landing.X - BubbleRoom, start.X - own.Width)),
            landing.Y - MaxBubbleHeight - 2 * EdgeMargin,
            Math.Min(screen.Right, Math.Max(start.X + 80, landing.X + BubbleRoom)),
            screen.Bottom);
        return new TaskbarGeometry(panel, new PointD(start.X - panel.X, start.Y - panel.Y), new PointD(landing.X - panel.X, landing.Y - panel.Y)) { Size = own };
    }

    /// <summary>
    /// The widest bubble that fits beside Clawd inside the panel, on whichever side has more room. The bubble cuts a name
    /// that would make it wider (<see cref="BubbleText.Fitted"/>).
    /// </summary>
    public double MaxBubbleWidth => MaxBubbleWidthBeside(SpriteRect);

    public double MaxBubbleWidthBeside(RectD characters) =>
        Math.Max(characters.Left - BubbleGap - EdgeMargin, Panel.Width - EdgeMargin - characters.Right - BubbleGap);

    /// <summary>
    /// Left of Clawd with its bottom at Clawd's feet, growing up; on the right when it only fits there (Clawd near the
    /// screen's left edge). A bubble wider than <see cref="MaxBubbleWidth"/> goes on the side with more room.
    /// </summary>
    public PointD BubbleOrigin(SizeD size, RectD? beside = null)
    {
        var sprite = beside ?? SpriteRect;
        var left = sprite.Left - BubbleGap - size.Width;
        var right = sprite.Right + BubbleGap;
        var fitsLeft = left >= EdgeMargin;
        var fitsRight = right + size.Width <= Panel.Width - EdgeMargin;
        var roomierLeft = sprite.Left >= Panel.Width - sprite.Right;
        var x = fitsLeft || (!fitsRight && roomierLeft) ? left : right;
        return new PointD(x, Math.Max(EdgeMargin, sprite.Bottom - size.Height));
    }
}
