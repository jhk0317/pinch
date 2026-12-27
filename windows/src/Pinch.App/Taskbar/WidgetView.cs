using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using Pinch.Core;

namespace Pinch.App.Taskbar;

/// <summary>The text the widget shows for usage, already in the user's words; <paramref name="Compact"/> is one figure, or two for "Both".</summary>
public sealed record WidgetUsageText(string SessionLabel, string WeeklyLabel, Func<TaskbarRow, string> Reset,
    IReadOnlyList<(string Text, UsagePaceStatus Pace)> Compact);

/// <summary>
/// What sits in the taskbar (Windows spec §5.1, mockup <c>.pw</c>): each character with its badge or pixel "!", then its
/// tool's usage as two rows ("detailed") or one number ("compact"). Built in code; sizes from <see cref="WidgetLayout"/>.
/// </summary>
public sealed class WidgetView : Border
{
    internal static readonly FontFamily Font = new("Segoe UI Variable Text, Segoe UI");
    /// <summary>Alpha 1: invisible, but a layered window only takes clicks where a pixel isn't fully clear.</summary>
    static readonly SolidColorBrush ClickableClear = Frozen(Color.FromArgb(1, 0, 0, 0));

    TaskbarTheme theme = new(false);
    readonly StackPanel row = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
    bool hovering;
    public event Action? Clicked;

    public WidgetView()
    {
        UseLayoutRounding = true;
        SnapsToDevicePixels = true;
        Padding = new Thickness(WidgetLayout.Padding, 0, WidgetLayout.Padding, 0);
        CornerRadius = new CornerRadius(5);
        Background = ClickableClear;
        Child = row;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
        MouseEnter += (_, _) => { hovering = true; Background = theme.Hover; };
        MouseLeave += (_, _) => { hovering = false; Background = ClickableClear; };
        MouseLeftButtonUp += (_, e) => { e.Handled = true; Clicked?.Invoke(); };
        MouseRightButtonUp += (_, e) => { e.Handled = true; Clicked?.Invoke(); };
        AutomationProperties.SetName(this, "Pinch");
    }

    public double Scale => VisualTreeHelper.GetDpi(this).DpiScaleX;

    public void SetTheme(TaskbarTheme value)
    {
        theme = value;
        if (hovering) Background = theme.Hover;
    }

    /// <summary>The characters in the taskbar, left to right.</summary>
    public IReadOnlyList<CharacterView> Characters { get; private set; } = [];

    public void Show(IReadOnlyList<CharacterView> characters)
    {
        if (!characters.SequenceEqual(Characters))
        {
            Characters = characters;
            row.Children.Clear();
            foreach (var c in characters) row.Children.Add(c);
        }
        for (var i = 0; i < characters.Count; i++) characters[i].Place(first: i == 0, last: i == characters.Count - 1);
    }

    /// <summary>A piece of usage's width (the app measures; text widths depend on the font).</summary>
    public static double WidthOf(UIElement e)
    {
        e.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        return Math.Ceiling(e.DesiredSize.Width);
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

    internal static SolidColorBrush Frozen(Color c)
    {
        var brush = new SolidColorBrush(c);
        brush.Freeze();
        return brush;
    }
}
