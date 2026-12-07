using System.Runtime.InteropServices;

namespace Pinch.App.Native;

[StructLayout(LayoutKind.Sequential)]
public struct RECT
{
    public int Left, Top, Right, Bottom;
    public readonly int Width => Right - Left;
    public readonly int Height => Bottom - Top;
    public override readonly string ToString() => $"({Left},{Top})-({Right},{Bottom})";
}

[StructLayout(LayoutKind.Sequential)]
public struct POINT
{
    public int X, Y;
}

[StructLayout(LayoutKind.Sequential)]
public struct MONITORINFO
{
    public int Size;
    public RECT Monitor;
    public RECT Work;
    public int Flags;
}

[StructLayout(LayoutKind.Sequential)]
public struct APPBARDATA
{
    public int Size;
    public IntPtr Window;
    public int CallbackMessage;
    public int Edge;
    public RECT Rect;
    public IntPtr Param;
}

/// <summary>The Win32 calls the Windows app needs (AOT-safe source-generated P/Invoke).</summary>
public static partial class Win32
{
    public const int GWL_STYLE = -16;
    public const int GWL_EXSTYLE = -20;
    public const long WS_CHILD = 0x40000000;
    public const long WS_POPUP = 0x80000000;
    public const long WS_VISIBLE = 0x10000000;
    public const long WS_CLIPSIBLINGS = 0x04000000;
    public const long WS_EX_TOOLWINDOW = 0x00000080;
    public const long WS_EX_TOPMOST = 0x00000008;
    public const long WS_EX_NOACTIVATE = 0x08000000;
    public const long WS_EX_TRANSPARENT = 0x00000020;
    public const long WS_EX_LAYERED = 0x00080000;
    public static readonly IntPtr HWND_TOP = IntPtr.Zero;
    public static readonly IntPtr HWND_TOPMOST = new(-1);
    public const uint SWP_NOSIZE = 0x0001, SWP_NOMOVE = 0x0002, SWP_NOZORDER = 0x0004, SWP_NOACTIVATE = 0x0010,
        SWP_SHOWWINDOW = 0x0040, SWP_HIDEWINDOW = 0x0080, SWP_FRAMECHANGED = 0x0020;
    public const uint GA_ROOT = 2;
    public const int MONITOR_DEFAULTTONEAREST = 2;
    public const int ABM_GETSTATE = 4, ABM_GETTASKBARPOS = 5;
    public const int ABS_AUTOHIDE = 1;
    public const int ABE_LEFT = 0, ABE_TOP = 1, ABE_RIGHT = 2, ABE_BOTTOM = 3;
    public const int QUNS_BUSY = 2, QUNS_RUNNING_D3D_FULL_SCREEN = 3, QUNS_PRESENTATION_MODE = 4;
    public const uint SPI_GETCLIENTAREAANIMATION = 0x1042;

    [LibraryImport("user32.dll", EntryPoint = "FindWindowW", StringMarshalling = StringMarshalling.Utf16)]
    public static partial IntPtr FindWindow(string? className, string? windowName);

    [LibraryImport("user32.dll", EntryPoint = "FindWindowExW", StringMarshalling = StringMarshalling.Utf16)]
    public static partial IntPtr FindWindowEx(IntPtr parent, IntPtr childAfter, string? className, string? windowName);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool GetWindowRect(IntPtr window, out RECT rect);

    [LibraryImport("user32.dll", SetLastError = true)]
    public static partial IntPtr SetParent(IntPtr child, IntPtr newParent);

    [LibraryImport("user32.dll")]
    public static partial IntPtr GetParent(IntPtr window);

    [LibraryImport("user32.dll")]
    public static partial IntPtr GetAncestor(IntPtr window, uint flags);

    public const uint GW_HWNDNEXT = 2, GW_CHILD = 5;

    [LibraryImport("user32.dll")]
    public static partial IntPtr GetWindow(IntPtr window, uint command);

    [LibraryImport("user32.dll")]
    public static partial uint GetWindowThreadProcessId(IntPtr window, out uint processId);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool IsWindow(IntPtr window);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool IsWindowVisible(IntPtr window);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool SetWindowPos(IntPtr window, IntPtr insertAfter, int x, int y, int cx, int cy, uint flags);

    [LibraryImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    public static partial IntPtr GetWindowLongPtr(IntPtr window, int index);

    [LibraryImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    public static partial IntPtr SetWindowLongPtr(IntPtr window, int index, IntPtr value);

    [LibraryImport("user32.dll")]
    public static partial uint GetDpiForWindow(IntPtr window);

    [LibraryImport("user32.dll")]
    public static partial IntPtr WindowFromPoint(POINT point);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool GetCursorPos(out POINT point);

    [LibraryImport("user32.dll")]
    public static partial IntPtr MonitorFromPoint(POINT point, int flags);

    [LibraryImport("user32.dll")]
    public static partial IntPtr MonitorFromWindow(IntPtr window, int flags);

    [LibraryImport("user32.dll", EntryPoint = "GetMonitorInfoW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool GetMonitorInfo(IntPtr monitor, ref MONITORINFO info);

    [LibraryImport("user32.dll")]
    public static partial IntPtr GetForegroundWindow();

    public const int VK_LBUTTON = 0x01, VK_RBUTTON = 0x02, VK_MBUTTON = 0x04, VK_ESCAPE = 0x1B;

    [LibraryImport("user32.dll")]
    public static partial short GetAsyncKeyState(int key);

    public static bool ButtonDown(int key) => (GetAsyncKeyState(key) & 0x8000) != 0;

    /// <summary>The process that owns the window under a screen point.</summary>
    public static uint ProcessAt(POINT point)
    {
        var window = WindowFromPoint(point);
        GetWindowThreadProcessId(window, out var process);
        return process;
    }

    /// <summary>A window belongs to this process (one of Pinch's windows, the taskbar widget included).</summary>
    public static bool IsOurs(IntPtr window)
    {
        if (window == IntPtr.Zero) return false;
        GetWindowThreadProcessId(window, out var process);
        return process == (uint)Environment.ProcessId;
    }

    /// <summary>The window is part of a taskbar (its top-level window is <c>Shell_TrayWnd</c> or <c>Shell_SecondaryTrayWnd</c>).</summary>
    public static unsafe bool IsTaskbar(IntPtr window)
    {
        if (window == IntPtr.Zero) return false;
        var root = GetAncestor(window, GA_ROOT);
        var name = stackalloc char[64];
        var length = GetClassName(root == IntPtr.Zero ? window : root, name, 64);
        var cls = new ReadOnlySpan<char>(name, Math.Max(0, length));
        return cls.SequenceEqual("Shell_TrayWnd") || cls.SequenceEqual("Shell_SecondaryTrayWnd");
    }

    [LibraryImport("user32.dll", EntryPoint = "GetClassNameW")]
    private static unsafe partial int GetClassName(IntPtr window, char* name, int max);

    [LibraryImport("user32.dll", EntryPoint = "SystemParametersInfoW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool SystemParametersInfo(uint action, uint param, out int value, uint winIni);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool DestroyIcon(IntPtr icon);

    [LibraryImport("shell32.dll")]
    public static partial nuint SHAppBarMessage(int message, ref APPBARDATA data);

    [LibraryImport("shell32.dll")]
    public static partial int SHQueryUserNotificationState(out int state);

    [LibraryImport("shcore.dll")]
    public static partial int GetDpiForMonitor(IntPtr monitor, int type, out uint dpiX, out uint dpiY);

    public static long Style(IntPtr window) => GetWindowLongPtr(window, GWL_STYLE).ToInt64();
    public static long ExStyle(IntPtr window) => GetWindowLongPtr(window, GWL_EXSTYLE).ToInt64();
    public static void SetStyle(IntPtr window, long style) => SetWindowLongPtr(window, GWL_STYLE, new IntPtr(style));
    public static void SetExStyle(IntPtr window, long style) => SetWindowLongPtr(window, GWL_EXSTYLE, new IntPtr(style));

    /// <summary>Windows' "show animations" setting; false means the user asked for less motion.</summary>
    public static bool AnimationsEnabled() => !SystemParametersInfo(SPI_GETCLIENTAREAANIMATION, 0, out var on, 0) || on != 0;

    public static MONITORINFO MonitorInfo(IntPtr monitor)
    {
        var info = new MONITORINFO { Size = Marshal.SizeOf<MONITORINFO>() };
        GetMonitorInfo(monitor, ref info);
        return info;
    }

    public static double MonitorScale(IntPtr monitor) => GetDpiForMonitor(monitor, 0, out var dpi, out _) == 0 ? dpi / 96.0 : 1.0;
}
