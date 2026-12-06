using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Pinch.App.Native;

namespace Pinch.App.Menu;

/// <summary>
/// Opens the menu so it stays open. The widget is a child of Explorer's taskbar, so a click on it makes the taskbar
/// the active window right after the click; a menu opened during that click loses the mouse and the keyboard to the
/// taskbar and closes at once. So the menu opens a moment after the click, from an invisible window of Pinch's own
/// that comes to the front first (the usual way for tray menus), and closes only on Esc, a pick, or a click elsewhere.
/// </summary>
public sealed class MenuHost : IDisposable
{
    static readonly TimeSpan AfterClick = TimeSpan.FromMilliseconds(120);
    readonly Window owner;
    readonly Dispatcher dispatcher;
    ContextMenu? open;

    public MenuHost(Dispatcher dispatcher)
    {
        this.dispatcher = dispatcher;
        owner = new Window
        {
            WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Transparent, ShowInTaskbar = false,
            Width = 1, Height = 1, Topmost = true, ShowActivated = true, Title = "Pinch menu", ResizeMode = ResizeMode.NoResize,
        };
        owner.SourceInitialized += (_, _) =>
        {
            var h = new WindowInteropHelper(owner).Handle;
            Win32.SetExStyle(h, Win32.ExStyle(h) | Win32.WS_EX_TOOLWINDOW);
        };
    }

    public bool IsOpen => open?.IsOpen == true;

    /// <summary>Opens the menu above <paramref name="anchor"/>, or at the pointer (tray icon). A click while it is open closes it.</summary>
    public void Open(Func<ContextMenu> build, UIElement anchor, bool atPointer)
    {
        if (IsOpen)
        {
            open!.IsOpen = false;
            return;
        }
        var timer = new DispatcherTimer(DispatcherPriority.Input, dispatcher) { Interval = AfterClick };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            Show(build(), anchor, atPointer);
        };
        timer.Start();
    }

    void Show(ContextMenu menu, UIElement anchor, bool atPointer)
    {
        if (Win32.GetCursorPos(out var cursor))
        {
            var handle = new WindowInteropHelper(owner).EnsureHandle();
            Win32.SetWindowPos(handle, Win32.HWND_TOPMOST, cursor.X, cursor.Y, 1, 1, Win32.SWP_NOACTIVATE);
        }
        owner.Show();
        owner.Activate();
        Win32Focus.Bring(new WindowInteropHelper(owner).Handle);

        menu.PlacementTarget = anchor;
        menu.Placement = atPointer ? PlacementMode.MousePoint : PlacementMode.Top;
        menu.StaysOpen = false;
        var opened = DateTime.UtcNow;
        menu.Opened += (_, _) =>
        {
            if (PresentationSource.FromVisual(menu) is HwndSource source) Win32Focus.Bring(source.Handle);
            menu.Focus();
        };
        menu.Closed += (_, _) =>
        {
            var shown = DateTime.UtcNow - opened;
            if (shown < TimeSpan.FromMilliseconds(500)) Log.Write($"menu closed after {shown.TotalMilliseconds:0} ms (foreground {Win32.GetForegroundWindow()})");
            owner.Hide();
            if (ReferenceEquals(open, menu)) open = null;
        };
        open = menu;
        menu.IsOpen = true;
    }

    public void Dispose()
    {
        if (open is not null) open.IsOpen = false;
        owner.Close();
    }
}
