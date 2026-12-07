using System.Runtime.InteropServices;
using System.Windows.Interop;
using Pinch.Core;

namespace Pinch.App;

/// <summary>
/// The system-wide shortcut (Mac <c>GlobalHotKey.swift</c>, Windows spec §5.6): <c>RegisterHotKey</c> on a hidden
/// message window, so no hook or extra permission is needed. Registered for this process only; Windows frees it when
/// the window goes or the process ends.
/// </summary>
public sealed partial class GlobalHotKey : IDisposable
{
    const int WmHotKey = 0x0312;
    const int Id = 1;

    readonly HwndSource source;
    bool registered;

    /// <summary>The shortcut was pressed (on the UI thread).</summary>
    public event Action? Pressed;

    public GlobalHotKey()
    {
        source = new HwndSource(new HwndSourceParameters("PinchHotKey") { Width = 0, Height = 0, WindowStyle = 0, ParentWindow = new IntPtr(-3) });
        source.AddHook(Hook);
    }

    /// <summary>Replaces the current shortcut. True for <c>Off</c>; false when Windows refused it (another app owns the combination).</summary>
    public bool Register(HotKeyChoice choice)
    {
        Unregister();
        if (HotKeys.For(choice) is not { } key) return true;
        registered = RegisterHotKey(source.Handle, Id, key.Modifiers, key.VirtualKey);
        if (!registered) Log.Write($"hotkey {key.Label} refused: error {Marshal.GetLastPInvokeError()}");
        return registered;
    }

    public void Unregister()
    {
        if (registered) UnregisterHotKey(source.Handle, Id);
        registered = false;
    }

    IntPtr Hook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WmHotKey && (int)wParam == Id)
        {
            handled = true;
            Pressed?.Invoke();
        }
        return IntPtr.Zero;
    }

    public void Dispose()
    {
        Unregister();
        source.Dispose();
    }

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool RegisterHotKey(IntPtr window, int id, uint modifiers, uint virtualKey);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool UnregisterHotKey(IntPtr window, int id);
}
