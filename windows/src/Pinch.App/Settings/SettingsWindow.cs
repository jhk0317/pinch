using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Pinch.App.Native;

namespace Pinch.App.Settings;

/// <summary>
/// The Settings window (Mac <c>SettingsView</c>/<c>SettingsWindow</c>, inventory §1): General, Alerts, Usage, Sound, About
/// as tabs; titled with the selected tab; one window, raised when opened again; Esc or the close box close it. Each tab
/// is a 480-wide grouped form as tall as its rows, but never taller than the screen's work area (then it scrolls); the
/// window takes each tab's height. Changes apply at once. Controls use WPF's Fluent theme in the Windows app theme.
/// </summary>
public sealed class SettingsWindow : Window
{
    /// <summary>Room the title bar and the tab headers take above a tab's form.</summary>
    const double Chrome = 120;
    static SettingsWindow? open;

    readonly AppModel model;
    readonly TabControl tabControl;
    readonly IReadOnlyList<ISettingsTab> tabs;
    readonly List<ScrollViewer> scrollers = [];

    /// <summary>Opens Settings on <paramref name="tab"/> (0 General … 4 About), or raises the open one (on its tab when none is given).</summary>
    public static void Open(AppModel model, int? tab)
    {
        if (open is null)
        {
            open = new SettingsWindow(model);
            open.Closed += (_, _) => open = null;
        }
        if (tab is { } index) open.Select(index);
        open.ShowAndRaise();
    }

    /// <summary>The open window, for the dev aid's snapshots.</summary>
    public static SettingsWindow? Current => open;

#pragma warning disable WPF0001 // ThemeMode (Fluent controls in the Windows app theme) is marked experimental.
    public SettingsWindow(AppModel model)
    {
        this.model = model;
        var colors = SettingsColors.Current();
        ThemeMode = ThemeMode.System;
#pragma warning restore WPF0001
        Background = colors.Window;
        Foreground = colors.Text;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.WidthAndHeight;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        ShowInTaskbar = true;
        UseLayoutRounding = true;

        tabs = [new GeneralTab(model, colors), new AlertsTab(model, colors), new UsageTab(model, colors), new SoundTab(model, colors), new AboutTab(model, colors)];
        tabControl = new TabControl { Background = colors.Window, BorderThickness = new Thickness(0), Padding = new Thickness(0) };
        var maxHeight = Math.Max(200, SystemParameters.WorkArea.Height - Chrome);
        foreach (var tab in tabs)
        {
            var header = new StackPanel { Orientation = Orientation.Horizontal };
            header.Children.Add(new TextBlock
            {
                Text = tab.Glyph, FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 14,
                VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0),
            });
            header.Children.Add(new TextBlock { Text = model.Strings.T(tab.TitleKey), VerticalAlignment = VerticalAlignment.Center });
            var scroller = new ScrollViewer
            {
                Content = tab.Form.Root, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                MaxHeight = maxHeight, Background = colors.Window, Focusable = false,
            };
            scrollers.Add(scroller);
            var item = new TabItem { Header = header, Content = scroller };
            System.Windows.Automation.AutomationProperties.SetName(item, model.Strings.T(tab.TitleKey));
            tabControl.Items.Add(item);
        }
        tabControl.SelectionChanged += (_, e) =>
        {
            if (!ReferenceEquals(e.OriginalSource, tabControl)) return;   // a ComboBox inside a tab
            UpdateTitle();
            KeepOnScreen();
        };
        tabControl.SelectedIndex = 0;
        Content = tabControl;
        UpdateTitle();

        foreach (var tab in tabs) tab.Opened();
        Refresh();
        model.StateChanged += Refresh;
        Closed += (_, _) => model.StateChanged -= Refresh;
        // Esc closes (after an open drop-down has taken its own Esc).
        KeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape || e.Handled) return;
            e.Handled = true;
            Close();
        };
        SizeChanged += (_, _) => KeepOnScreen();
    }

    public int SelectedTab => tabControl.SelectedIndex;
    public int TabCount => tabs.Count;
    public StackPanel TabView(int index) => tabs[index].Form.Root;

    public void Select(int index)
    {
        if (index >= 0 && index < tabs.Count) tabControl.SelectedIndex = index;
    }

    void UpdateTitle() =>
        Title = tabControl.SelectedIndex is var i && i >= 0 && i < tabs.Count ? model.Strings.T(tabs[i].TitleKey) : model.Strings.T("settings.title");

    /// <summary>Re-reads every tab's values (each model change; the health line's "N min ago" moves with the 1 s tick).</summary>
    void Refresh()
    {
        foreach (var tab in tabs) tab.Form.Refresh();
    }

    void ShowAndRaise()
    {
        var first = !IsVisible;
        if (!first)
        {
            // Reopening re-reads the hooks, the login item and the status line like the Mac (opening refreshes).
            foreach (var tab in tabs) tab.Opened();
            Refresh();
        }
        Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        // Right after the user's click on Pinch's menu, so Windows lets it come to the front.
        Activate();
        Win32Focus.Bring(new WindowInteropHelper(this).Handle);
    }

    /// <summary>A taller tab grows the window downwards; it moves up so it stays inside the work area.</summary>
    void KeepOnScreen()
    {
        if (!IsLoaded) return;
        var area = SystemParameters.WorkArea;
        if (Top + ActualHeight > area.Bottom) Top = Math.Max(area.Top, area.Bottom - ActualHeight);
    }

    /// <summary>
    /// Dev aid (<c>PINCH_SNAPSHOT</c>): each tab rendered to <c>settings-&lt;n&gt;.png</c> (Pinch's own pixels only), then back
    /// to the tab it was on.
    /// </summary>
    public void SnapshotTabs(string folder)
    {
        Directory.CreateDirectory(folder);
        var back = tabControl.SelectedIndex;
        var index = 0;
        var timer = new DispatcherTimer(DispatcherPriority.Background, Dispatcher) { Interval = TimeSpan.FromMilliseconds(400) };
        timer.Tick += (_, _) =>
        {
            if (index > 0) Snapshots.Save(tabControl, Path.Combine(folder, $"settings-{index - 1}.png"));
            if (index >= tabs.Count)
            {
                timer.Stop();
                Select(back);
                return;
            }
            Select(index++);
        };
        timer.Start();
    }
}
