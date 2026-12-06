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
/// session, a usage notice on top, and "+N more". Rows longer than <see cref="TaskbarGeometry.BubbleRowMaxWidth"/> end in "…".
/// </summary>
public sealed class BubbleView : Border
{
    static readonly SolidColorBrush DoneColor = Frozen(0x16, 0xA3, 0x4A);
    static readonly SolidColorBrush WaitColor = Frozen(0xD9, 0x77, 0x06);
    static readonly SolidColorBrush NoticeColor = Frozen(0xE5, 0x48, 0x4D);
    static readonly SolidColorBrush Ink = Frozen(0x1C, 0x1C, 0x1C);
    static readonly SolidColorBrush More = Frozen(0x73, 0x73, 0x73);
    static readonly FontFamily Body = new("Segoe UI Variable Text, Segoe UI");
    static readonly FontFamily Mono = new("Cascadia Mono, Consolas");
    const double RowSpacing = 3;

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

    /// <summary>Sets the rows; a usage notice goes on top.</summary>
    public void Show(IReadOnlyList<AttentionLine> lines, int overflow, IReadOnlyList<(string Text, bool Good)> notices, Func<string, string> name, Strings strings)
    {
        rows.Children.Clear();
        foreach (var (text, good) in notices)
        {
            var row = Row();
            row.Inlines.Add(new Run(good ? "✓ " : "! ") { FontWeight = FontWeights.Bold, Foreground = good ? DoneColor : NoticeColor });
            row.Inlines.Add(new Run(text) { FontWeight = FontWeights.SemiBold });
            row.MouseLeftButtonUp += (_, e) => { e.Handled = true; NoticeClicked?.Invoke(); };
            Add(row);
        }
        foreach (var line in lines)
        {
            var done = line.Kind == AlertKind.Done;
            var (prefix, suffix) = BubbleText.Parts(strings.T(done ? "bubble.done" : "bubble.waiting"));
            var row = Row();
            row.Inlines.Add(new Run(done ? "✓ " : "? ") { FontWeight = FontWeights.Bold, Foreground = done ? DoneColor : WaitColor });
            row.Inlines.Add(new Run(prefix));
            row.Inlines.Add(new Run(name(line.SessionId)) { FontFamily = Mono, FontWeight = FontWeights.Bold });
            row.Inlines.Add(new Run(suffix));
            var id = line.SessionId;
            row.MouseLeftButtonUp += (_, e) => { e.Handled = true; Selected?.Invoke(id); };
            Add(row);
        }
        if (overflow > 0)
        {
            var more = Row();
            more.Text = strings.F("bubble.more", overflow);
            more.FontSize = 11;
            more.Foreground = More;
            Add(more);
        }
        AutomationProperties.SetName(this, string.Join(", ", rows.Children.OfType<TextBlock>().Select(t => new TextRange(t.ContentStart, t.ContentEnd).Text)));
    }

    void Add(TextBlock row)
    {
        if (rows.Children.Count > 0) row.Margin = new Thickness(0, RowSpacing, 0, 0);
        rows.Children.Add(row);
    }

    static TextBlock Row() => new()
    {
        FontFamily = Body, FontSize = 12, Foreground = Ink, Background = Brushes.Transparent,
        MaxWidth = TaskbarGeometry.BubbleRowMaxWidth, TextTrimming = TextTrimming.CharacterEllipsis, Cursor = System.Windows.Input.Cursors.Hand,
    };

    static SolidColorBrush Frozen(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }
}
