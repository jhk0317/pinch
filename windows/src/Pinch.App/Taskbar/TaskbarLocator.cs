using System.Windows.Automation;
using Pinch.App.Native;

namespace Pinch.App.Taskbar;

/// <summary>
/// Where the primary taskbar is and how much room it has, in physical pixels. <see cref="NotifyLeft"/> is the left
/// edge of the notification area (︿, system icons, clock); <see cref="AppsRight"/> the right edge of the last app
/// button. <see cref="Source"/> says how the notification area was found, for the log.
/// </summary>
public sealed record TaskbarInfo(IntPtr Handle, RECT Bounds, int NotifyLeft, int AppsRight, int Edge, bool AutoHide, double Scale, string Source)
{
    public bool AtBottom => Edge == Win32.ABE_BOTTOM;
    /// <summary>Room between the app buttons and the notification area, in DIPs.</summary>
    public double FreeWidth => Math.Max(0, NotifyLeft - AppsRight) / Scale;
}

public static class TaskbarLocator
{
    /// <summary>
    /// A cheap Win32 view of the taskbar (its rectangle and every visible child window's): when it changes, the
    /// expensive UI Automation walk in <see cref="Find"/> is due again (<see cref="TaskbarRecheck"/>).
    /// </summary>
    public static string CheapSignature()
    {
        var taskbar = Win32.FindWindow("Shell_TrayWnd", null);
        if (taskbar == IntPtr.Zero || !Win32.GetWindowRect(taskbar, out var bounds)) return "none";
        var parts = new List<string> { taskbar.ToString(), bounds.ToString() };
        var self = (uint)Environment.ProcessId;
        for (var child = Win32.GetWindow(taskbar, Win32.GW_CHILD); child != IntPtr.Zero; child = Win32.GetWindow(child, Win32.GW_HWNDNEXT))
        {
            Win32.GetWindowThreadProcessId(child, out var owner);
            if (owner == self || !Win32.IsWindowVisible(child) || !Win32.GetWindowRect(child, out var r)) continue;
            parts.Add(r.ToString());
        }
        return string.Join('|', parts);
    }

    /// <summary>Reads the taskbar (UI Automation walks it, so this can take ~100 ms: call it off the UI thread).</summary>
    public static TaskbarInfo? Find()
    {
        var taskbar = Win32.FindWindow("Shell_TrayWnd", null);
        if (taskbar == IntPtr.Zero || !Win32.GetWindowRect(taskbar, out var bounds) || bounds.Width <= 0) return null;
        var scale = Math.Max(1, Win32.GetDpiForWindow(taskbar)) / 96.0;
        var data = new APPBARDATA { Size = System.Runtime.InteropServices.Marshal.SizeOf<APPBARDATA>(), Window = taskbar };
        var autoHide = ((long)Win32.SHAppBarMessage(Win32.ABM_GETSTATE, ref data) & Win32.ABS_AUTOHIDE) != 0;
        data = new APPBARDATA { Size = System.Runtime.InteropServices.Marshal.SizeOf<APPBARDATA>(), Window = taskbar };
        var edge = Win32.SHAppBarMessage(Win32.ABM_GETTASKBARPOS, ref data) != 0 ? data.Edge : Win32.ABE_BOTTOM;

        int? notifyLeft = null;
        var source = "fallback";
        var tray = Win32.FindWindowEx(taskbar, IntPtr.Zero, "TrayNotifyWnd", null);
        if (tray != IntPtr.Zero && Win32.IsWindowVisible(tray) && Win32.GetWindowRect(tray, out var trayRect)
            && trayRect.Width > 0 && trayRect.Left > bounds.Left)
        {
            notifyLeft = trayRect.Left;
            source = "TrayNotifyWnd";
        }
        int appsRight = bounds.Left;
        try
        {
            var (trayLeft, apps) = Walk(AutomationElement.FromHandle(taskbar), bounds);
            if (notifyLeft is null && trayLeft is { } left)
            {
                notifyLeft = left;
                source = "UI Automation";
            }
            appsRight = Math.Max(appsRight, apps);
        }
        catch (Exception e) when (e is ElementNotAvailableException or InvalidOperationException or System.Runtime.InteropServices.COMException)
        {
            Log.Write("taskbar UI Automation failed: " + e.Message);
        }
        var right = notifyLeft ?? bounds.Right - (int)(320 * scale);
        // Other apps' taskbar widgets (child windows of the taskbar between the app buttons and the clock):
        // Pinch goes to their left instead of under them.
        if (OtherWidgetsLeft(taskbar, bounds, appsRight, right) is { } othersLeft && othersLeft < right)
        {
            right = othersLeft;
            source += " + other widgets";
        }
        return new TaskbarInfo(taskbar, bounds, right, appsRight, edge, autoHide, scale, source);
    }

    /// <summary>The left edge of the leftmost visible child window of the taskbar that belongs to another process and sits between the app buttons and the notification area.</summary>
    static int? OtherWidgetsLeft(IntPtr taskbar, RECT bounds, int appsRight, int notifyLeft)
    {
        var self = (uint)Environment.ProcessId;
        var explorer = Win32.GetWindowThreadProcessId(taskbar, out var explorerId) != 0 ? explorerId : 0;
        int? left = null;
        for (var child = Win32.GetWindow(taskbar, Win32.GW_CHILD); child != IntPtr.Zero; child = Win32.GetWindow(child, Win32.GW_HWNDNEXT))
        {
            if (!Win32.IsWindowVisible(child) || !Win32.GetWindowRect(child, out var r) || r.Width <= 0 || r.Height <= 0) continue;
            Win32.GetWindowThreadProcessId(child, out var owner);
            if (owner == self || owner == explorer) continue;
            if (r.Left < appsRight || r.Left >= notifyLeft + 8 || r.Top < bounds.Top - 1 || r.Bottom > bounds.Bottom + 1) continue;
            left = Math.Min(left ?? int.MaxValue, r.Left);
        }
        return left;
    }

    /// <summary>The leftmost system-tray element and the rightmost app button, from the taskbar's UI Automation tree.</summary>
    static (int? TrayLeft, int AppsRight) Walk(AutomationElement root, RECT bounds)
    {
        int? trayLeft = null;
        var appsRight = bounds.Left;
        var walker = TreeWalker.ControlViewWalker;
        var stack = new Stack<(AutomationElement Element, int Depth)>();
        stack.Push((root, 0));
        var visited = 0;
        while (stack.Count > 0 && visited < 600)
        {
            var (element, depth) = stack.Pop();
            visited++;
            string className;
            System.Windows.Rect rect;
            try
            {
                className = element.Current.ClassName ?? "";
                rect = element.Current.BoundingRectangle;
            }
            catch (ElementNotAvailableException) { continue; }
            if (!rect.IsEmpty && rect.Width > 0 && rect.Top >= bounds.Top - 1 && rect.Bottom <= bounds.Bottom + 1)
            {
                if (className.StartsWith("SystemTray.", StringComparison.Ordinal) && rect.Left > bounds.Left + bounds.Width / 2)
                    trayLeft = Math.Min(trayLeft ?? int.MaxValue, (int)rect.Left);
                // Windows 11 app buttons; Windows 10 buttons live under MSTaskListWClass.
                if (className == "Taskbar.TaskListButtonAutomationPeer" || className == "MSTaskListWClass" && depth > 0 && element.Current.ControlType == ControlType.Button)
                    appsRight = Math.Max(appsRight, (int)rect.Right);
            }
            if (depth >= 12) continue;
            for (var child = walker.GetFirstChild(element); child is not null; child = walker.GetNextSibling(child))
                stack.Push((child, depth + 1));
        }
        return (trayLeft, appsRight);
    }
}
