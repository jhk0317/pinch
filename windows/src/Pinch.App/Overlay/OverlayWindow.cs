using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using Pinch.App.Native;
using Pinch.Core;

namespace Pinch.App.Overlay;

/// <summary>
/// A transparent, borderless, top-most window that never takes focus (Windows spec §5.2): Clawd and the bubble
/// live here while out. Clicks pass through (<c>WS_EX_TRANSPARENT</c>) except while the pointer is over Clawd or
/// the bubble.
/// </summary>
public sealed class OverlayWindow : Window
{
    public Canvas Stage { get; } = new() { Background = Brushes.Transparent };
    bool clickThrough = true;

    public OverlayWindow()
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        Focusable = false;
        Title = "Pinch";
        Content = Stage;
        UseLayoutRounding = true;
        SourceInitialized += (_, _) =>
        {
            var handle = Handle;
            Win32.SetExStyle(handle, Win32.ExStyle(handle) | Win32.WS_EX_NOACTIVATE | Win32.WS_EX_TOOLWINDOW | Win32.WS_EX_TRANSPARENT);
        };
    }

    public IntPtr Handle => new WindowInteropHelper(this).EnsureHandle();

    public double Scale => VisualTreeHelper.GetDpi(this).DpiScaleX;

    /// <summary>Places the window over a rectangle in physical screen pixels, above everything (the taskbar too).</summary>
    public void Place(RectD physical)
    {
        var h = Handle;
        Win32.SetWindowPos(h, Win32.HWND_TOPMOST, (int)Math.Round(physical.X), (int)Math.Round(physical.Y),
            (int)Math.Round(physical.Width), (int)Math.Round(physical.Height), Win32.SWP_NOACTIVATE);
    }

    public void ShowFront()
    {
        if (!IsVisible) Show();
        Win32.SetWindowPos(Handle, Win32.HWND_TOPMOST, 0, 0, 0, 0, Win32.SWP_NOMOVE | Win32.SWP_NOSIZE | Win32.SWP_NOACTIVATE | Win32.SWP_SHOWWINDOW);
    }

    /// <summary>Clicks reach the window only while the pointer is over Clawd or the bubble.</summary>
    public bool ClickThrough
    {
        get => clickThrough;
        set
        {
            if (value == clickThrough) return;
            clickThrough = value;
            var h = Handle;
            var style = Win32.ExStyle(h);
            Win32.SetExStyle(h, value ? style | Win32.WS_EX_TRANSPARENT : style & ~Win32.WS_EX_TRANSPARENT);
        }
    }
}
