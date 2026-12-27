namespace Pinch.Core;

/// <summary>The style the user picked for the taskbar widget (Windows spec §5.1): two usage rows, or one number.</summary>
/// <summary>Settings › Usage › Taskbar display. <see cref="TrayOnly"/> leaves the taskbar alone: the tray icon is the way in.</summary>
public enum TaskbarStyle { Detailed, Compact, TrayOnly }

/// <summary>What the widget actually shows: the picked style when it fits, else something smaller.</summary>
public enum WidgetForm { Detailed, Compact, ClawdOnly }

/// <summary>Where the taskbar is docked (Windows' ABE_* order).</summary>
public enum TaskbarEdge { Left = 0, Top = 1, Right = 2, Bottom = 3 }

/// <summary>How the widget is shown: inside the taskbar, as a floating window at the same spot, or not at all (the tray icon remains).</summary>
public enum WidgetPlacement { Attach, Float, TrayOnly }

/// <summary>When to walk the taskbar's UI Automation tree again (it costs cross-process calls into Explorer).</summary>
public static class TaskbarRecheck
{
    public static readonly TimeSpan Interval = TimeSpan.FromSeconds(30);

    /// <param name="lastSignature">The cheap Win32 view (taskbar, tray and child window rectangles) at the last walk, null before the first.</param>
    public static bool Due(string? lastSignature, string signature, TimeSpan sinceWalk) =>
        lastSignature != signature || sinceWalk >= Interval;
}

/// <summary>The widths the app measured for each form (text widths depend on the font, so the app measures them).</summary>
public readonly record struct WidgetWidths(double Detailed, double Compact, double ClawdOnly);

/// <summary>One character's measured widths: its slot, and its usage in both forms (none without numbers).</summary>
public readonly record struct WidgetCharacter(double Slot, double? Detailed, double? Compact);

/// <summary>Sizes from the approved mockup (docs/superpowers/specs/mockups/2026-12-04-windows-taskbar.html, <c>.pw</c>), in DIPs.</summary>
public static class WidgetLayout
{
    public const double Padding = 9;
    public const double Gap = 9;
    /// <summary>Between one character's usage and the next character.</summary>
    public const double PairGap = 14;
    /// <summary>How far the count badge reaches past Clawd.</summary>
    public const double BadgeRoom = 11;
    public static readonly SizeD ClawdSize = new(32, 20);
    public const double RowFontSize = 11.5;
    public const double RowLineHeight = 15;
    public const double RowGap = 3;
    public const double ColumnGap = 7;
    public const int Segments = 10;
    public static readonly SizeD SegmentSize = new(5, 9);
    public const double SegmentGap = 2;
    public const double CompactFontSize = 13;
    public const double MaxHeight = 40;

    public static double DetailedHeight => 2 * RowLineHeight + RowGap;
    public static double BarWidth => Segments * SegmentSize.Width + (Segments - 1) * SegmentGap;

    /// <summary>
    /// The taskbar Clawd's size in DIPs at a display scale: whole physical pixels per art pixel, so at 125% it is
    /// 3 px (2.4 DIP) per art pixel, a little bigger than at 100%.
    /// </summary>
    public static SizeD TaskbarSpriteSize(int artWidth, int artHeight, double dpiScale)
    {
        var pixel = SpritePixel.Physical(SpritePixel.Taskbar, dpiScale) / dpiScale;
        return new SizeD(artWidth * pixel, artHeight * pixel);
    }

    /// <summary>
    /// Clawd's slot: the sprite plus room for the red count badge or the pixel "!" on its top right (the Mac
    /// adds 8 and 4.5 pt at 1.5 pt per art pixel; here art pixels are 2 DIPs).
    /// </summary>
    public static double ClawdSlotWidth(bool badge, bool bang, double spriteWidth, double badgeRoom = BadgeRoom) => spriteWidth + (badge ? badgeRoom : bang ? 6 : 0);

    /// <summary>The whole widget in each form: every character shows its usage in the same one.</summary>
    public static WidgetWidths Widths(IReadOnlyList<WidgetCharacter> characters)
    {
        var alone = 2 * Padding + characters.Sum(c => c.Slot) + PairGap * Math.Max(0, characters.Count - 1);
        double With(Func<WidgetCharacter, double?> usage) => alone + characters.Sum(c => usage(c) is { } width ? Gap + width : 0);
        return new WidgetWidths(With(c => c.Detailed), With(c => c.Compact), alone);
    }

    /// <summary>The slot's height: the sprite, 2 DIPs under its feet and 2 above for the badge, within the taskbar.</summary>
    public static double SlotHeight(double spriteHeight) => Math.Min(MaxHeight, spriteHeight + 4);

    /// <summary>Inside a bottom taskbar; floating under a top one (Windows 10); a side taskbar gets the tray icon only.</summary>
    public static WidgetPlacement Placement(TaskbarEdge edge) => edge switch
    {
        TaskbarEdge.Bottom => WidgetPlacement.Attach,
        TaskbarEdge.Top => WidgetPlacement.Float,
        _ => WidgetPlacement.TrayOnly,
    };

    /// <summary>As <see cref="Placement(TaskbarEdge)"/>, except that the "tray icon only" style never puts a widget in the taskbar.</summary>
    public static WidgetPlacement Placement(TaskbarEdge edge, TaskbarStyle style) =>
        style == TaskbarStyle.TrayOnly ? WidgetPlacement.TrayOnly : Placement(edge);

    /// <summary>The preferred style if it fits in <paramref name="freeWidth"/>, else compact, else Clawd alone (which always stays).</summary>
    public static WidgetForm Choose(TaskbarStyle preferred, double freeWidth, WidgetWidths widths)
    {
        if (preferred == TaskbarStyle.Detailed && widths.Detailed <= freeWidth) return WidgetForm.Detailed;
        if (widths.Compact <= freeWidth) return WidgetForm.Compact;
        return WidgetForm.ClawdOnly;
    }
}
