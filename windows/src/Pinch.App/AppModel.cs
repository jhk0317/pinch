using System.Globalization;
using System.IO;
using System.Text;
using System.Windows.Threading;
using Pinch.Core;

namespace Pinch.App;

/// <summary>
/// Owns the session store and the attention policy, feeds them spool events and timer ticks, and tells the
/// widget and the overlay what to show. Port of the Mac's AppModel.swift event flow; navigation, sharing quiet,
/// the hot key, settings and the /usage refresh come in later plans (Plan 2 Global Constraints).
/// </summary>
public sealed class AppModel : IDisposable
{
    public const string TestSessionId = "__test__";
    static readonly TimeSpan PruneInterval = TimeSpan.FromSeconds(30);
    const double InterruptStaleness = 15;
    static readonly TimeSpan HealthCheckInterval = TimeSpan.FromSeconds(60);
    const int TranscriptTailBytes = 16 * 1024;

    readonly Dispatcher dispatcher;
    readonly IReadOnlyDictionary<string, string> environment;
    SessionStore store = new();
    AttentionCenter attention = new();
    UsageMonitor usageMonitor = new();
    DispatcherTimer? tickTimer;
    DispatcherTimer? saveTimer;
    SpoolWatcher? watcher;
    DateTimeOffset lastPrune = DateTimeOffset.MinValue;
    DateTimeOffset lastHealthCheck = DateTimeOffset.MinValue;
    DateTime? usageFileTime;
    string? lastSaved;

    public AppPaths Paths { get; }
    public string AppDirectory { get; }
    public Strings Strings { get; }
    public CultureInfo Culture { get; } = CultureInfo.CurrentCulture;
    public PreferencesStore Preferences { get; }
    public string ClaudeSettingsPath { get; }

    public AppPreferences Prefs => Preferences.Value;
    public SessionStore Store => store;
    public AttentionCenter Attention => attention;
    public UsageReading? Usage { get; private set; }
    public HookHealth Health { get; private set; } = HookHealth.Ok;
    public DateTimeOffset? LastEventAt { get; private set; }
    public bool ScreensAsleep { get; private set; }

    /// <summary>Something the widget or the menu shows changed.</summary>
    public event Action? StateChanged;
    /// <summary>Presentation commands for the overlay.</summary>
    public event Action<IReadOnlyList<PresentationCommand>>? Present;
    public event Action<RestingMood>? RestingMoodChanged;
    public event Action<bool>? ScreensAsleepChanged;

    public AppModel(Dispatcher dispatcher, IReadOnlyDictionary<string, string> environment, string appDirectory)
    {
        this.dispatcher = dispatcher;
        this.environment = environment;
        AppDirectory = appDirectory;
        Paths = AppPaths.Default(environment);
        Directory.CreateDirectory(Paths.Events);
        Log.Open(Paths.Root);
        Strings = Strings.Load(appDirectory, CultureInfo.CurrentUICulture);
        Preferences = new PreferencesStore(Path.Combine(Paths.Root, "preferences.json"));
        Preferences.Changed += () => StateChanged?.Invoke();
        ClaudeSettingsPath = ClaudeSettings.Path(environment);
        if (Snapshot.Load(Paths.StateFile) is { } snapshot)
        {
            store = snapshot.Store;
            attention = snapshot.Attention;
            LastEventAt = snapshot.LastEventAt;
            usageMonitor = snapshot.Usage;
        }
        lastSaved = SnapshotKey();
    }

    public string SkinPath => Path.Combine(AppDirectory, "Skins", "clawd", "skin.json");
    public string SoundsDirectory => Path.Combine(AppDirectory, "Sounds");

    /// <summary>Catches up on events from while the app was not running without a jump storm, then starts the watcher and the 1 s tick.</summary>
    public void Start()
    {
        Log.Write($"start: root {Paths.Root}, settings {ClaudeSettingsPath}");
        CheckHealth();
        Drain(quiet: true);
        watcher = new SpoolWatcher(Paths.Events, dispatcher, () => Drain(quiet: false));
        tickTimer = new DispatcherTimer(TimeSpan.FromSeconds(1), DispatcherPriority.Background, (_, _) => Tick(), dispatcher);
        tickTimer.Start();
        if (environment.GetValueOrDefault("NOTIFIER_OPEN") == "test-alert")
        {
            // After the taskbar widget is in place, so Clawd leaps from it.
            var timer = new DispatcherTimer(DispatcherPriority.Background, dispatcher) { Interval = TimeSpan.FromSeconds(2) };
            timer.Tick += (_, _) =>
            {
                timer.Stop();
                InjectTestAlert("Pinch test");
            };
            timer.Start();
        }
        PresentCommands([]);
    }

    // MARK: event flow

    public void Drain(bool quiet)
    {
        IReadOnlyList<HookEvent> events;
        try { events = new EventSpool(Paths.Events).Drain(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Write("drain failed: " + e.Message);
            return;
        }
        if (events.Count == 0) return;
        LastEventAt = DateTimeOffset.Now;
        var commands = new List<PresentationCommand>();
        foreach (var e in events)
        {
            var effects = store.Apply(e, Prefs.WaitingGrace);
            commands.AddRange(attention.Handle(effects, Prefs, DateTimeOffset.Now, quiet, Sharing, IsLookingAt));
        }
        commands.AddRange(SettleAcknowledged(DateTimeOffset.Now));
        Log.Write($"drained {events.Count} events");
        PresentCommands(commands);
    }

    void Tick()
    {
        var now = DateTimeOffset.Now;
        var commands = new List<PresentationCommand>();
        if (now - lastHealthCheck >= HealthCheckInterval) CheckHealth();
        var fullPass = now - lastPrune >= PruneInterval;
        if (fullPass)
        {
            lastPrune = now;
            // WSL sessions carry a Linux PID: they count as alive here and end with SessionEnd or the idle timeout.
            var wslPids = store.Sessions.Values.Where(s => s.Origin.WslDistro is not null && s.Origin.ClaudePid is not null)
                .Select(s => s.Origin.ClaudePid!.Value).ToHashSet();
            var effects = store.Prune(now, pid => wslPids.Contains(pid) || ProcessLiveness.IsAlive(pid)).Concat(DropContinued()).ToList();
            commands.AddRange(attention.Handle(effects, Prefs, now, false, Sharing, IsLookingAt));
        }
        commands.AddRange(attention.Handle(DetectInterrupts(now, fullPass), Prefs, now, false, Sharing, IsLookingAt));
        commands.AddRange(attention.Tick(Prefs, now, Sharing, IsLookingAt));
        commands.AddRange(SettleAcknowledged(now));
        commands.AddRange(PollUsage(now));
        if (Prefs.SnoozeUntil is { } until && now >= until)
            Preferences.Update(p => { p.SnoozeMode = null; p.SnoozeUntil = null; });
        PresentCommands(commands);
    }

    /// <summary>Esc and permission denials send no hook event; the transcript shows them.</summary>
    List<StoreEffect> DetectInterrupts(DateTimeOffset now, bool fullPass)
    {
        var effects = new List<StoreEffect>();
        foreach (var session in store.Sessions.Values.ToList())
        {
            var quietFor = (now - session.LastEventAt).TotalSeconds;
            var due = (session.State == SessionState.Waiting && quietFor >= 1)
                || (fullPass && session.State == SessionState.Working && quietFor >= InterruptStaleness);
            if (!due || session.TranscriptPath is not { } path || Tail(path, TranscriptTailBytes) is not { } tail) continue;
            if (TranscriptProbe.WasInterrupted(tail)) effects.AddRange(store.MarkInterrupted(session.Id, now));
        }
        return effects;
    }

    /// <summary>Sessions whose conversation Claude Code moved into another session (their transcript ends in <c>continued-in</c>).</summary>
    List<StoreEffect> DropContinued()
    {
        var effects = new List<StoreEffect>();
        foreach (var session in store.Sessions.Values.ToList())
        {
            if (session.TranscriptPath is not { } path || Tail(path, 4096) is not { } tail || TranscriptProbe.ContinuedIn(tail) is null) continue;
            effects.AddRange(store.MarkContinued(session.Id));
        }
        return effects;
    }

    /// <summary>Reads the status line's latest usage when usage.json changed, alerts the thresholds it crossed, and notices a reset limit on time.</summary>
    List<PresentationCommand> PollUsage(DateTimeOffset now)
    {
        var notices = new List<UsageNotice>();
        DateTime? modified = File.Exists(Paths.UsageFile) ? File.GetLastWriteTimeUtc(Paths.UsageFile) : null;
        if (modified != usageFileTime)
        {
            usageFileTime = modified;
            try { Usage = modified is null ? null : UsageReading.FromJson(File.ReadAllBytes(Paths.UsageFile)); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Usage = null; }
            if (Usage is { } reading) notices.AddRange(usageMonitor.Observe(reading.Current(now), Prefs.SessionThresholds, Prefs.WeeklyThresholds));
        }
        if (Usage is not null) notices.AddRange(usageMonitor.Tick(now, Prefs.UsageLimitBack));
        return [.. UsageMonitor.Commands(notices, Prefs, now, Sharing)];
    }

    void PresentCommands(IReadOnlyList<PresentationCommand> commands)
    {
        if (commands.Count > 0) Present?.Invoke(commands);
        RestingMoodChanged?.Invoke(ClawdMood.Resting(attention.Lines, DateTimeOffset.Now));
        StateChanged?.Invoke();
        ScheduleSave();
    }

    /// <summary>Sessions the user checked become idle in the store.</summary>
    List<PresentationCommand> SettleAcknowledged(DateTimeOffset now)
    {
        var commands = new List<PresentationCommand>();
        foreach (var id in attention.TakeAcknowledged())
            commands.AddRange(attention.Handle(store.Acknowledge(id, now), Prefs, now, false, Sharing, IsLookingAt));
        return commands;
    }

    // Plan 3 detects screen sharing and which session the user is looking at; until then neither quiets anything.
    static bool Sharing => false;
    static bool IsLookingAt(string id) => false;

    // MARK: actions

    /// <summary>The Plan 2 stand-in for the Mac's <c>activate</c>: acknowledges the session (navigation comes in Plan 3).</summary>
    public void Acknowledge(string sessionId)
    {
        Log.Write("acknowledge " + sessionId);
        var now = DateTimeOffset.Now;
        if (sessionId == TestSessionId)
            store.Apply(new HookEvent { Ts = now.ToUnixTimeMilliseconds() / 1000.0, Event = "SessionEnd", SessionId = sessionId, Origin = new Origin() }, 0);
        var commands = attention.Acknowledge(sessionId, Prefs, now, Sharing).ToList();
        commands.AddRange(SettleAcknowledged(now));
        PresentCommands(commands);
    }

    public void AcknowledgeAll()
    {
        var now = DateTimeOffset.Now;
        var commands = new List<PresentationCommand>();
        foreach (var line in attention.Lines.ToList()) commands.AddRange(attention.Acknowledge(line.SessionId, Prefs, now, Sharing));
        commands.AddRange(SettleAcknowledged(now));
        PresentCommands(commands);
    }

    public void JumpToNewest()
    {
        if (attention.NewestLine is { } line) Acknowledge(line.SessionId);
    }

    public void Snooze(SnoozeMode mode, DateTimeOffset until)
    {
        Preferences.Update(p => { p.SnoozeMode = mode; p.SnoozeUntil = until; });
        PresentCommands(attention.Tick(Prefs, DateTimeOffset.Now, Sharing, IsLookingAt));
    }

    public void EndSnooze()
    {
        Preferences.Update(p => { p.SnoozeMode = null; p.SnoozeUntil = null; });
        PresentCommands(attention.Tick(Prefs, DateTimeOffset.Now, Sharing, IsLookingAt));
    }

    /// <summary>A fake finished session that shows what an alert looks like (dev aid <c>NOTIFIER_OPEN=test-alert</c>).</summary>
    public void InjectTestAlert(string name)
    {
        var now = DateTimeOffset.Now;
        var e = new HookEvent
        {
            Ts = now.ToUnixTimeMilliseconds() / 1000.0, Event = "Stop", SessionId = TestSessionId, Cwd = "/" + name,
            BackgroundTaskCount = 0, SessionCronCount = 0, Origin = new Origin { Entrypoint = "cli" },
        };
        PresentCommands(attention.Handle(store.Apply(e, 0), Prefs, now, false, Sharing, _ => false));
    }

    public void SetScreensAsleep(bool asleep)
    {
        if (ScreensAsleep == asleep) return;
        ScreensAsleep = asleep;
        ScreensAsleepChanged?.Invoke(asleep);
        StateChanged?.Invoke();
    }

    public void CheckHealth()
    {
        lastHealthCheck = DateTimeOffset.Now;
        Health = HealthCheck.Evaluate(ClaudeSettings.Read(ClaudeSettingsPath), HookInstaller.WindowsCommand(Paths.HelperExecutable));
    }

    // MARK: what the widget and the menu show

    public bool IsAnySessionWorking => store.Sessions.Values.Any(s => s.HasActivity && s.State == SessionState.Working);
    /// <summary>Plan 2 has no onboarding yet, so a broken hook setup always shows (Plan 3 adds the Mac's onboarding gate).</summary>
    public bool HooksBroken => Health != HookHealth.Ok;
    public bool JumpSnoozed => Prefs.StopsJump(DateTimeOffset.Now, Sharing);
    public string DisplayName(string id) => store.DisplayName(id);

    // MARK: state file

    string SnapshotKey() =>
        store.ToJson() + attention.ToJson() + LastEventAt?.ToUnixTimeSeconds() + usageMonitor.Session + usageMonitor.Weekly;

    /// <summary>Writes state.json a second after it changes, and only when it would change.</summary>
    void ScheduleSave()
    {
        if (saveTimer is not null || SnapshotKey() == lastSaved) return;
        saveTimer = new DispatcherTimer(TimeSpan.FromSeconds(1), DispatcherPriority.Background, (_, _) =>
        {
            saveTimer?.Stop();
            saveTimer = null;
            SaveNow();
        }, dispatcher);
        saveTimer.Start();
    }

    public void SaveNow()
    {
        var key = SnapshotKey();
        if (key == lastSaved) return;
        try
        {
            new Snapshot(store, attention, LastEventAt, usageMonitor).Save(Paths.StateFile);
            lastSaved = key;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Write("could not save state: " + e.Message);
        }
    }

    static string? Tail(string path, int bytes)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var length = (int)Math.Min(bytes, stream.Length);
            stream.Seek(-length, SeekOrigin.End);
            var buffer = new byte[length];
            stream.ReadExactly(buffer);
            return Encoding.UTF8.GetString(buffer);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }

    public void Dispose()
    {
        tickTimer?.Stop();
        watcher?.Dispose();
        SaveNow();
    }
}
