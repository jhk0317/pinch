using System.Diagnostics;
using Pinch.App.Native;
using Pinch.Core;

namespace Pinch.App.Navigation;

/// <summary>
/// What <see cref="FocusReader"/> saw: the rules' <see cref="FocusState"/> plus the foreground window, when it was read
/// and since when that window has been in front (the first read that saw it there, so up to a tick late).
/// </summary>
public sealed record FocusSnapshot(FocusState State, IntPtr ForegroundWindow, DateTimeOffset At, DateTimeOffset ForegroundSince)
{
    public static readonly FocusSnapshot Nothing = new(new FocusState(double.MaxValue, null, [], null), IntPtr.Zero, DateTimeOffset.MinValue, DateTimeOffset.MinValue);
}

/// <summary>
/// Reads, once per tick, what the user is looking at (the Mac's <c>FocusReader</c>): the seconds since the last input
/// and the foreground window's process always; Windows Terminal's tabs only when alerts are pending, the user was
/// active in the last 60 s and Windows Terminal is in front. The UI Automation read runs off the UI thread and the
/// latest finished one is used (only for the same window, and only while fresh); a read slower than 0.5 s, or one
/// that finds no tabs, pauses these reads for 15 s.
/// </summary>
public sealed class FocusReader
{
    public const double SlowReadSeconds = 0.5;
    public static readonly TimeSpan Backoff = TimeSpan.FromSeconds(15);
    /// <summary>A tab read older than this isn't trusted (the user may have switched tabs since).</summary>
    public static readonly TimeSpan MaxTabAge = TimeSpan.FromSeconds(2.5);

    sealed record TabRead(IntPtr Window, IReadOnlyList<TabInfo> Tabs, DateTimeOffset At);

    readonly object gate = new();
    TabRead? lastRead;
    DateTimeOffset backoffUntil = DateTimeOffset.MinValue;
    Task? inFlight;
    (int Pid, string? Name) nameCache;

    /// <summary>Dev aid <c>NOTIFIER_ASSUME_ACTIVE=1</c>: the user counts as active (idle 0 s), to check the rules without typing.</summary>
    readonly bool assumeActive;

    public FocusReader(bool assumeActive = false) => this.assumeActive = assumeActive;

    public FocusSnapshot Latest { get; private set; } = FocusSnapshot.Nothing;

    /// <summary>
    /// Call on the UI thread once per tick (and when alerting events arrive); updates <see cref="Latest"/>. The tab
    /// read runs in the background: a tick uses the last finished read and starts the next; <paramref name="waitForTabs"/>
    /// (new events that may alert) waits for a fresh one, at most 0.5 s.
    /// </summary>
    public FocusSnapshot Read(bool needTerminalState, bool waitForTabs = false)
    {
        var now = DateTimeOffset.Now;
        var idle = assumeActive ? 0 : UserActivity.IdleSeconds();
        var window = Win32.GetForegroundWindow();
        Win32.GetWindowThreadProcessId(window, out var pidValue);
        var pid = (int)pidValue;
        var process = window == IntPtr.Zero ? null : ProcessName(pid);
        var cls = window == IntPtr.Zero ? "" : ProcessWindows.ClassName(window);
        int? consolePid = cls == ProcessWindows.ConsoleClass ? pid : null;

        IReadOnlyList<TabInfo> tabs = [];
        var wantTabs = needTerminalState && idle < FocusRules.IdleLimitSeconds && cls == ProcessWindows.WindowsTerminalClass
            && string.Equals(process, "WindowsTerminal.exe", StringComparison.OrdinalIgnoreCase);
        if (wantTabs)
        {
            Task? task = null;
            lock (gate)
            {
                if (DateTimeOffset.Now >= backoffUntil) task = inFlight ??= StartRead(window);
            }
            if (waitForTabs) task?.Wait(TimeSpan.FromSeconds(SlowReadSeconds));
            lock (gate)
            {
                if (lastRead is { } read && read.Window == window && DateTimeOffset.Now - read.At <= MaxTabAge) tabs = read.Tabs;
            }
        }
        Latest = new FocusSnapshot(new FocusState(idle, process, tabs, consolePid), window, now, window == Latest.ForegroundWindow ? Latest.ForegroundSince : now);
        return Latest;
    }

    /// <summary>Called under <see cref="gate"/>; the read takes the same lock to finish, so <see cref="inFlight"/> is set before it is cleared.</summary>
    Task StartRead(IntPtr window) => Task.Run(() =>
    {
        var watch = Stopwatch.StartNew();
        IReadOnlyList<TabInfo> tabs = [];
        string? failure = null;
        try { tabs = WindowsTerminalTabs.ReadWindow(window, 0).Tabs; }
        catch (Exception e) { failure = e.GetType().Name + ": " + e.Message; }
        var seconds = watch.Elapsed.TotalSeconds;
        lock (gate)
        {
            inFlight = null;
            lastRead = new TabRead(window, tabs, DateTimeOffset.Now);
            if (failure is null && seconds <= SlowReadSeconds && tabs.Count > 0) return;
            backoffUntil = DateTimeOffset.Now + Backoff;
        }
        var why = failure ?? (tabs.Count == 0 ? "found no tabs" : "was slow");
        Log.Write($"focus: Windows Terminal tab read {why} ({seconds * 1000:0} ms); pausing these reads for {Backoff.TotalSeconds:0} s");
    });

    string? ProcessName(int pid)
    {
        if (pid == 0) return null;
        if (nameCache.Pid == pid) return nameCache.Name;
        var name = ProcessWindows.ProcessName(pid);
        nameCache = (pid, name);
        return name;
    }
}
