using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using Pinch.Core;

namespace Pinch.App.Settings;

/// <summary>
/// The thresholds of one usage window (Mac <c>ThresholdEditor</c>): each a removable chip "N%", "None" when empty, and a
/// field to add a percentage (<see cref="UsageThresholds.Parse"/>; Enter or "Add"). The field is a plain text box, so
/// Ctrl+C/V/X/A/Z work in it.
/// </summary>
public static class ThresholdEditor
{
    public static Grid Build(SettingsForm form, Strings s, string title, Func<int[]> get, Action<int[]> set)
    {
        var chips = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
        var none = new TextBlock { Text = s.T("settings.usage.none"), Foreground = form.Colors.Secondary, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) };
        var field = new TextBox { Width = 44, TextAlignment = TextAlignment.Right, VerticalContentAlignment = VerticalAlignment.Center, MinWidth = 0 };
        AutomationProperties.SetName(field, s.F("settings.usage.addFor", title));
        var prompt = new TextBlock
        {
            Text = "%", Foreground = form.Colors.Secondary, IsHitTestVisible = false, HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0),
        };
        var fieldBox = new Grid { Margin = new Thickness(0, 0, 6, 0) };
        fieldBox.Children.Add(field);
        fieldBox.Children.Add(prompt);
        var add = new Button { Content = s.T("settings.usage.add"), Padding = new Thickness(10, 3, 10, 3), MinWidth = 0, IsEnabled = false };

        void Add()
        {
            if (UsageThresholds.Parse(field.Text) is not { } value) return;
            set(UsageThresholds.Normalized([.. get(), value]));
            field.Text = "";
        }
        field.TextChanged += (_, _) =>
        {
            add.IsEnabled = UsageThresholds.Parse(field.Text) is not null;
            SettingsForm.Show(prompt, field.Text.Length == 0);
        };
        field.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            e.Handled = true;
            Add();
        };
        add.Click += (_, _) => Add();

        int[]? shown = null;
        form.OnRefresh(() =>
        {
            var values = get();
            if (shown is not null && shown.SequenceEqual(values)) return;
            shown = values;
            chips.Children.Clear();
            SettingsForm.Show(none, values.Length == 0);
            foreach (var value in values)
            {
                var chip = new Button
                {
                    Content = value.ToString(CultureInfo.InvariantCulture) + "%  ✕", Padding = new Thickness(8, 2, 8, 2), MinWidth = 0,
                    Margin = new Thickness(0, 0, 6, 0), FontSize = 12,
                };
                var help = s.F("settings.usage.remove", value);
                SettingsForm.SetToolTip(chip, help);
                AutomationProperties.SetName(chip, help);
                chip.Click += (_, _) => set([.. get().Where(v => v != value)]);
                chips.Children.Add(chip);
            }
        });

        var right = new StackPanel { Orientation = Orientation.Horizontal };
        right.Children.Add(none);
        right.Children.Add(chips);
        right.Children.Add(fieldBox);
        right.Children.Add(add);
        var row = form.Row(title, right);
        AutomationProperties.SetName(right, title);
        return row;
    }
}
