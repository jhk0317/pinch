using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;
using Pinch.App.Native;
using Pinch.Core;

namespace Pinch.App.Menu;

/// <summary>
/// The menu, drawn by Pinch in a window of its own with the Windows 11 menu look, 400 wide like the Mac's.
/// Not a WPF <c>ContextMenu</c> or <c>Popup</c>: opened from a click on the taskbar widget (a child of Explorer's
/// taskbar) those lost mouse capture and closed themselves ~20 ms later. This window never takes capture; it closes
/// only by <see cref="MenuClosePolicy"/> (polled every 50 ms), Esc, or a pick. A submenu is another
/// <see cref="MenuWindow"/> beside its row, opened on hover (300 ms) or →.
/// </summary>
public sealed class MenuWindow : Window
{
    /// <summary>The box's padding around the rows.</summary>
    public const double Inset = 4;
    public const double RowHeight = 28;
    public const double MenuWidth = 400;
    const double MaxMenuWidth = 640;
    /// <summary>Transparent room around the box for its shadow.</summary>
    const double ShadowRoom = 16;
    const double Gutter = 18;
    const double ChevronWidth = 22;
    static readonly TimeSpan HoverDelay = TimeSpan.FromMilliseconds(300);
    static readonly FontFamily Font = new("Segoe UI Variable Text, Segoe UI");

    readonly MenuTheme theme;
    readonly MenuWindow? parent;
    readonly RectD anchor;
    readonly List<Row> rows = [];
    readonly List<Ellipse[]> workingDots = [];
    readonly List<IDisposable> views = [];
    readonly Border box;
    /// <summary>Everything the window shows (the box, its shadow and the room for it).</summary>
    readonly Border frame;
    readonly DispatcherTimer hover;
    readonly DateTime openedAt = DateTime.UtcNow;
    DispatcherTimer? poll, wave, snapshot;
    Row? selected;
    MenuWindow? submenu;
    Row? submenuRow;
    bool closing;

    /// <summary>The whole menu (the root window) closed.</summary>
    public event Action? MenuClosed;

    /// <param name="anchor">Physical screen pixels: the widget (the menu opens above its top-left), a zero-size rectangle at the pointer (the tray icon), or for a submenu its row.</param>
    public MenuWindow(IReadOnlyList<MenuEntry> entries, RectD anchor, MenuTheme theme, MenuWindow? parent = null)
    {
        this.theme = theme;
        this.parent = parent;
        this.anchor = anchor;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        SizeToContent = SizeToContent.WidthAndHeight;
        WindowStartupLocation = WindowStartupLocation.Manual;
        // Off every screen until placed (its size is known only after the first layout).
        Left = -32000;
        Top = -32000;
        Title = "Pinch";
        UseLayoutRounding = true;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
        TextElement.SetFontFamily(this, Font);
        TextElement.SetFontSize(this, 12);

        var panel = new StackPanel { Margin = new Thickness(Inset - 1) };
        foreach (var entry in entries) panel.Children.Add(Build(entry));
        box = new Border
        {
            Background = theme.Background, BorderBrush = theme.Border, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8),
            MinWidth = MenuWidth, MaxWidth = MaxMenuWidth, Child = panel,
        };
        // The shadow on a shape of its own behind the box, so the text isn't rendered through an effect.
        var shadow = new Border
        {
            Background = theme.Background, CornerRadius = new CornerRadius(8),
            Effect = new DropShadowEffect { Color = Colors.Black, Opacity = theme.Light ? 0.18 : 0.45, BlurRadius = 14, ShadowDepth = 4, Direction = 270 },
        };
        var layers = new Grid();
        layers.Children.Add(shadow);
        layers.Children.Add(box);
        frame = new Border { Padding = new Thickness(ShadowRoom), Child = layers };
        Content = frame;
        AutomationProperties.SetName(this, "Pinch");

        hover = new DispatcherTimer(HoverDelay, DispatcherPriority.Normal, (_, _) => HoverSettled(), Dispatcher) { IsEnabled = false };
        SourceInitialized += (_, _) =>
        {
            var h = Handle;
            Win32.SetExStyle(h, Win32.ExStyle(h) | Win32.WS_EX_TOOLWINDOW);
        };
        PreviewKeyDown += KeyPressed;
        MouseLeave += (_, _) =>
        {
            if (submenu is null) Select(null);
        };
        DpiChanged += (_, _) => Dispatcher.BeginInvoke(Place, DispatcherPriority.Render);
        SizeChanged += (_, _) => Place();
        Closed += (_, _) => Cleanup();
    }

    IntPtr Handle => new WindowInteropHelper(this).EnsureHandle();
    MenuWindow Root => parent?.Root ?? this;

    // MARK: opening and closing

    /// <summary>Shows the menu, places it, and brings it to the front (allowed right after the user's click on Pinch).</summary>
    public void Open(bool focus)
    {
        Show();
        Place();
        if (focus) BringForward();
        StartAnimating();
        if (parent is not null) return;
        poll = new DispatcherTimer(MenuClosePolicy.PollInterval, DispatcherPriority.Input, (_, _) => Poll(), Dispatcher);
        poll.Start();
        if (Environment.GetEnvironmentVariable("PINCH_SNAPSHOT") is { Length: > 0 } folder)
        {
            // Dev aid: Pinch's own pixels only, never the screen.
            Directory.CreateDirectory(folder);
            void Save() => Snapshots.Save(frame, System.IO.Path.Combine(folder, "menu.png"));
            Save();
            snapshot = new DispatcherTimer(TimeSpan.FromSeconds(1), DispatcherPriority.Background, (_, _) => Save(), Dispatcher);
            snapshot.Start();
        }
    }

    void BringForward()
    {
        Win32Focus.Bring(Handle);
        Activate();
    }

    /// <summary>Closes the menu and its submenus.</summary>
    public void CloseAll() => Root.Close();

    void Cleanup()
    {
        closing = true;
        hover.Stop();
        poll?.Stop();
        wave?.Stop();
        snapshot?.Stop();
        foreach (var view in views) view.Dispose();
        submenu?.Close();
        parent?.SubmenuClosed(this);
        if (parent is null) MenuClosed?.Invoke();
    }

    void SubmenuClosed(MenuWindow child)
    {
        if (submenu != child) return;
        submenu = null;
        submenuRow = null;
    }

    /// <summary>Asks <see cref="MenuClosePolicy"/>, every 50 ms (the root only).</summary>
    void Poll()
    {
        if (closing) return;
        var foreground = Win32.GetForegroundWindow();
        var ours = Win32.IsOurs(foreground);
        var sinceOpen = DateTime.UtcNow - openedAt;
        var buttonDown = Win32.ButtonDown(Win32.VK_LBUTTON) || Win32.ButtonDown(Win32.VK_RBUTTON) || Win32.ButtonDown(Win32.VK_MBUTTON);
        var outside = false;
        if (buttonDown && Win32.GetCursorPos(out var cursor)) outside = !Win32.IsOurs(Win32.WindowFromPoint(cursor));
        // The taskbar keeps the keyboard when Windows refuses to bring the menu forward: it isn't "another app", and
        // Esc pressed there still closes the menu. While the taskbar hands focus around after the click, ask again.
        var taskbar = !ours && Win32.IsTaskbar(foreground);
        var otherApp = foreground != IntPtr.Zero && !ours && !taskbar;
        var escape = taskbar && (Win32.GetAsyncKeyState(Win32.VK_ESCAPE) & 0x8000) != 0;
        if (!ours && sinceOpen < MenuClosePolicy.FocusHandoff) Focused().BringForward();
        if (MenuClosePolicy.ShouldClose(sinceOpen, outside, otherApp, escape)) CloseAll();
    }

    /// <summary>The innermost open menu window.</summary>
    MenuWindow Focused() => submenu?.Focused() ?? this;

    // MARK: placement

    /// <summary>
    /// Above the anchor's top-left (below it when there's no room, as with a taskbar at the top), or for a submenu beside
    /// its row (on the left when there's no room on the right); always on the anchor's screen.
    /// </summary>
    void Place()
    {
        if (!IsVisible || closing) return;
        var h = Handle;
        if (!Win32.GetWindowRect(h, out var window)) return;
        var scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        var room = ShadowRoom * scale;
        var width = window.Width - 2 * room;
        var height = window.Height - 2 * room;
        var screen = Win32.MonitorInfo(Win32.MonitorFromPoint(new POINT { X = (int)anchor.X, Y = (int)anchor.Y }, Win32.MONITOR_DEFAULTTONEAREST)).Monitor;
        double x, y;
        if (parent is not null && parent.BoxOnScreen() is { } parentBox)
        {
            x = parentBox.Right - 1;
            if (x + width > screen.Right) x = parentBox.Left - width + 1;
            y = anchor.Y - Inset * scale;
        }
        else
        {
            x = anchor.X;
            y = anchor.Y - height >= screen.Top ? anchor.Y - height : anchor.Bottom;
        }
        x = Math.Max(screen.Left, Math.Min(x, screen.Right - width));
        y = Math.Max(screen.Top, Math.Min(y, screen.Bottom - height));
        Win32.SetWindowPos(h, Win32.HWND_TOPMOST, (int)Math.Round(x - room), (int)Math.Round(y - room), 0, 0, Win32.SWP_NOSIZE | Win32.SWP_NOACTIVATE);
    }

    /// <summary>The visible box in physical screen pixels.</summary>
    RectD? BoxOnScreen()
    {
        if (!box.IsVisible) return null;
        var topLeft = box.PointToScreen(new Point(0, 0));
        var bottomRight = box.PointToScreen(new Point(box.ActualWidth, box.ActualHeight));
        return RectD.FromEdges(topLeft.X, topLeft.Y, bottomRight.X, bottomRight.Y);
    }

    // MARK: rows

    FrameworkElement Build(MenuEntry entry)
    {
        if (entry.IsSeparator) return new Border { Height = 1, Background = theme.Separator, Margin = new Thickness(0, 4, 0, 4), SnapsToDevicePixels = true };
        if (entry.Custom is FrameworkElement custom)
        {
            if (custom is IDisposable disposable) views.Add(disposable);
            return custom;
        }
        var row = new Row(entry, Visual(entry));
        if (entry.Enabled)
        {
            rows.Add(row);
            row.View.MouseEnter += (_, _) => Hovered(row);
            row.View.MouseLeftButtonUp += (_, e) => { e.Handled = true; Pick(row, byKeyboard: false); };
            row.View.MouseRightButtonUp += (_, e) => { e.Handled = true; Pick(row, byKeyboard: false); };
        }
        return row.View;
    }

    /// <summary>Gutter (✓), the drawn mark, the text, the grey text on the right, the submenu chevron.</summary>
    Border Visual(MenuEntry entry)
    {
        var foreground = entry.Enabled ? theme.Text : theme.Disabled;
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Gutter) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(ChevronWidth) });
        if (entry.Checked) grid.Children.Add(Cell(new TextBlock { Text = "✓", Foreground = foreground, HorizontalAlignment = HorizontalAlignment.Center }, 0));
        if (Mark(entry) is { } mark) grid.Children.Add(Cell(entry.Face is { } face ? WithFace(mark, face) : mark, 1));
        var text = new TextBlock { Text = SessionRowName(entry), Foreground = foreground, TextTrimming = TextTrimming.CharacterEllipsis };
        grid.Children.Add(Cell(text, 2));
        if (entry.Shortcut is { Length: > 0 } right)
            grid.Children.Add(Cell(new TextBlock { Text = right, Foreground = entry.Enabled ? theme.Secondary : theme.Disabled, Margin = new Thickness(MenuRowText.Gap, 0, 0, 0) }, 3));
        if (entry.Children is not null)
            grid.Children.Add(Cell(new TextBlock { Text = "›", FontSize = 15, Foreground = foreground, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, -2, 0, 0) }, 4));
        var view = new Border { Height = RowHeight, CornerRadius = new CornerRadius(4), Background = Brushes.Transparent, Child = grid, ToolTip = entry.ToolTip };
        AutomationProperties.SetName(view, entry.Shortcut is { Length: > 0 } s ? entry.Text + ", " + s : entry.Text);
        return view;
    }

    /// <summary>The mark's width with the room after it (<see cref="Mark"/>).</summary>
    const double MarkWidth = 18 + 4;
    /// <summary>The room for a tool's character after the mark, and the space after it.</summary>
    const double FaceWidth = 20, FaceGap = 4;
    /// <summary>Where a row's grey text ends, from the row's start, in a menu as wide as <see cref="MenuWidth"/>.</summary>
    const double StateRight = MenuWidth - 2 * 1 - 2 * (Inset - 1) - ChevronWidth;

    /// <summary>
    /// A session row's name, cut with "…" to end before its state (<see cref="MenuRowText.FittedName"/>): a long
    /// <c>folder · aiTitle</c> name would otherwise widen the menu up to <see cref="MaxMenuWidth"/>. Other rows as given.
    /// </summary>
    string SessionRowName(MenuEntry entry)
    {
        if (entry.Marker is null || entry.Shortcut is not { Length: > 0 } state) return entry.Text;
        var pixelsPerDip = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        double Width(string text) => new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
            new Typeface(Font, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal), 12, Brushes.Black,
            null, TextFormattingMode.Display, pixelsPerDip).WidthIncludingTrailingWhitespace;
        return MenuRowText.FittedName(entry.Text, StateRight, Gutter + MarkWidth + (entry.Face is null ? 0 : FaceWidth + FaceGap), Width(state), Width);
    }

    /// <summary>The mark, then the session's tool as its small character, in whole pixels.</summary>
    StackPanel WithFace(FrameworkElement mark, ImageSource face)
    {
        var scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        var pixel = SpritePixel.Physical(1, scale) / scale;
        var image = new Image { Source = face, Width = face.Width * pixel, Height = face.Height * pixel, Stretch = Stretch.Fill };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.NearestNeighbor);
        mark.VerticalAlignment = VerticalAlignment.Center;
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(mark);
        row.Children.Add(new Grid { Width = FaceWidth, Margin = new Thickness(0, 0, FaceGap, 0), Children = { image } });
        return row;
    }

    static UIElement Cell(FrameworkElement element, int column)
    {
        element.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(element, column);
        return element;
    }

    /// <summary>The Mac's SessionMarkerImage (18 × 12, then a space): an orange dot, three grey dots that hop, or the hook warning's red dot.</summary>
    FrameworkElement? Mark(MenuEntry entry)
    {
        Brush? dot = entry.Dot is { } d ? MenuTheme.Dot(d) : entry.Marker == SessionMarker.WaitingOnYou ? MenuTheme.ClawdOrange : null;
        if (dot is null && entry.Marker is null) return null;
        var canvas = new Canvas { Width = 18, Height = 12, Margin = new Thickness(0, 0, 4, 0) };
        if (dot is not null)
        {
            var e = new Ellipse { Width = 7, Height = 7, Fill = dot };
            Canvas.SetLeft(e, 2);
            Canvas.SetTop(e, 2.5);
            canvas.Children.Add(e);
        }
        else if (entry.Marker == SessionMarker.Working)
        {
            var dots = new Ellipse[3];
            for (var i = 0; i < 3; i++)
            {
                dots[i] = new Ellipse { Width = DotSize, Height = DotSize, Fill = theme.Secondary };
                Canvas.SetLeft(dots[i], 1 + i * 6);
                canvas.Children.Add(dots[i]);
            }
            Lift(dots, TypingDots.Lifts(0));
            workingDots.Add(dots);
        }
        return canvas;
    }

    const double DotSize = 3.5;

    /// <summary>The Mac draws from the bottom: resting 3 up, lifted <c>lift</c> more.</summary>
    static void Lift(Ellipse[] dots, IReadOnlyList<double> lifts)
    {
        for (var i = 0; i < dots.Length; i++) Canvas.SetTop(dots[i], 12 - 3 - lifts[i] - DotSize);
    }

    /// <summary>While the menu is open the working dots hop in turn; still when Windows' animations are off.</summary>
    void StartAnimating()
    {
        if (workingDots.Count == 0 || !Win32.AnimationsEnabled()) return;
        var start = DateTime.UtcNow;
        wave = new DispatcherTimer(TimeSpan.FromSeconds(1.0 / 30), DispatcherPriority.Render, (_, _) =>
        {
            var lifts = TypingDots.Lifts((DateTime.UtcNow - start).TotalSeconds);
            foreach (var dots in workingDots) Lift(dots, lifts);
        }, Dispatcher);
        wave.Start();
    }

    // MARK: selection, mouse and keyboard

    void Select(Row? row)
    {
        if (selected == row) return;
        if (selected is not null) selected.View.Background = Brushes.Transparent;
        selected = row;
        if (row is not null) row.View.Background = theme.Hover;
    }

    void Hovered(Row row)
    {
        Select(row);
        hover.Stop();
        if (submenuRow != row) hover.Start();
    }

    /// <summary>300 ms on a row: open its submenu, or close the one that belongs to another row.</summary>
    void HoverSettled()
    {
        hover.Stop();
        if (closing || selected is null || submenuRow == selected) return;
        if (selected.Entry.Children is not null) OpenSubmenu(selected, focus: false);
        else CloseSubmenu();
    }

    void OpenSubmenu(Row row, bool focus)
    {
        if (submenuRow == row && submenu is not null)
        {
            if (focus) submenu.EnterByKeyboard();
            return;
        }
        CloseSubmenu();
        var topLeft = row.View.PointToScreen(new Point(0, 0));
        var bottomRight = row.View.PointToScreen(new Point(row.View.ActualWidth, row.View.ActualHeight));
        var child = new MenuWindow(row.Entry.Children!, RectD.FromEdges(topLeft.X, topLeft.Y, bottomRight.X, bottomRight.Y), theme, this);
        submenu = child;
        submenuRow = row;
        child.Open(focus: false);
        if (focus) child.EnterByKeyboard();
    }

    void EnterByKeyboard()
    {
        BringForward();
        if (rows.Count > 0) Select(rows[0]);
    }

    void Pick(Row row, bool byKeyboard)
    {
        if (closing || !row.Entry.Enabled) return;
        if (row.Entry.Children is not null)
        {
            Select(row);
            OpenSubmenu(row, focus: byKeyboard);
            return;
        }
        if (row.Entry.Action is not { } action) return;
        var dispatcher = Dispatcher;
        CloseAll();
        dispatcher.BeginInvoke(action);
    }

    void KeyPressed(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Down:
                Move(+1);
                break;
            case Key.Up:
                Move(-1);
                break;
            case Key.Enter or Key.Space:
                if (selected is not null) Pick(selected, byKeyboard: true);
                break;
            case Key.Right:
                if (selected?.Entry.Children is not null) OpenSubmenu(selected, focus: true);
                break;
            case Key.Left when parent is not null:
                BackToParent();
                break;
            case Key.Escape:
                if (parent is not null) BackToParent();
                else if (MenuClosePolicy.ShouldClose(DateTime.UtcNow - openedAt, false, false, escape: true)) CloseAll();
                break;
            default:
                return;
        }
        e.Handled = true;
    }

    void BackToParent() => parent!.CloseSubmenu();

    /// <summary>
    /// Closes the open submenu. If it has the keyboard, this window takes it back first: otherwise Windows would hand
    /// activation to some other app's window, and the menu would close as if the user had switched apps.
    /// </summary>
    void CloseSubmenu()
    {
        if (submenu is not { } child) return;
        if (!IsActive && Win32.IsOurs(Win32.GetForegroundWindow())) BringForward();
        child.Close();
    }

    void Move(int step)
    {
        if (rows.Count == 0) return;
        var index = selected is null ? (step > 0 ? -1 : rows.Count) : rows.IndexOf(selected);
        var next = rows[((index + step) % rows.Count + rows.Count) % rows.Count];
        Select(next);
        // Moving off the row whose submenu is open closes it, like Windows' menus.
        if (submenuRow is not null && submenuRow != next) CloseSubmenu();
    }

    sealed record Row(MenuEntry Entry, Border View);
}
