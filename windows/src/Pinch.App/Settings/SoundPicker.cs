using System.Windows;
using System.Windows.Controls;
using Pinch.Core;

namespace Pinch.App.Settings;

/// <summary>
/// The ten sounds in catalog order (Mac <c>SoundPicker</c>, shared by Settings and the first-run window): the chosen one
/// is the filled radio, a click on the row chooses it, and "▶ Done" / "▶ Approval" play it for that kind at the
/// current volume (through the overlay's player).
/// </summary>
public static class SoundPicker
{
    public static StackPanel Build(SettingsForm form, AppModel model)
    {
        var s = model.Strings;
        var list = new StackPanel();
        var group = "sound-" + Guid.NewGuid().ToString("N");
        var radios = new List<(string Id, RadioButton Radio)>();
        foreach (var id in SoundCatalog.All)
        {
            var radio = new RadioButton { Content = s.T(SoundCatalog.NameKey(id)), GroupName = group, VerticalAlignment = VerticalAlignment.Center };
            radio.Checked += (_, _) =>
            {
                if (model.Prefs.SoundId != id) model.Preferences.Update(p => p.SoundId = id);
            };
            Button Preview(string key, AlertKind kind)
            {
                var button = new Button { Content = s.T(key), Padding = new Thickness(8, 2, 8, 2), MinWidth = 0, Margin = new Thickness(6, 0, 0, 0), FontSize = 12 };
                button.Click += (_, _) => model.PreviewSound(id, kind);
                return button;
            }
            var previews = new StackPanel { Orientation = Orientation.Horizontal };
            previews.Children.Add(Preview("settings.preview.done", AlertKind.Done));
            previews.Children.Add(Preview("settings.preview.wait", AlertKind.Waiting));
            var row = new Grid { Margin = new Thickness(0, 3, 0, 3), Background = System.Windows.Media.Brushes.Transparent };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Grid.SetColumn(previews, 1);
            row.Children.Add(radio);
            row.Children.Add(previews);
            // Anywhere on the row (not its buttons) chooses the sound, like the Mac's tap on the row.
            row.MouseLeftButtonUp += (_, e) =>
            {
                if (e.OriginalSource is DependencyObject source && IsInside<Button>(source)) return;
                radio.IsChecked = true;
            };
            radios.Add((id, radio));
            list.Children.Add(row);
        }
        form.OnRefresh(() =>
        {
            foreach (var (id, radio) in radios)
            {
                var on = model.Prefs.SoundId == id;
                if (radio.IsChecked != on) radio.IsChecked = on;
            }
        });
        return list;
    }

    static bool IsInside<T>(DependencyObject element) where T : DependencyObject
    {
        for (DependencyObject? at = element; at is not null; at = at is System.Windows.Media.Visual ? System.Windows.Media.VisualTreeHelper.GetParent(at) : LogicalTreeHelper.GetParent(at))
            if (at is T) return true;
        return false;
    }
}
