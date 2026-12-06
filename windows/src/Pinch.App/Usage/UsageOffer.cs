using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Pinch.App.Native;
using Pinch.Core;

namespace Pinch.App;

/// <summary>
/// "Show your Claude usage?" (the Mac's <c>offerUsage</c> alert): asks before Pinch changes Claude Code's settings.
/// "Turn On" adds the status line (a failure shows its message here and the window stays); "Not Now", Esc or
/// closing the window remember the answer.
/// </summary>
public sealed class UsageOffer : Window
{
    static UsageOffer? open;

    readonly Func<string?> turnOn;
    readonly Action notNow;
    readonly TextBlock error;
    bool decided;

    /// <param name="turnOn">Adds the status line; an error message, or null once it is in.</param>
    /// <param name="notNow">"Not Now": remembers that the user said no.</param>
    public static void Open(Strings strings, string settingsPath, Func<string?> turnOn, Action notNow)
    {
        if (open is not null)
        {
            open.BringForward();
            return;
        }
        open = new UsageOffer(strings, settingsPath, turnOn, notNow);
        open.Closed += (_, _) => open = null;
        open.Show();
        open.BringForward();
    }

    UsageOffer(Strings strings, string settingsPath, Func<string?> turnOn, Action notNow)
    {
        this.turnOn = turnOn;
        this.notNow = notNow;
        Title = strings.T("usage.offer.title");
        Width = 440;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        ShowInTaskbar = true;
        Topmost = true;

        var title = new TextBlock { Text = strings.T("usage.offer.title"), FontSize = 15, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
        var body = new TextBlock
        {
            Text = strings.F("usage.offer.body.windows", settingsPath), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0),
        };
        error = new TextBlock
        {
            Foreground = new SolidColorBrush(Color.FromRgb(0xC9, 0x3C, 0x00)), TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 10, 0, 0), Visibility = Visibility.Collapsed,
        };
        var on = new Button { Content = strings.T("usage.offer.turnOn"), IsDefault = true, MinWidth = 90, Padding = new Thickness(12, 4, 12, 4) };
        var later = new Button
        {
            Content = strings.T("usage.offer.notNow"), IsCancel = true, MinWidth = 90, Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(8, 0, 0, 0),
        };
        on.Click += (_, _) => TurnOn();
        later.Click += (_, _) => Close();   // Closing counts it as "not now"
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0) };
        buttons.Children.Add(on);
        buttons.Children.Add(later);
        var panel = new StackPanel { Margin = new Thickness(20) };
        foreach (var part in new UIElement[] { title, body, error, buttons }) panel.Children.Add(part);
        Content = panel;
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            e.Handled = true;
            Close();
        };
        Closing += (_, _) =>
        {
            if (decided) return;
            decided = true;
            this.notNow();
        };
    }

    void TurnOn()
    {
        if (turnOn() is { } message)
        {
            error.Text = message;
            error.Visibility = Visibility.Visible;
            return;
        }
        decided = true;
        Close();
    }

    void BringForward()
    {
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
        Win32Focus.Bring(new WindowInteropHelper(this).Handle);
    }
}
