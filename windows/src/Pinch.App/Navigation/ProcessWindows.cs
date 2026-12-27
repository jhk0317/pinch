using System.IO;
using System.Runtime.InteropServices;
using Pinch.App.Native;

namespace Pinch.App.Navigation;

/// <summary>A visible top-level window: its handle, owning process, class and title.</summary>
public sealed record TopWindow(IntPtr Handle, int ProcessId, string ClassName, string Title);

/// <summary>
/// Processes and their windows: the parent chain (one Toolhelp snapshot), the visible top-level windows in z-order
/// (<c>EnumWindows</c>, front first), and bringing one window to the front.
/// </summary>
public static partial class ProcessWindows
{
    public const string ConsoleClass = "ConsoleWindowClass";
    public const string WindowsTerminalClass = "CASCADIA_HOSTING_WINDOW_CLASS";
    /// <summary>Electron's windows: VS Code, the Claude desktop app (and Chrome's own).</summary>
    public const string ElectronClass = "Chrome_WidgetWin_1";

    /// <summary>Every process: parent PID and executable name.</summary>
    public static unsafe Dictionary<int, (int Parent, string Name)> Snapshot()
    {
        var table = new Dictionary<int, (int, string)>();
        var handle = CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS, 0);
        if (handle == IntPtr.Zero || handle == new IntPtr(-1)) return table;
        try
        {
            var entry = new PROCESSENTRY32W { dwSize = (uint)sizeof(PROCESSENTRY32W) };
            for (var ok = Process32FirstW(handle, ref entry); ok; ok = Process32NextW(handle, ref entry))
                table[(int)entry.th32ProcessID] = ((int)entry.th32ParentProcessID, new string(entry.szExeFile));
        }
        finally { CloseHandle(handle); }
        return table;
    }

    /// <summary>The process and its ancestors, nearest first (at most <paramref name="maxDepth"/> levels up; stops at a reused or missing PID).</summary>
    public static List<int> SelfAndAncestors(int pid, Dictionary<int, (int Parent, string Name)>? table = null, int maxDepth = 10)
    {
        table ??= Snapshot();
        var chain = new List<int>();
        var current = pid;
        for (var depth = 0; depth <= maxDepth && table.TryGetValue(current, out var entry) && !chain.Contains(current); depth++)
        {
            chain.Add(current);
            if (entry.Parent == 0) break;
            current = entry.Parent;
        }
        return chain;
    }

    /// <summary>The executable name of a process ("WindowsTerminal.exe"), or null.</summary>
    public static string? ProcessName(int pid, Dictionary<int, (int Parent, string Name)>? table = null) =>
        (table ?? Snapshot()).TryGetValue(pid, out var entry) ? entry.Name : null;

    /// <summary>Visible, unowned top-level windows with a title (what Alt+Tab shows), front first.</summary>
    public static unsafe List<TopWindow> TopLevelWindows()
    {
        var handles = new List<IntPtr>();
        var gc = GCHandle.Alloc(handles);
        try { EnumWindows(&Collect, GCHandle.ToIntPtr(gc)); }
        finally { gc.Free(); }
        var windows = new List<TopWindow>();
        foreach (var window in handles)
        {
            if (!Win32.IsWindowVisible(window) || Win32.GetWindow(window, GW_OWNER) != IntPtr.Zero) continue;
            if ((Win32.ExStyle(window) & Win32.WS_EX_TOOLWINDOW) != 0) continue;
            var title = Title(window);
            var cls = ClassName(window);
            if (title.Length == 0 && cls != ConsoleClass) continue;
            Win32.GetWindowThreadProcessId(window, out var pid);
            windows.Add(new TopWindow(window, (int)pid, cls, title));
        }
        return windows;
    }

    [UnmanagedCallersOnly]
    static int Collect(IntPtr window, IntPtr param)
    {
        ((List<IntPtr>)GCHandle.FromIntPtr(param).Target!).Add(window);
        return 1;
    }

    /// <summary>
    /// The console window that hosts the process: that of the nearest of it and its ancestors that owns one (a console
    /// window reports the process that opened the console; <see cref="Pinch.Core.FocusRules.HostConsoleWindow"/>).
    /// </summary>
    public static TopWindow? ConsoleWindowFor(int pid)
    {
        var consoles = TopLevelWindows().Where(w => w.ClassName == ConsoleClass).ToList();
        var host = Pinch.Core.FocusRules.HostConsoleWindow(SelfAndAncestors(pid),
            p => consoles.FirstOrDefault(w => w.ProcessId == p)?.Handle.ToInt64());
        return host is { } handle ? consoles.First(w => w.Handle.ToInt64() == handle) : null;
    }

    /// <summary>The front window of the nearest of the process and its ancestors that has one (skipping Explorer, which owns the desktop).</summary>
    public static TopWindow? AppWindowFor(int pid)
    {
        var table = Snapshot();
        var windows = TopLevelWindows();
        foreach (var p in SelfAndAncestors(pid, table))
        {
            if (string.Equals(ProcessName(p, table), "explorer.exe", StringComparison.OrdinalIgnoreCase)) break;
            if (windows.FirstOrDefault(w => w.ProcessId == p) is { } found) return found;
        }
        return null;
    }

    /// <summary>
    /// The windows of the VS Code that claude (or codex) runs under (also Insiders or a fork like Cursor), front first: one process
    /// owns them all. Without a live claude process, every <c>Code.exe</c> window (<c>Hosts</c> false).
    /// </summary>
    public static (List<TopWindow> Windows, bool Hosts) VsCodeWindowList(int? claudePid)
    {
        var table = Snapshot();
        var windows = TopLevelWindows().Where(w => w.ClassName == ElectronClass).ToList();
        // A reused PID belongs to some other program.
        if (claudePid is { } pid && ProcessName(pid, table)?.ToLowerInvariant() is "claude.exe" or "codex.exe" or "node.exe")
            foreach (var p in SelfAndAncestors(claudePid.Value, table))
                if (windows.Where(w => w.ProcessId == p).ToList() is { Count: > 0 } own) return (own, true);
        return (windows.Where(w => string.Equals(ProcessName(w.ProcessId, table), "Code.exe", StringComparison.OrdinalIgnoreCase)).ToList(), false);
    }

    /// <summary>The VS Code window a session runs in, when that is certain (<see cref="Pinch.Core.VsCodeWindows.Pick"/>).</summary>
    public static TopWindow? VsCodeWindowFor(string folder, int? claudePid)
    {
        var (windows, hosts) = VsCodeWindowList(claudePid);
        return Pinch.Core.VsCodeWindows.Pick(windows.Select(w => w.Title).ToList(), folder, hosts) is { } index ? windows[index] : null;
    }

    /// <summary>
    /// The Claude desktop app's windows, front first. Its exe is <c>Claude.exe</c> like the CLI's, but the CLI's only
    /// windows are consoles.
    /// </summary>
    public static List<TopWindow> ClaudeDesktopWindows()
    {
        var table = Snapshot();
        return TopLevelWindows().Where(w => w.ClassName == ElectronClass
            && string.Equals(ProcessName(w.ProcessId, table), "Claude.exe", StringComparison.OrdinalIgnoreCase)).ToList();
    }

    /// <summary>
    /// Brings a window to the front (restoring it if minimised). Works because the user's click or shortcut was the
    /// last input, which lets Pinch hand the foreground on.
    /// </summary>
    public static bool Bring(IntPtr window)
    {
        if (window == IntPtr.Zero || !Win32.IsWindow(window)) return false;
        AllowSetForegroundWindow(ASFW_ANY);
        if (IsIconic(window)) ShowWindow(window, SW_RESTORE);
        return SetForegroundWindow(window);
    }

    public static unsafe string Title(IntPtr window)
    {
        var length = GetWindowTextLength(window);
        if (length <= 0) return "";
        var buffer = new char[length + 1];
        fixed (char* p = buffer)
        {
            var read = GetWindowText(window, p, buffer.Length);
            return new string(p, 0, Math.Max(0, read));
        }
    }

    public static unsafe string ClassName(IntPtr window)
    {
        var name = stackalloc char[256];
        var length = GetClassName(window, name, 256);
        return new string(name, 0, Math.Max(0, length));
    }

    /// <summary>Full paths of a command on PATH (e.g. "code" finds <c>code.cmd</c>), first match per PATH entry.</summary>
    public static IEnumerable<string> OnPath(string command)
    {
        var path = Environment.GetEnvironmentVariable("PATH") ?? "";
        var extensions = (Environment.GetEnvironmentVariable("PATHEXT") ?? ".COM;.EXE;.BAT;.CMD").Split(';', StringSplitOptions.RemoveEmptyEntries);
        foreach (var dir in path.Split(';', StringSplitOptions.RemoveEmptyEntries))
            foreach (var ext in extensions)
            {
                string candidate;
                try { candidate = Path.Combine(dir.Trim('"'), command + ext.ToLowerInvariant()); }
                catch (ArgumentException) { break; }
                if (File.Exists(candidate)) yield return candidate;
            }
    }

    const uint GW_OWNER = 4;
    const int SW_RESTORE = 9;
    const uint ASFW_ANY = unchecked((uint)-1);
    const uint TH32CS_SNAPPROCESS = 0x00000002;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    unsafe struct PROCESSENTRY32W
    {
        public uint dwSize;
        public uint cntUsage;
        public uint th32ProcessID;
        public nuint th32DefaultHeapID;
        public uint th32ModuleID;
        public uint cntThreads;
        public uint th32ParentProcessID;
        public int pcPriClassBase;
        public uint dwFlags;
        public fixed char szExeFile[260];
    }

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool EnumWindows(delegate* unmanaged<IntPtr, IntPtr, int> callback, IntPtr param);

    [LibraryImport("user32.dll", EntryPoint = "GetWindowTextLengthW")]
    private static partial int GetWindowTextLength(IntPtr window);

    [LibraryImport("user32.dll", EntryPoint = "GetWindowTextW")]
    private static unsafe partial int GetWindowText(IntPtr window, char* text, int max);

    [LibraryImport("user32.dll", EntryPoint = "GetClassNameW")]
    private static unsafe partial int GetClassName(IntPtr window, char* name, int max);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsIconic(IntPtr window);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool ShowWindow(IntPtr window, int command);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetForegroundWindow(IntPtr window);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AllowSetForegroundWindow(uint processId);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial IntPtr CreateToolhelp32Snapshot(uint flags, uint processId);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool Process32FirstW(IntPtr snapshot, ref PROCESSENTRY32W entry);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool Process32NextW(IntPtr snapshot, ref PROCESSENTRY32W entry);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseHandle(IntPtr handle);
}
