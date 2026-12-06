using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using Pinch.App.Native;
using Pinch.App.Settings;

namespace Pinch.App;

/// <summary>The look of an <see cref="UninstallDialog"/> (the Mac's NSAlert styles).</summary>
public enum DialogStyle { Warning, Critical, Informational }

/// <summary>
/// The uninstall alerts (Mac <c>confirmUninstall</c> / <c>uninstall</c>, inventory §4): a modal window brought to the
/// front with a title, a body and buttons, the first one the default. Esc or the close box mean the last button.
/// Dev aid: with <see cref="AutoAnswer"/> set (a development copy's <c>NOTIFIER_OPEN=uninstall:auto</c>) it presses the
/// first button by itself after a moment, first saving its text, and a PNG when <c>PINCH_SNAPSHOT</c> is set.
/// </summary>
public sealed class UninstallDialog : Window
{
    /// <summary>Dev aid: where to save each dialog's text (and PNG); null in normal use.</summary>
    public static string? AutoAnswer { get; set; }
    static int shown;

    int answer;

    UninstallDialog(string title, string body, IReadOnlyList<string> buttons, DialogStyle style)
    {
        var colors = SettingsColors.Current();
#pragma warning disable WPF0001 // ThemeMode is marked experimental.
        ThemeMode = ThemeMode.System;
#pragma warning restore WPF0001
        Title = AppPathsName;
        Width = 460;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        ShowInTaskbar = true;
        Topmost = true;
        Background = colors.Window;
        Foreground = colors.Text;
        answer = buttons.Count - 1;

        var heading = new StackPanel { Orientation = Orientation.Horizontal };
        if (style != DialogStyle.Informational)
            heading.Children.Add(new TextBlock
            {
                Text = style == DialogStyle.Critical ? "" : "", FontFamily = new System.Windows.Media.FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),
                FontSize = 22, Foreground = style == DialogStyle.Critical ? colors.Error : colors.Warning, Margin = new Thickness(0, 0, 10, 0),
                VerticalAlignment = VerticalAlignment.Center,
            });
        heading.Children.Add(new TextBlock
        {
            Text = title, FontSize = 15, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, Foreground = colors.Text,
            VerticalAlignment = VerticalAlignment.Center, MaxWidth = 380,
        });
        var text = SettingsForm.SelectableText();
        text.Text = body;
        text.Foreground = colors.Text;
        text.Margin = new Thickness(0, 12, 0, 0);
        text.Visibility = body.Length == 0 ? Visibility.Collapsed : Visibility.Visible;

        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0) };
        for (var i = 0; i < buttons.Count; i++)
        {
            var index = i;
            var button = new Button
            {
                Content = buttons[i], MinWidth = 90, Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(i == 0 ? 0 : 8, 0, 0, 0),
                IsDefault = i == 0, IsCancel = i == buttons.Count - 1,
            };
            if (i == 0) button.SetResourceReference(StyleProperty, "AccentButtonStyle");
            button.Click += (_, _) =>
            {
                answer = index;
                Close();
            };
            row.Children.Add(button);
        }
        var panel = new StackPanel();
        panel.Children.Add(heading);
        panel.Children.Add(text);
        panel.Children.Add(row);
        var view = new Border { Padding = new Thickness(20), Background = colors.Window, Child = panel };
        Content = view;
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            e.Handled = true;
            answer = buttons.Count - 1;
            Close();
        };
        Loaded += (_, _) =>
        {
            Activate();
            Win32Focus.Bring(new WindowInteropHelper(this).Handle);
        };
        if (AutoAnswer is { } folder) AutoPress(folder, title, body, view);
    }

    const string AppPathsName = Pinch.Core.AppPaths.AppName;

    /// <summary>Shows the dialog and waits; the index of the button pressed (Esc or closing: the last).</summary>
    public static int Ask(string title, string body, IReadOnlyList<string> buttons, DialogStyle style)
    {
        var dialog = new UninstallDialog(title, body, buttons, style);
        dialog.ShowDialog();
        return dialog.answer;
    }

    void AutoPress(string folder, string title, string body, FrameworkElement view)
    {
        var n = ++shown;
        var timer = new DispatcherTimer(DispatcherPriority.Background, Dispatcher) { Interval = TimeSpan.FromSeconds(2.5) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            try
            {
                Directory.CreateDirectory(folder);
                File.AppendAllText(Path.Combine(folder, "uninstall-dialogs.txt"), $"--- dialog {n}\n{title}\n\n{body}\n\n");
                Snapshots.Save(view, Path.Combine(folder, $"uninstall-{n}.png"));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            answer = 0;
            Close();
        };
        timer.Start();
    }
}
