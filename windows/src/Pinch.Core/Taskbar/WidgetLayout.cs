namespace Pinch.Core;

/// <summary>The style the user picked for the taskbar widget (Windows spec §5.1): two usage rows, or one number.</summary>
public enum TaskbarStyle { Detailed, Compact }

/// <summary>What the widget actually shows: the picked style when it fits, else something smaller.</summary>
public enum WidgetForm { Detailed, Compact, ClawdOnly }

/// <summary>The widths the app measured for each form (text widths depend on the font, so the app measures them).</summary>
public readonly record struct WidgetWidths(double Detailed, double Compact, double ClawdOnly);

/// <summary>Sizes from the approved mockup (docs/superpowers/specs/mockups/2026-12-04-windows-taskbar.html, <c>.pw</c>), in DIPs.</summary>
public static class WidgetLayout
{
    public const double Padding = 9;
    public const double Gap = 9;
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
    /// Clawd's slot: the sprite plus room for the red count badge or the pixel "!" on its top right (the Mac
    /// adds 8 and 4.5 pt at 1.5 pt per art pixel; here art pixels are 2 DIPs).
    /// </summary>
    public static double ClawdSlotWidth(bool badge, bool bang) => ClawdSize.Width + (badge ? 11 : bang ? 6 : 0);

    /// <summary>The preferred style if it fits in <paramref name="freeWidth"/>, else compact, else Clawd alone (which always stays).</summary>
    public static WidgetForm Choose(TaskbarStyle preferred, double freeWidth, WidgetWidths widths)
    {
        if (preferred == TaskbarStyle.Detailed && widths.Detailed <= freeWidth) return WidgetForm.Detailed;
        if (widths.Compact <= freeWidth) return WidgetForm.Compact;
        return WidgetForm.ClawdOnly;
    }
}
