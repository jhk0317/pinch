using System.Runtime.InteropServices;

namespace Pinch.App.Native;

/// <summary>
/// Brings one of Pinch's windows to the front right after the user clicked Pinch (the widget or the tray icon),
/// which Windows allows because that click was the last input. Used for the menu so Esc and the arrow keys work.
/// </summary>
public static partial class Win32Focus
{
    public static void Bring(IntPtr window) => SetForegroundWindow(window);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetForegroundWindow(IntPtr window);
}
