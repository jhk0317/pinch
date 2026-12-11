using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Effects;
using Pinch.Core;

namespace Pinch.App.Overlay;

/// <summary>
/// The speech bubble next to the landed Clawd (the Mac's BubbleView, spec §5.3): one clickable row per unchecked
/// session, a usage notice on top, and "+N more". Each line starts with a drawn dot (<see cref="StatusDot"/>, Mac 0.4.4). The bubble is no wider than the room beside
/// Clawd: a longer name is cut with "…" so the rest of its row still shows (<see cref="BubbleText.Fitted"/>, Mac 1.0.3).
/// </summary>
public sealed class BubbleView : Border
{
    static readonly SolidColorBrush Ink = Frozen(0x1C, 0x1C, 0x1C);
    static readonly SolidColorBrush More = Frozen(0x73, 0x73, 0x73);
    static readonly FontFamily Body = new("Segoe UI Variable Text, Segoe UI");
    static readonly FontFamily Mono = new("Cascadia Mono, Consolas");
    const double RowSpacing = 3;
    /// <summary>The bubble's side padding (11 + 11).</summary>
    const double SidePadding = 22;

    readonly StackPanel rows = new();

    public event Action<string>? Selected;
    public event Action? NoticeClicked;

    public BubbleView()
    {
        Background = Brushes.White;
        CornerRadius = new CornerRadius(11);
        Padding = new Thickness(11, 7, 11, 7);
        Effect = new DropShadowEffect { Color = Colors.Black, Opacity = 0.28, BlurRadius = 9, ShadowDepth = 4, Direction = 270 };
        Child = rows;
        UseLayoutRounding = true;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
    }

    /// <summary>Sets the rows, no wider than <paramref name="maxWidth"/> (the bubble's padding included); a usage notice goes on top.</summary>
    public void Show(IReadOnlyList<AttentionLine> lines, int overflow, IReadOnlyList<(string Text, bool Good)> notices, double maxWidth,
        Func<string, string> name, Strings strings)
    {
        var rowRoom = Math.Max(1, maxWidth - SidePadding);
        rows.Children.Clear();
        foreach (var (text, good) in notices)
        {
            var row = Row(rowRoom);
            AddDot(row, StatusDots.ForNotice(good));
            row.Inlines.Add(new Run(text) { FontWeight = FontWeights.SemiBold });
            row.MouseLeftButtonUp += (_, e) => { e.Handled = true; NoticeClicked?.Invoke(); };
            Add(row);
        }
        foreach (var line in lines)
        {
            var done = line.Kind == AlertKind.Done;
            var (prefix, suffix) = BubbleText.Parts(strings.T(done ? "bubble.done" : "bubble.waiting"));
            var fitted = BubbleText.Fitted(name(line.SessionId), rowRoom, n => RowWidth(LineRow(line.Kind, prefix, n, suffix, double.PositiveInfinity)));
            var row = LineRow(line.Kind, prefix, fitted, suffix, rowRoom);
            var id = line.SessionId;
            row.MouseLeftButtonUp += (_, e) => { e.Handled = true; Selected?.Invoke(id); };
            Add(row);
        }
        if (overflow > 0)
        {
            var more = Row(rowRoom);
            more.Text = strings.F("bubble.more", overflow);
            more.FontSize = 11;
            more.Foreground = More;
            Add(more);
        }
        // The dot is a drawing; screen readers get only the words.
        AutomationProperties.SetName(this, string.Join(", ", rows.Children.OfType<TextBlock>()
            .Select(t => new TextRange(t.ContentStart, t.ContentEnd).Text.Replace("￼", "").Trim())));
    }

    /// <summary>One session's row: the dot, then the words around its name.</summary>
    static TextBlock LineRow(AlertKind kind, string prefix, string name, string suffix, double maxWidth)
    {
        var row = Row(maxWidth);
        AddDot(row, StatusDots.For(kind));
        row.Inlines.Add(new Run(prefix));
        row.Inlines.Add(new Run(name) { FontFamily = Mono, FontWeight = FontWeights.Bold });
        row.Inlines.Add(new Run(suffix));
        return row;
    }

    /// <summary>The row's width on one line, in DIPs, rounded up as the layout will.</summary>
    static double RowWidth(TextBlock row)
    {
        row.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        return Math.Ceiling(row.DesiredSize.Width);
    }

    /// <summary>The Mac's StatusDotImage: a 7 px dot on the middle of the capitals, then a space in the bold font.</summary>
    static void AddDot(TextBlock row, StatusDot dot)
    {
        var mark = new System.Windows.Shapes.Ellipse { Width = 7, Height = 7, Fill = Menu.MenuTheme.Dot(dot), Margin = new Thickness(0, 0, 0, 1) };
        row.Inlines.Add(new InlineUIContainer(mark) { BaselineAlignment = BaselineAlignment.Center });
        row.Inlines.Add(new Run(" ") { FontWeight = FontWeights.Bold });
    }

    void Add(TextBlock row)
    {
        if (rows.Children.Count > 0) row.Margin = new Thickness(0, RowSpacing, 0, 0);
        rows.Children.Add(row);
    }

    /// <summary>A row; one longer than <paramref name="maxWidth"/> still ends in "…" (a long notice; a name is fitted first).</summary>
    static TextBlock Row(double maxWidth)
    {
        var row = new TextBlock
        {
            FontFamily = Body, FontSize = 12, Foreground = Ink, Background = Brushes.Transparent,
            MaxWidth = maxWidth, TextTrimming = TextTrimming.CharacterEllipsis, Cursor = System.Windows.Input.Cursors.Hand,
        };
        // As in the bubble, so a row measured before it is added has the width it will have there.
        TextOptions.SetTextFormattingMode(row, TextFormattingMode.Display);
        return row;
    }

    static SolidColorBrush Frozen(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }
}
