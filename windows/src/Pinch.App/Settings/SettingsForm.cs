using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Pinch.App.Menu;

namespace Pinch.App.Settings;

/// <summary>The Settings window's colours in the Windows app theme (the controls themselves use WPF's Fluent theme).</summary>
public sealed record SettingsColors(bool Light)
{
    public static SettingsColors Current() => new(MenuTheme.Current().Light);

    MenuTheme Menu => new(Light);
    public Brush Window => Frozen(Light ? Color.FromRgb(0xF3, 0xF3, 0xF3) : Color.FromRgb(0x20, 0x20, 0x20));
    public Brush Card => Frozen(Light ? Color.FromRgb(0xFB, 0xFB, 0xFB) : Color.FromRgb(0x2B, 0x2B, 0x2B));
    public Brush CardStroke => Frozen(Light ? Color.FromArgb(0x14, 0, 0, 0) : Color.FromArgb(0x30, 0, 0, 0));
    public Brush Text => Menu.Text;
    public Brush Secondary => Menu.Secondary;
    public Brush Separator => Menu.Separator;
    /// <summary>The Mac's <c>.orange</c> warnings (hooks, shortcut taken, the helper didn't answer).</summary>
    public Brush Warning => Menu.Problem;
    /// <summary>The Mac's <c>.red</c> usage error.</summary>
    public Brush Error => Frozen(Light ? Color.FromRgb(0xC4, 0x2B, 0x1C) : Color.FromRgb(0xFF, 0x99, 0xA4));
    /// <summary>The Mac's <c>.green</c> "the helper works".</summary>
    public Brush Success => Frozen(Light ? Color.FromRgb(0x0F, 0x7B, 0x0F) : Color.FromRgb(0x6C, 0xCB, 0x5F));

    /// <summary>The helper self-test's line.</summary>
    public Brush For(HelperSelfTestState state) => state switch
    {
        HelperSelfTestState.Passed => Success,
        HelperSelfTestState.Failed => Warning,
        _ => Secondary,
    };

    static SolidColorBrush Frozen(Color c)
    {
        var brush = new SolidColorBrush(c);
        brush.Freeze();
        return brush;
    }
}

/// <summary>
/// One tab's grouped form (the Mac's <c>Form</c> with <c>.grouped</c> style): titled sections of rows on a card, a label
/// on the left and its control on the right. Every control reads its value through a getter; <see cref="Refresh"/>
/// re-reads them all (on every model change) without the controls' own events writing anything back.
/// </summary>
public sealed class SettingsForm
{
    public const double Width = 480;
    const double Gutter = 14;

    readonly List<Action> refreshers = [];
    bool updating;

    public SettingsColors Colors { get; }
    public StackPanel Root { get; } = new() { Width = Width, Margin = new Thickness(0, 4, 0, 16) };

    public SettingsForm(SettingsColors colors)
    {
        Colors = colors;
    }

    /// <summary>Re-reads every control's value, visibility and enabled state.</summary>
    public void Refresh()
    {
        updating = true;
        try
        {
            foreach (var refresh in refreshers) refresh();
        }
        finally
        {
            updating = false;
        }
    }

    /// <summary>Runs a control's change only when the user made it (not while <see cref="Refresh"/> sets values).</summary>
    Action<T> UserChange<T>(Action<T> change) => value =>
    {
        if (!updating) change(value);
    };

    public void OnRefresh(Action refresh) => refreshers.Add(refresh);

    // MARK: sections and rows

    /// <param name="titled">When the title shows (always, unless given).</param>
    public Section AddSection(string? title = null, Func<bool>? visible = null, Func<bool>? titled = null)
    {
        var heading = title is null ? null : new TextBlock
        {
            Text = title, FontWeight = FontWeights.SemiBold, Foreground = Colors.Text, Margin = new Thickness(Gutter + 2, 14, 0, 6),
        };
        if (heading is not null) Root.Children.Add(heading);
        var rows = new StackPanel();
        var card = new Border
        {
            Background = Colors.Card, BorderBrush = Colors.CardStroke, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6),
            Margin = new Thickness(Gutter, title is null ? 14 : 0, Gutter, 0), Child = rows,
        };
        Root.Children.Add(card);
        if (visible is not null || titled is not null)
            OnRefresh(() =>
            {
                var show = visible?.Invoke() ?? true;
                var name = heading is not null && (titled?.Invoke() ?? true);
                Show(card, show);
                if (heading is not null) Show(heading, show && name);
                card.Margin = new Thickness(Gutter, name ? 0 : 14, Gutter, 0);
            });
        return new Section(this, card, rows);
    }

    /// <summary>A card: rows with hairlines between the visible ones.</summary>
    public sealed class Section(SettingsForm form, Border card, StackPanel rows)
    {
        public Border Card { get; } = card;

        public T Add<T>(T row, Func<bool>? visible = null) where T : FrameworkElement
        {
            var wrapper = new Border { Child = row, Padding = new Thickness(Gutter, 9, Gutter, 9), BorderBrush = form.Colors.Separator };
            rows.Children.Add(wrapper);
            if (visible is not null) form.OnRefresh(() => Show(wrapper, visible()));
            // Hairlines above every visible row but the first.
            form.OnRefresh(() =>
            {
                var first = rows.Children.OfType<Border>().FirstOrDefault(b => b.Visibility == Visibility.Visible);
                wrapper.BorderThickness = new Thickness(0, ReferenceEquals(first, wrapper) ? 0 : 1, 0, 0);
            });
            return row;
        }
    }

    public static void Show(UIElement element, bool visible)
    {
        var value = visible ? Visibility.Visible : Visibility.Collapsed;
        if (element.Visibility != value) element.Visibility = value;
    }

    /// <summary>A label on the left, <paramref name="control"/> on the right.</summary>
    public Grid Row(string label, FrameworkElement control)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var text = Label(label);
        text.VerticalAlignment = VerticalAlignment.Center;
        text.Margin = new Thickness(0, 0, 12, 0);
        control.VerticalAlignment = VerticalAlignment.Center;
        AutomationProperties.SetName(control, label);
        Grid.SetColumn(control, 1);
        grid.Children.Add(text);
        grid.Children.Add(control);
        return grid;
    }

    public TextBlock Label(string text) => new() { Text = text, Foreground = Colors.Text, TextWrapping = TextWrapping.Wrap };

    /// <summary>A small line of text under a control (the Mac's captions and result lines), selectable when asked.</summary>
    public FrameworkElement Caption(Func<string?> text, Func<Brush> brush, bool selectable = false, bool warningSign = false)
    {
        FrameworkElement element;
        Action<string, Brush> set;
        if (selectable)
        {
            var box = SelectableText();
            set = (value, color) =>
            {
                if (box.Text != value) box.Text = value;
                box.Foreground = color;
            };
            element = box;
        }
        else
        {
            var block = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 12 };
            set = (value, color) =>
            {
                if (block.Text != value) block.Text = value;
                block.Foreground = color;
            };
            element = block;
        }
        OnRefresh(() =>
        {
            var value = text();
            Show(element, !string.IsNullOrEmpty(value));
            if (!string.IsNullOrEmpty(value)) set(warningSign ? "⚠ " + value : value, brush());
        });
        return element;
    }

    /// <summary>Read-only text the user can select and copy (a path, a backup's name, an error).</summary>
    public static TextBox SelectableText()
    {
        var template = new ControlTemplate(typeof(TextBox));
        template.VisualTree = new FrameworkElementFactory(typeof(ScrollViewer)) { Name = "PART_ContentHost" };
        return new TextBox
        {
            IsReadOnly = true, BorderThickness = new Thickness(0), Background = Brushes.Transparent, Padding = new Thickness(0),
            TextWrapping = TextWrapping.Wrap, FontSize = 12, Template = template, IsTabStop = false, MinHeight = 0,
            // The text host's own inset, so the text lines up with the lines below it.
            Margin = new Thickness(-2, 0, 0, 0),
        };
    }

    // MARK: controls

    /// <summary>The Mac's <c>Toggle</c>: the label, and a check box at the right.</summary>
    public Grid Toggle(string label, Func<bool> get, Action<bool> set, Func<bool>? enabled = null)
    {
        var box = new CheckBox { MinWidth = 0, Padding = new Thickness(0) };
        var change = UserChange(set);
        box.Checked += (_, _) => change(true);
        box.Unchecked += (_, _) => change(false);
        var row = Row(label, box);
        OnRefresh(() =>
        {
            if (box.IsChecked != get()) box.IsChecked = get();
            var on = enabled?.Invoke() ?? true;
            if (row.IsEnabled != on) row.IsEnabled = on;
        });
        // A click anywhere on the row's label flips it, like the Mac's toggle rows.
        row.Children[0].MouseLeftButtonUp += (_, _) =>
        {
            if (row.IsEnabled) box.IsChecked = !(box.IsChecked ?? false);
        };
        return row;
    }

    /// <summary>The Mac's pop-up <c>Picker</c>: the label, and a drop-down list at the right.</summary>
    public Grid Picker<T>(string label, IReadOnlyList<(T Value, string Text)> options, Func<T> get, Action<T> set, Func<bool>? enabled = null)
    {
        var combo = new ComboBox { MinWidth = 150 };
        foreach (var (_, text) in options) combo.Items.Add(text);
        var change = UserChange<int>(index =>
        {
            if (index >= 0 && index < options.Count) set(options[index].Value);
        });
        combo.SelectionChanged += (_, _) => change(combo.SelectedIndex);
        var row = Row(label, combo);
        OnRefresh(() =>
        {
            var current = get();
            var index = -1;
            for (var i = 0; i < options.Count; i++)
                if (EqualityComparer<T>.Default.Equals(options[i].Value, current)) index = i;
            if (combo.SelectedIndex != index) combo.SelectedIndex = index;
            var on = enabled?.Invoke() ?? true;
            if (row.IsEnabled != on) row.IsEnabled = on;
        });
        return row;
    }

    /// <summary>The Mac's radio-group <c>Picker</c>: the label above, one choice per line.</summary>
    public StackPanel Radios<T>(string label, IReadOnlyList<(T Value, string Text)> options, Func<T> get, Action<T> set, Func<bool>? enabled = null)
    {
        var panel = new StackPanel();
        panel.Children.Add(Label(label));
        var group = "radios-" + Guid.NewGuid().ToString("N");
        var buttons = new List<RadioButton>();
        foreach (var (value, text) in options)
        {
            var button = new RadioButton { Content = text, GroupName = group, Margin = new Thickness(0, 6, 0, 0) };
            var change = UserChange<T>(set);
            button.Checked += (_, _) => change(value);
            buttons.Add(button);
            panel.Children.Add(button);
        }
        AutomationProperties.SetName(panel, label);
        OnRefresh(() =>
        {
            var current = get();
            for (var i = 0; i < options.Count; i++)
            {
                var on = EqualityComparer<T>.Default.Equals(options[i].Value, current);
                if (buttons[i].IsChecked != on) buttons[i].IsChecked = on;
            }
            var active = enabled?.Invoke() ?? true;
            if (panel.IsEnabled != active) panel.IsEnabled = active;
        });
        return panel;
    }

    /// <summary>A button (<paramref name="label"/> may change, e.g. "Install" / "Install again").</summary>
    public Button Button(Func<string> label, Action click, Func<bool>? enabled = null)
    {
        var button = new Button { Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(0, 0, 8, 0), MinWidth = 0 };
        button.Click += (_, _) => click();
        OnRefresh(() =>
        {
            var text = label();
            if (button.Content as string != text) button.Content = text;
            var on = enabled?.Invoke() ?? true;
            if (button.IsEnabled != on) button.IsEnabled = on;
        });
        return button;
    }

    /// <summary>Buttons side by side, left-aligned.</summary>
    public static WrapPanel Buttons(params UIElement[] buttons)
    {
        var panel = new WrapPanel();
        foreach (var button in buttons) panel.Children.Add(button);
        return panel;
    }

    /// <summary>A slider with its label on the left (the Mac's <c>Slider</c> with a label).</summary>
    public Grid Slider(string label, double minimum, double maximum, Func<double> get, Action<double> set)
    {
        var slider = new Slider { Minimum = minimum, Maximum = maximum, Width = 220, SmallChange = 0.05, LargeChange = 0.1 };
        var change = UserChange(set);
        slider.ValueChanged += (_, e) => change(e.NewValue);
        OnRefresh(() =>
        {
            if (Math.Abs(slider.Value - get()) > 1e-9) slider.Value = get();
        });
        return Row(label, slider);
    }

    /// <summary>A vertical stack of parts (a row with lines under it).</summary>
    public static StackPanel Stack(params UIElement[] parts)
    {
        var panel = new StackPanel();
        foreach (var part in parts)
        {
            if (panel.Children.Count > 0 && part is FrameworkElement element && element.Margin == default) element.Margin = new Thickness(0, 6, 0, 0);
            panel.Children.Add(part);
        }
        return panel;
    }

    /// <summary>The Mac's <c>.help</c>: a tool tip under the control.</summary>
    public static void SetToolTip(FrameworkElement element, string text)
    {
        element.ToolTip = text;
        ToolTipService.SetPlacement(element, PlacementMode.Bottom);
    }
}
