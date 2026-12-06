using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Threading;
using Pinch.Core;

namespace Pinch.App;

/// <summary>Calls back on the UI thread soon after something lands in the events folder (several files → one call).</summary>
public sealed class SpoolWatcher : IDisposable
{
    readonly FileSystemWatcher watcher;
    readonly Dispatcher dispatcher;
    readonly Action changed;
    int queued;

    public SpoolWatcher(string directory, Dispatcher dispatcher, Action changed)
    {
        this.dispatcher = dispatcher;
        this.changed = changed;
        Directory.CreateDirectory(directory);
        watcher = new FileSystemWatcher(directory, "*.json") { NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite };
        watcher.Created += (_, _) => Queue();
        watcher.Renamed += (_, _) => Queue();
        watcher.Error += (_, e) => Log.Write("spool watcher: " + e.GetException().Message);
        watcher.EnableRaisingEvents = true;
    }

    void Queue()
    {
        if (Interlocked.Exchange(ref queued, 1) == 1) return;
        dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            Interlocked.Exchange(ref queued, 0);
            changed();
        });
    }

    public void Dispose() => watcher.Dispose();
}

/// <summary>Whether the session's <c>claude</c> process still runs (the Mac's <c>isAlive</c>).</summary>
public static class ProcessLiveness
{
    public static bool IsAlive(int pid)
    {
        if (pid <= 0) return false;
        try
        {
            using var process = Process.GetProcessById(pid);
            return !process.HasExited;
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return false;
        }
    }
}

/// <summary>Claude Code's settings file Pinch checks: <c>NOTIFIER_CLAUDE_SETTINGS</c> (development copies), else the user's.</summary>
public static class ClaudeSettings
{
    public static string Path(IReadOnlyDictionary<string, string> env)
    {
        if (env.TryGetValue("NOTIFIER_CLAUDE_SETTINGS", out var custom) && custom.Length > 0) return custom;
        var home = env.GetValueOrDefault("USERPROFILE") ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return ClaudeConfig.SettingsPath(env.GetValueOrDefault("CLAUDE_CONFIG_DIR"), home);
    }

    /// <summary>The file's text, or null when it doesn't exist or can't be read (read only, never written here).</summary>
    public static string? Read(string path)
    {
        try { return File.Exists(path) ? File.ReadAllText(path) : null; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }
}

/// <summary>
/// Screens on and off (<c>GUID_CONSOLE_DISPLAY_STATE</c>): nothing animates while they are off (Mac spec §5.9). Also the
/// session locking and unlocking (<c>WM_WTSSESSION_CHANGE</c>): no automatic <c>/usage</c> runs while locked (§5.11).
/// </summary>
public sealed partial class PowerWatcher : IDisposable
{
    static Guid ConsoleDisplayState = new("6FE69556-704A-47A0-8F24-C28D936FDA47");
    const int WmPowerBroadcast = 0x0218;
    const int PbtPowerSettingChange = 0x8013;
    const int WmWtsSessionChange = 0x02B1;
    const int WtsSessionLock = 7, WtsSessionUnlock = 8;
    const int NotifyForThisSession = 0;

    readonly HwndSource source;
    readonly IntPtr registration;
    readonly bool sessionRegistered;

    public event Action<bool>? ScreensAsleepChanged;
    /// <summary>True when the session locked, false when it unlocked.</summary>
    public event Action<bool>? LockedChanged;

    public PowerWatcher()
    {
        source = new HwndSource(new HwndSourceParameters("PinchPower") { Width = 0, Height = 0, WindowStyle = 0, ParentWindow = new IntPtr(-3) });
        source.AddHook(Hook);
        registration = RegisterPowerSettingNotification(source.Handle, ref ConsoleDisplayState, 0);
        sessionRegistered = WTSRegisterSessionNotification(source.Handle, NotifyForThisSession);
        if (!sessionRegistered) Log.Write("no lock notifications: error " + Marshal.GetLastPInvokeError());
    }

    IntPtr Hook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WmPowerBroadcast && wParam == PbtPowerSettingChange && lParam != IntPtr.Zero)
        {
            // POWERBROADCAST_SETTING: GUID (16 bytes), DataLength (4), Data (DWORD: 0 off, 1 on, 2 dimmed).
            var state = Marshal.ReadInt32(lParam, 20);
            ScreensAsleepChanged?.Invoke(state == 0);
        }
        else if (msg == WmWtsSessionChange && (int)wParam is WtsSessionLock or WtsSessionUnlock)
        {
            LockedChanged?.Invoke((int)wParam == WtsSessionLock);
        }
        return IntPtr.Zero;
    }

    public void Dispose()
    {
        if (registration != IntPtr.Zero) UnregisterPowerSettingNotification(registration);
        if (sessionRegistered) WTSUnRegisterSessionNotification(source.Handle);
        source.Dispose();
    }

    [LibraryImport("user32.dll", SetLastError = true)]
    private static partial IntPtr RegisterPowerSettingNotification(IntPtr recipient, ref Guid powerSettingGuid, int flags);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool UnregisterPowerSettingNotification(IntPtr handle);

    [LibraryImport("wtsapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool WTSRegisterSessionNotification(IntPtr window, int flags);

    [LibraryImport("wtsapi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool WTSUnRegisterSessionNotification(IntPtr window);
}
