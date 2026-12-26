using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Pinch.Core;

namespace Pinch.App.Taskbar;

/// <summary>The text the widget shows for usage, already in the user's words; <paramref name="Compact"/> is one figure, or two for "Both".</summary>
public sealed record WidgetUsageText(string SessionLabel, string WeeklyLabel, Func<TaskbarRow, string> Reset,
    IReadOnlyList<(string Text, UsagePaceStatus Pace)> Compact);

/// <summary>
/// What sits in the taskbar (Windows spec §5.1, mockup <c>.pw</c>): Clawd with its badge or pixel "!", then the
/// usage as two rows ("detailed") or one number ("compact"). Built in code; sizes from <see cref="WidgetLayout"/>.
/// </summary>
public sealed class WidgetView : Border
{
    static readonly FontFamily Font = new("Segoe UI Variable Text, Segoe UI");
    static readonly SolidColorBrush BadgeRed = Frozen(Color.FromRgb(0xFF, 0x3B, 0x30));
    static readonly SolidColorBrush BangRed = Frozen(Color.FromRgb(0xE5, 0x48, 0x4D));
    /// <summary>The worried "!" in art pixels, top to bottom (the Mac's <c>bang</c>).</summary>
    static readonly string[] Bang = ["X", "X", "X", ".", "X"];
    const double SlotHeight = 24;
    /// <summary>Alpha 1: invisible, but a layered window only takes clicks where a pixel isn't fully clear.</summary>
    static readonly SolidColorBrush ClickableClear = Frozen(Color.FromArgb(1, 0, 0, 0));

    readonly Grid slot = new() { Height = SlotHeight, VerticalAlignment = VerticalAlignment.Center };
    readonly Image sprite = new() { Stretch = Stretch.Fill, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom };
    readonly Canvas marks = new();
    readonly ContentControl usageHost = new() { Margin = new Thickness(WidgetLayout.Gap, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Focusable = false };
    readonly TranslateTransform shakeOffset = new();
    TaskbarTheme theme = new(false);
    bool hovering;
    SizeD spriteSize = WidgetLayout.ClawdSize;
    int slotBadge;
    bool slotBang;

    public event Action? Clicked;

    /// <summary>Clawd's slot, for where the overlay starts its leap.</summary>
    public FrameworkElement ClawdSlot => slot;

    public WidgetView()
    {
        UseLayoutRounding = true;
        SnapsToDevicePixels = true;
        Padding = new Thickness(WidgetLayout.Padding, 0, WidgetLayout.Padding, 0);
        CornerRadius = new CornerRadius(5);
        Background = ClickableClear;
        RenderOptions.SetBitmapScalingMode(sprite, BitmapScalingMode.NearestNeighbor);
        sprite.RenderTransform = shakeOffset;
        sprite.Margin = new Thickness(0, 0, 0, 2);
        slot.Children.Add(sprite);
        slot.Children.Add(marks);
        var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        row.Children.Add(slot);
        row.Children.Add(usageHost);
        Child = row;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
        MouseEnter += (_, _) => { hovering = true; Background = theme.Hover; };
        MouseLeave += (_, _) => { hovering = false; Background = ClickableClear; };
        MouseLeftButtonUp += (_, e) => { e.Handled = true; Clicked?.Invoke(); };
        MouseRightButtonUp += (_, e) => { e.Handled = true; Clicked?.Invoke(); };
        AutomationProperties.SetName(this, "Pinch");
    }

    double Scale => VisualTreeHelper.GetDpi(this).DpiScaleX;

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        SizeSprite();
    }

    public void SetTheme(TaskbarTheme value)
    {
        theme = value;
        if (hovering) Background = theme.Hover;
    }

    public void SetSprite(BitmapSource frame)
    {
        if (ReferenceEquals(sprite.Source, frame)) return;
        sprite.Source = frame;
        SizeSprite();
    }

    /// <summary>Clawd's width in the taskbar in DIPs (whole physical pixels per art pixel, so it varies a little with the display scale).</summary>
    public double SpriteWidth => spriteSize.Width;

    /// <summary>A whole number of physical pixels per art pixel, so Clawd stays crisp at every display scale; the slot grows with it.</summary>
    void SizeSprite()
    {
        if (sprite.Source is not BitmapSource source) return;
        spriteSize = WidgetLayout.TaskbarSpriteSize(source.PixelWidth, source.PixelHeight, Scale);
        sprite.Width = spriteSize.Width;
        sprite.Height = spriteSize.Height;
        slot.Height = WidgetLayout.SlotHeight(spriteSize.Height);
        slot.Width = WidgetLayout.ClawdSlotWidth(slotBadge > 0, slotBang, spriteSize.Width);
    }

    /// <summary>The slot keeps its width while Clawd is out (Mac: the menu-bar spot is left empty).</summary>
    public void SetSlot(int badge, bool broken, bool spriteHidden)
    {
        sprite.Visibility = spriteHidden ? Visibility.Hidden : Visibility.Visible;
        var showBang = badge == 0 && broken;
        slotBadge = badge;
        slotBang = showBang;
        slot.Width = WidgetLayout.ClawdSlotWidth(badge > 0, showBang, spriteSize.Width);
        marks.Children.Clear();
        if (badge > 0)
        {
            const double diameter = 16;
            var text = badge > 9 ? "9+" : badge.ToString(System.Globalization.CultureInfo.InvariantCulture);
            var circle = new Grid { Width = diameter, Height = diameter };
            circle.Children.Add(new Ellipse { Fill = BadgeRed });
            circle.Children.Add(new TextBlock
            {
                Text = text, Foreground = Brushes.White, FontFamily = Font, FontWeight = FontWeights.Bold, FontSize = text.Length > 1 ? 9.5 : 11,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            });
            Canvas.SetLeft(circle, slot.Width - diameter);
            Canvas.SetTop(circle, 0);
            marks.Children.Add(circle);
        }
        else if (showBang)
        {
            const double unit = 2;
            for (var i = 0; i < Bang.Length; i++)
            {
                if (Bang[i] != "X") continue;
                var dot = new Rectangle { Width = unit, Height = unit, Fill = BangRed };
                Canvas.SetLeft(dot, slot.Width - 2 * unit);
                Canvas.SetTop(dot, 2 + i * unit);
                marks.Children.Add(dot);
            }
        }
    }

    /// <summary>A short shiver when the hooks first break, so the change is noticed (the Mac's values, scaled to 2-DIP art pixels).</summary>
    public void Shake()
    {
        var animation = new DoubleAnimationUsingKeyFrames { Duration = TimeSpan.FromSeconds(0.9) };
        double[] values = [0, 2.7, -2.7, 2.7, -2.7, 2, -2, 1.3, 0];
        for (var i = 0; i < values.Length; i++)
            animation.KeyFrames.Add(new LinearDoubleKeyFrame(values[i], KeyTime.FromPercent(i / (double)(values.Length - 1))));
        shakeOffset.BeginAnimation(TranslateTransform.XProperty, animation);
    }

    /// <summary>Shows the usage in the form that fits, or nothing (Clawd alone).</summary>
    public void SetUsage(UIElement? content) => usageHost.Content = content;

    /// <summary>The widths of the three forms for this content (the app measures; text widths depend on the font).</summary>
    public WidgetWidths Measure(UIElement detailed, UIElement compact)
    {
        double Width(UIElement e)
        {
            e.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            return Math.Ceiling(e.DesiredSize.Width);
        }
        var clawdOnly = 2 * WidgetLayout.Padding + slot.Width;
        return new WidgetWidths(clawdOnly + WidgetLayout.Gap + Width(detailed), clawdOnly + WidgetLayout.Gap + Width(compact), clawdOnly);
    }

    /// <summary>Two rows: <c>5h ▮▮▮▮▯▯▯▯▯▯ 42% · 1h 20m</c>.</summary>
    public UIElement Detailed(TaskbarUsage usage, WidgetUsageText text)
    {
        var grid = new Grid();
        foreach (var _ in new[] { 0, 1, 2 }) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        for (var i = 0; i < usage.Rows.Count; i++)
        {
            var row = usage.Rows[i];
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(WidgetLayout.RowLineHeight) });
            if (i < usage.Rows.Count - 1) grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(WidgetLayout.RowGap) });
            var gridRow = i * 2;
            var pace = theme.Pace(row.Pace);
            var label = Text(row.Kind == UsageWindowKind.Session ? text.SessionLabel : text.WeeklyLabel, theme.Label, WidgetLayout.RowFontSize);
            var bar = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(WidgetLayout.ColumnGap, 0, WidgetLayout.ColumnGap, 0) };
            for (var s = 0; s < WidgetLayout.Segments; s++)
                bar.Children.Add(new Rectangle
                {
                    Width = WidgetLayout.SegmentSize.Width, Height = WidgetLayout.SegmentSize.Height, RadiusX = 1, RadiusY = 1,
                    Fill = s < row.LitSegments ? pace : theme.Unlit, Margin = new Thickness(s == 0 ? 0 : WidgetLayout.SegmentGap, 0, 0, 0),
                });
            var value = Text("", theme.Text, WidgetLayout.RowFontSize);
            value.Inlines.Add(new System.Windows.Documents.Run(row.Percent + "%") { Foreground = pace, FontWeight = FontWeights.SemiBold });
            value.Inlines.Add(new System.Windows.Documents.Run(" · " + text.Reset(row)) { Foreground = theme.Reset });
            foreach (var (element, column) in new (UIElement, int)[] { (label, 0), (bar, 1), (value, 2) })
            {
                Grid.SetRow(element, gridRow);
                Grid.SetColumn(element, column);
                grid.Children.Add(element);
            }
        }
        return grid;
    }

    /// <summary>
    /// The figures picked in Settings › Usage › Usage shown: <c>42%</c>, <c>주 85%</c>, or both as <c>45% · 주 85%</c>, each in
    /// its pace's color and the dot in the label color (Mac 1.0.4).
    /// </summary>
    public UIElement Compact(TaskbarUsage usage, WidgetUsageText text)
    {
        var block = Text("", theme.Text, WidgetLayout.CompactFontSize);
        block.FontWeight = FontWeights.SemiBold;
        for (var i = 0; i < text.Compact.Count; i++)
        {
            if (i > 0) block.Inlines.Add(new System.Windows.Documents.Run(" · ") { Foreground = theme.Label });
            block.Inlines.Add(new System.Windows.Documents.Run(text.Compact[i].Text) { Foreground = theme.Pace(text.Compact[i].Pace) });
        }
        return block;
    }

    static TextBlock Text(string text, Brush brush, double size)
    {
        var block = new TextBlock { Text = text, Foreground = brush, FontFamily = Font, FontSize = size, VerticalAlignment = VerticalAlignment.Center };
        System.Windows.Documents.Typography.SetNumeralAlignment(block, FontNumeralAlignment.Tabular);
        return block;
    }

    static SolidColorBrush Frozen(Color c)
    {
        var brush = new SolidColorBrush(c);
        brush.Freeze();
        return brush;
    }
}
