using System.ComponentModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Pinch.Core;

namespace Pinch.App.Menu;

/// <summary>
/// The top of the menu (the Mac's <c>UsageMenuView</c>, spec §5.11): one row per window with the name, a bar in the
/// pace colour with a marker where the pace is now, the percentage and when it resets; then one line with when the
/// numbers were confirmed ("3분 전 기준"), the orange problem note, and the refresh button. Follows
/// <see cref="UsageMenuState"/> while the menu is open, and its height never changes.
/// </summary>
public sealed class UsageSection : Border, IDisposable
{
    static readonly FontFamily Font = new("Segoe UI Variable Text, Segoe UI");
    static readonly TimeSpan Every = TimeSpan.FromSeconds(15);

    readonly UsageMenuState state;
    readonly AppModel model;
    readonly Agent agent;
    readonly MenuTheme theme;
    readonly StackPanel content = new();
    readonly UsageRowView session, weekly;
    readonly TextBlock footer, problem, refreshing;
    readonly Border refresh;
    readonly DispatcherTimer timer;

    public UsageSection(UsageMenuState state, AppModel model, MenuTheme? theme = null, Agent agent = Agent.Claude)
    {
        this.state = state;
        this.agent = agent;
        this.model = model;
        this.theme = theme ?? MenuTheme.Current();
        // The Mac's padding: 22 leading, 14 trailing, 5 vertical from the menu's edge (the menu's own padding is 4).
        Padding = new Thickness(22 - MenuWindow.Inset, 5, 14 - MenuWindow.Inset, 5);
        TextElement.SetFontFamily(this, Font);
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
        UseLayoutRounding = true;

        session = new UsageRowView(this.theme);
        weekly = new UsageRowView(this.theme) { Margin = new Thickness(0, 4, 0, 0) };
        footer = Small(this.theme.Secondary);
        problem = Small(this.theme.Problem);
        problem.Margin = new Thickness(6, 0, 0, 0);
        refreshing = Small(this.theme.Secondary);
        refreshing.Text = model.Strings.T("usage.refreshing");
        var label = Small(this.theme.Secondary);
        label.Text = "⟳ " + model.Strings.T("usage.refresh");
        refresh = new Border
        {
            Child = label, Background = Brushes.Transparent, Cursor = Cursors.Hand, CornerRadius = new CornerRadius(3), Padding = new Thickness(3, 0, 3, 0),
            ToolTip = model.Strings.T("usage.refreshHelp", agent),
        };
        AutomationProperties.SetName(refresh, model.Strings.T("usage.refresh"));
        refresh.MouseEnter += (_, _) => { refresh.Background = this.theme.Hover; label.Foreground = this.theme.Text; };
        refresh.MouseLeave += (_, _) => { refresh.Background = Brushes.Transparent; label.Foreground = this.theme.Secondary; };
        refresh.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            model.RefreshUsage(agent);   // the menu stays open and follows along
        };

        var right = new Grid { Margin = new Thickness(8, 0, 0, 0) };
        right.Children.Add(refresh);
        right.Children.Add(refreshing);
        var line = new DockPanel { Height = 16, Margin = new Thickness(0, 5, 0, 0), LastChildFill = false };
        DockPanel.SetDock(right, Dock.Right);
        line.Children.Add(right);
        line.Children.Add(footer);
        line.Children.Add(problem);

        content.Children.Add(session);
        content.Children.Add(weekly);
        content.Children.Add(line);
        Child = content;

        timer = new DispatcherTimer(Every, DispatcherPriority.Background, (_, _) => Update(), Dispatcher) { IsEnabled = false };
        Loaded += (_, _) =>
        {
            state.PropertyChanged += Changed;
            timer.Start();
            Update();
        };
        Unloaded += (_, _) => Dispose();
        Update();
    }

    /// <summary>Stops following the state (the menu closed).</summary>
    public void Dispose()
    {
        state.PropertyChanged -= Changed;
        timer.Stop();
    }

    void Changed(object? sender, PropertyChangedEventArgs e) => Update();

    /// <summary>Shows the state now; keeps the size when the numbers go away.</summary>
    public void Update()
    {
        var s = model.Strings;
        if (state.Reading is not { } reading)
        {
            content.Visibility = Visibility.Hidden;
            return;
        }
        content.Visibility = Visibility.Visible;
        var now = DateTimeOffset.Now;
        var rows = UsageMenuRows.For(reading, now, s, model.Culture);
        session.Show(rows[0]);
        weekly.Show(rows[1]);
        footer.Text = UsageMenuRows.Footer(reading, now, s);
        if (state.Problem is { } p && !state.Refreshing)
        {
            var key = ProblemKey(p);
            problem.Text = s.T(key, agent);
            problem.ToolTip = s.T(key + ".help", agent);
            problem.Visibility = Visibility.Visible;
        }
        else problem.Visibility = Visibility.Collapsed;
        refresh.Visibility = state.Refreshing ? Visibility.Hidden : Visibility.Visible;
        refreshing.Visibility = state.Refreshing ? Visibility.Visible : Visibility.Hidden;
    }

    public static string ProblemKey(UsageRefreshProblem problem) => problem switch
    {
        UsageRefreshProblem.Failed => "usage.problem.failed",
        UsageRefreshProblem.NotFound => "usage.problem.notFound",
        _ => "usage.problem.stopped",
    };

    static TextBlock Small(Brush brush) => new()
    {
        FontSize = 11, Foreground = brush, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis,
    };

    /// <summary>Name 62, the bar, the percentage right-aligned in 42, the reset right-aligned in 86; 10 apart, 20 high.</summary>
    sealed class UsageRowView : Grid
    {
        readonly MenuTheme theme;
        readonly TextBlock label = new() { FontSize = 12, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        readonly UsageBar bar;
        readonly TextBlock percent = new() { FontSize = 13, FontWeight = FontWeights.SemiBold, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
        readonly TextBlock reset = new() { FontSize = 11.5, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };

        public UsageRowView(MenuTheme theme)
        {
            this.theme = theme;
            bar = new UsageBar(theme) { Height = 12, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 10, 0) };
            Height = 20;
            ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(62) });
            ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(42) });
            ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10 + 86) });
            label.Foreground = theme.Text;
            reset.Foreground = theme.Secondary;
            reset.Margin = new Thickness(10, 0, 0, 0);
            SetColumn(bar, 1);
            SetColumn(percent, 2);
            SetColumn(reset, 3);
            Children.Add(label);
            Children.Add(bar);
            Children.Add(percent);
            Children.Add(reset);
        }

        public void Show(UsageMenuRow row)
        {
            label.Text = row.Label;
            percent.Text = row.Percent;
            percent.Foreground = row.Pace is { } pace ? theme.Pace(pace) : theme.Text;
            reset.Text = row.Reset;
            bar.Set(row.Fill, row.PaceMarker, row.Pace);
            bar.ToolTip = row.PaceHelp;
            AutomationProperties.SetName(this, string.Join(", ", new[] { row.Label, row.Percent, row.PaceHelp ?? "", row.Reset }.Where(t => t.Length > 0)));
        }
    }

    /// <summary>The track (6 high, round ends), the fill in the pace colour, and the 2×12 pace marker.</summary>
    sealed class UsageBar(MenuTheme theme) : FrameworkElement
    {
        double fill;
        double? marker;
        UsagePaceStatus? pace;

        public void Set(double fill, double? marker, UsagePaceStatus? pace)
        {
            (this.fill, this.marker, this.pace) = (fill, marker, pace);
            InvalidateVisual();
        }

        protected override void OnRender(DrawingContext dc)
        {
            var width = ActualWidth;
            var middle = ActualHeight / 2;
            // A transparent backdrop: the tooltip shows anywhere over the bar, like the Mac's .help.
            dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, width, ActualHeight));
            dc.DrawRoundedRectangle(theme.Track, null, new Rect(0, middle - 3, width, 6), 3, 3);
            var filled = width * Math.Min(1, fill);
            if (filled > 0) dc.DrawRoundedRectangle(pace is { } p ? theme.Pace(p) : theme.Secondary, null, new Rect(0, middle - 3, filled, 6), 3, 3);
            if (marker is { } m)
            {
                var x = Math.Min(Math.Max(0, width * m - 1), width - 2);
                dc.DrawRoundedRectangle(theme.Marker, null, new Rect(x, middle - 6, 2, 12), 1, 1);
            }
        }
    }
}
