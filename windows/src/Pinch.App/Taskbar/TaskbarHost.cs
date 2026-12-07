using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using Pinch.App.Native;
using Pinch.Core;

namespace Pinch.App.Taskbar;

public enum HostMode { None, Attached, Floating }

/// <summary>
/// Puts the widget just left of the notification area (Windows spec §5.1): as a child window of the taskbar
/// (it then moves, hides and shows with the taskbar), or, when that doesn't work, as a top-most tool window at the
/// same spot, hidden while a full-screen window or an auto-hidden taskbar would make it float over things.
/// Explorer restarting destroys the child; the host notices within a second and builds it again.
/// </summary>
public sealed class TaskbarHost : IDisposable
{
    const double RightMargin = 4;
    readonly WidgetView view;
    readonly Dispatcher dispatcher;
    readonly DispatcherTimer timer;
    HwndSource? source;
    TaskbarInfo? info;
    bool locating;
    bool forceFloating;
    DateTime lastLocate = DateTime.MinValue;
    string? lastSignature;
    bool walkTimed;
    string? lastLogged;
    TaskbarStyle style;

    public HostMode Mode { get; private set; }
    /// <summary>The widget would be wider than the room: the form must shrink (the controller re-measures).</summary>
    public double FreeWidth => info?.FreeWidth is { } free ? free - RightMargin : double.PositiveInfinity;
    public event Action? Located;

    public TaskbarHost(WidgetView view, Dispatcher dispatcher)
    {
        this.view = view;
        this.dispatcher = dispatcher;
        timer = new DispatcherTimer(TimeSpan.FromSeconds(1), DispatcherPriority.Background, (_, _) => Check(), dispatcher);
    }

    public void Start()
    {
        forceFloating = Environment.GetEnvironmentVariable("PINCH_WIDGET_FLOATING") == "1";
        Locate();
        timer.Start();
    }

    /// <summary>The taskbar style; "tray icon only" takes the widget out of the taskbar, the others put it back.</summary>
    public void SetStyle(TaskbarStyle next)
    {
        var placementChanged = info is { } found
            && WidgetLayout.Placement((TaskbarEdge)found.Edge, style) != WidgetLayout.Placement((TaskbarEdge)found.Edge, next);
        style = next;
        if (!placementChanged || info is null) return;
        Build(info);
        Located?.Invoke();
        Place();
    }

    /// <summary>The taskbar Clawd's rectangle on screen in physical pixels, when the widget shows.</summary>
    public RectD? ClawdScreenRect()
    {
        if (source is null || Mode == HostMode.None || !view.IsVisible) return null;
        try
        {
            var slot = view.ClawdSlot;
            var topLeft = slot.PointToScreen(new Point(0, 0));
            var bottomRight = slot.PointToScreen(new Point(slot.ActualWidth, slot.ActualHeight));
            return RectD.FromEdges(topLeft.X, topLeft.Y, bottomRight.X, bottomRight.Y);
        }
        catch (InvalidOperationException) { return null; }
    }

    void Check()
    {
        // Explorer restarted (new taskbar window) or our child went with the old one.
        var taskbar = Win32.FindWindow("Shell_TrayWnd", null);
        var stale = info is null || taskbar != info.Handle
            || (Mode != HostMode.None && (source is null || source.IsDisposed || !Win32.IsWindow(source.Handle)));
        // The UI Automation walk costs calls into Explorer: only when the cheap Win32 view moved, or every 30 s.
        if (stale || TaskbarRecheck.Due(lastSignature, TaskbarLocator.CheapSignature(), DateTime.UtcNow - lastLocate)) Locate();
        else if (Mode == HostMode.Floating) UpdateFloatingVisibility();
    }

    void Locate()
    {
        if (locating) return;
        locating = true;
        lastLocate = DateTime.UtcNow;
        lastSignature = TaskbarLocator.CheapSignature();
        var clock = System.Diagnostics.Stopwatch.StartNew();
        Task.Run(TaskbarLocator.Find).ContinueWith(t =>
        {
            locating = false;
            if (!walkTimed)
            {
                walkTimed = true;
                Log.Write($"taskbar walk took {clock.ElapsedMilliseconds} ms");
            }
            var found = t.IsCompletedSuccessfully ? t.Result : null;
            if (found is null)
            {
                LogOnce("no taskbar found");
                return;
            }
            var rebuild = info is null || found.Handle != info.Handle || found.Edge != info.Edge
                || (Mode != HostMode.None && (source is null || source.IsDisposed || !Win32.IsWindow(source.Handle)))
                || (Mode == HostMode.None && WidgetLayout.Placement((TaskbarEdge)found.Edge, style) != WidgetPlacement.TrayOnly);
            info = found;
            if (rebuild) Build(found);
            Located?.Invoke();
            Place();
        }, TaskScheduler.FromCurrentSynchronizationContext());
    }

    /// <summary>Re-places after the content changed width.</summary>
    public void Place()
    {
        if (info is null || source is null || source.IsDisposed) return;
        view.Measure(new Size(double.PositiveInfinity, info.Bounds.Height / info.Scale));
        var widthPx = (int)Math.Ceiling(view.DesiredSize.Width * info.Scale);
        var heightPx = info.Bounds.Height;
        view.Height = heightPx / info.Scale;
        var screenX = info.NotifyLeft - widthPx - (int)Math.Round(RightMargin * info.Scale);
        if (Mode == HostMode.Attached)
        {
            Win32.SetWindowPos(source.Handle, Win32.HWND_TOP, screenX - info.Bounds.Left, 0, widthPx, heightPx, Win32.SWP_NOACTIVATE | Win32.SWP_SHOWWINDOW);
        }
        else
        {
            Win32.SetWindowPos(source.Handle, Win32.HWND_TOPMOST, screenX, info.Bounds.Top, widthPx, heightPx, Win32.SWP_NOACTIVATE);
            UpdateFloatingVisibility();
        }
        LogOnce($"widget {Mode} at x {screenX}, {widthPx}×{heightPx} px (notification area from {info.Source}, free {info.FreeWidth:0} DIP, scale {info.Scale})");
    }

    void Build(TaskbarInfo found)
    {
        DisposeSource();
        Mode = HostMode.None;
        var placement = WidgetLayout.Placement((TaskbarEdge)found.Edge, style);
        if (placement == WidgetPlacement.TrayOnly)
        {
            // A side taskbar (Windows 10), where a horizontal widget doesn't fit, or the "tray icon only" style:
            // the tray icon is the way in, and Clawd jumps from the screen's corner.
            LogOnce(style == TaskbarStyle.TrayOnly ? "tray icon only (style): no widget" : "taskbar on the side: no widget, tray icon only");
            return;
        }
        if (!forceFloating && placement == WidgetPlacement.Attach)
        {
            try
            {
                source = Create(new HwndSourceParameters("PinchWidget")
                {
                    ParentWindow = found.Handle,
                    WindowStyle = unchecked((int)(Win32.WS_CHILD | Win32.WS_VISIBLE | Win32.WS_CLIPSIBLINGS)),
                    UsesPerPixelTransparency = true,
                    PositionX = 0, PositionY = 0, Width = 1, Height = found.Bounds.Height,
                });
                if (Win32.GetParent(source.Handle) == found.Handle)
                {
                    Mode = HostMode.Attached;
                    return;
                }
                LogOnce("the taskbar did not take the widget as a child; floating instead");
            }
            catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or ArgumentException)
            {
                LogOnce("attaching to the taskbar failed (" + e.Message + "); floating instead");
            }
            DisposeSource();
        }
        source = Create(new HwndSourceParameters("PinchWidget")
        {
            WindowStyle = unchecked((int)(Win32.WS_POPUP | Win32.WS_VISIBLE)),
            ExtendedWindowStyle = (int)(Win32.WS_EX_TOOLWINDOW | Win32.WS_EX_NOACTIVATE | Win32.WS_EX_TOPMOST),
            UsesPerPixelTransparency = true,
            PositionX = found.NotifyLeft - 1, PositionY = found.Bounds.Top, Width = 1, Height = found.Bounds.Height,
        });
        Mode = HostMode.Floating;
    }

    HwndSource Create(HwndSourceParameters parameters)
    {
        var created = new HwndSource(parameters) { RootVisual = view, SizeToContent = SizeToContent.Manual };
        created.Disposed += (_, _) =>
        {
            if (ReferenceEquals(source, created)) dispatcher.BeginInvoke(Locate);
        };
        return created;
    }

    /// <summary>A floating widget hides while a full-screen window is up (the taskbar does too) and with an auto-hidden taskbar.</summary>
    void UpdateFloatingVisibility()
    {
        if (source is null || info is null) return;
        var busy = Win32.SHQueryUserNotificationState(out var state) == 0 && state is Win32.QUNS_BUSY or Win32.QUNS_RUNNING_D3D_FULL_SCREEN or Win32.QUNS_PRESENTATION_MODE;
        var show = !busy && !info.AutoHide;
        Win32.SetWindowPos(source.Handle, Win32.HWND_TOPMOST, 0, 0, 0, 0,
            Win32.SWP_NOMOVE | Win32.SWP_NOSIZE | Win32.SWP_NOACTIVATE | (show ? Win32.SWP_SHOWWINDOW : Win32.SWP_HIDEWINDOW));
    }

    void LogOnce(string message)
    {
        if (message == lastLogged) return;
        lastLogged = message;
        Log.Write(message);
    }

    void DisposeSource()
    {
        var old = source;
        source = null;
        if (old is null) return;
        if (!old.IsDisposed)
        {
            old.RootVisual = null;
            old.Dispose();
        }
    }

    public void Dispose()
    {
        timer.Stop();
        DisposeSource();
    }
}
