using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows.Threading;
using Pinch.Core;

namespace Pinch.App;

/// <summary>
/// Owns the session store and the attention policy, feeds them spool events and timer ticks, and tells the
/// widget and the overlay what to show. Port of the Mac's AppModel.swift event flow and its usage parts (status line,
/// Claude Code's state file, the /usage refresh); navigation, sharing quiet, the hot key and settings come in later plans.
/// </summary>
public sealed class AppModel : IDisposable
{
    public const string TestSessionId = "__test__";
    static readonly TimeSpan PruneInterval = TimeSpan.FromSeconds(30);
    const double InterruptStaleness = 15;
    static readonly TimeSpan HealthCheckInterval = TimeSpan.FromSeconds(60);
    const int TranscriptTailBytes = 16 * 1024;
    /// <summary>How often Claude Code's state file is looked at (its write time; read only when it changed).</summary>
    static readonly TimeSpan ClaudeStateCheckInterval = TimeSpan.FromSeconds(2);
    public const string UsagePageUrl = "https://claude.ai/settings/usage";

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
    // Usage (Mac spec §5.11): the status line's numbers and what /usage saved, the newer one shown.
    UsageReading? usage;
    UsageReading? statusLineUsage;
    UsageReading? commandUsage;
    DateTime? claudeStateTime;
    DateTimeOffset lastClaudeStateCheck = DateTimeOffset.MinValue;
    readonly UsageRefreshPolicy usageRefresh = new();
    UsageRefreshProblem? usageProblem;
    DateTimeOffset? usageProblemAt;
    /// <summary>Where <c>claude</c> was found last; kept while the file is there.</summary>
    string? claudeLocation;
    bool locked;

    public AppPaths Paths { get; }
    public string AppDirectory { get; }
    public Strings Strings { get; }
    public CultureInfo Culture { get; } = CultureInfo.CurrentCulture;
    public PreferencesStore Preferences { get; }
    public string ClaudeSettingsPath { get; }

    public AppPreferences Prefs => Preferences.Value;
    public SessionStore Store => store;
    public AttentionCenter Attention => attention;
    /// <summary>The usage the widget and the menu show: none while Pinch's status line isn't installed (like the Mac).</summary>
    public UsageReading? Usage => UsageInstalled ? usage : null;
    /// <summary>Pinch's status line is in Claude Code's settings (checked with the hooks' health).</summary>
    public bool UsageInstalled { get; private set; }
    public UsageMenuState UsageMenu { get; } = new();
    public string Home { get; }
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
        ClaudeSettingsPath = ClaudeSettings.Path(environment);
        Home = environment.GetValueOrDefault("USERPROFILE") ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        Preferences.Changed += () =>
        {
            UpdateStatusLineConfig();
            StateChanged?.Invoke();
        };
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

    /// <summary>
    /// Reads the status line's latest usage when usage.json changed and what <c>/usage</c> saved in Claude Code's state
    /// file, alerts the thresholds it crossed, notices a reset limit on time, and runs <c>/usage</c> when the numbers are old.
    /// </summary>
    List<PresentationCommand> PollUsage(DateTimeOffset now)
    {
        var notices = new List<UsageNotice>();
        var changed = false;
        var modified = WriteTime(Paths.UsageFile);
        if (modified != usageFileTime)
        {
            usageFileTime = modified;
            statusLineUsage = modified is null ? null : ReadBytes(Paths.UsageFile) is { } bytes ? UsageReading.FromJson(bytes) : null;
            changed = true;
        }
        if (UsageInstalled && now - lastClaudeStateCheck >= ClaudeStateCheckInterval)
        {
            lastClaudeStateCheck = now;
            changed = ReadClaudeState() || changed;
        }
        if (changed)
        {
            usage = UsageReading.Newest(statusLineUsage, commandUsage);
            if (usageProblem != UsageRefreshProblem.Stopped && usageProblemAt is { } at && usage is { } newer && newer.ObservedAt > at)
            {
                usageProblem = null;
                usageProblemAt = null;
            }
            if (UsageInstalled && usage is { } reading)
                notices.AddRange(usageMonitor.Observe(reading.Current(now), Prefs.SessionThresholds, Prefs.WeeklyThresholds));
        }
        if (UsageInstalled) notices.AddRange(usageMonitor.Tick(now, Prefs.UsageLimitBack));
        if (UsageInstalled && usageRefresh.IsDue(now, usage?.ObservedAt, UsageRefreshPolicy.NormalizedInterval(Prefs.UsageRefreshInterval),
                UserActivity.IdleSeconds(), locked || ScreensAsleep))
            RefreshUsage();
        return [.. UsageMonitor.Commands(notices, Prefs, now, Sharing)];
    }

    /// <summary>
    /// What <c>/usage</c> last saved, read when Claude Code's state file changes (also after the user types
    /// <c>/usage</c> themselves). True when it holds new numbers. Only <c>cachedUsageUtilization</c> is taken from it.
    /// </summary>
    bool ReadClaudeState()
    {
        var path = ClaudeStatePath;
        var modified = WriteTime(path);
        if (modified == claudeStateTime) return false;
        claudeStateTime = modified;
        if (ReadState(path) is not { } reading || reading == commandUsage) return false;
        commandUsage = reading;
        return true;
    }

    string ClaudeStatePath => ClaudeConfig.StatePath(ClaudeSettingsPath, Home, File.Exists);

    static UsageReading? ReadState(string path) => ReadBytes(path) is { } bytes ? UsageReading.ParseClaudeState(bytes) : null;

    static DateTime? WriteTime(string path)
    {
        try { return File.Exists(path) ? File.GetLastWriteTimeUtc(path) : null; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>A file another program may be writing (shared read), or null.</summary>
    static byte[]? ReadBytes(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var memory = new MemoryStream();
            stream.CopyTo(memory);
            return memory.ToArray();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>
    /// Runs <c>claude -p /usage</c> (the menu's refresh button, or <see cref="PollUsage"/> when the numbers are old) off
    /// the UI thread. It takes a few seconds; then the state file is read again.
    /// </summary>
    public void RefreshUsage()
    {
        if (!UsageInstalled || !usageRefresh.Begin(DateTimeOffset.Now)) return;
        UpdateUsageMenu();
        StateChanged?.Invoke();
        var known = claudeLocation;
        var statePath = ClaudeStatePath;
        var directory = Paths.Root;
        var extra = UsageCommand.EnvironmentFor(ClaudeSettingsPath, Home, File.Exists);
        var forceNotFound = environment.GetValueOrDefault("NOTIFIER_CLAUDE") == "none";   // dev aid: as if claude weren't installed
        Task.Run(async () =>
        {
            var found = forceNotFound ? null : known is not null && File.Exists(known) ? known : ClaudeLocator.Find(environment, File.Exists);
            Log.Write(found is null ? "usage refresh: start, claude not found" : "usage refresh: start, " + Path.GetFileName(found));
            var outcome = UsageRefreshOutcome.Failed;
            if (found is not null)
            {
                string? settingsFile = null;
                try
                {
                    if (found.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase))
                    {
                        // cmd.exe re-parses a .cmd's arguments, so the settings JSON goes through a file.
                        settingsFile = Path.Combine(directory, $"usage-settings-{Guid.NewGuid():N}.json");
                        File.WriteAllText(settingsFile, UsageCommand.Settings);
                    }
                    var started = DateTimeOffset.Now;
                    var watch = Stopwatch.StartNew();
                    var result = await UsageCommandRunner.RunAsync(found, directory, UsageCommand.Timeout, settingsFile, extra);
                    var saved = ReadState(statePath);
                    if (saved is null)
                    {
                        await Task.Delay(300);   // caught mid-write: once more
                        saved = ReadState(statePath);
                    }
                    outcome = UsageCommand.Outcome(result.ExitCode, result.Output, saved, started);
                    Log.Write($"usage refresh: {outcome}, exit {result.ExitCode}, {watch.Elapsed.TotalSeconds:0.0} s, "
                        + $"usage printed {result.Output.Contains(UsageCommand.UsageMarker, StringComparison.Ordinal)}, saved numbers {(saved is null ? "none" : "fetched " + saved.ObservedAt.ToLocalTime().ToString("HH:mm:ss", CultureInfo.InvariantCulture))}");
                }
                catch (Exception e)
                {
                    // Whatever went wrong, the run must finish (or no refresh would ever start again).
                    Log.Write("usage refresh failed: " + e.GetType().Name + ": " + e.Message);
                }
                finally
                {
                    if (settingsFile is not null)
                        try { File.Delete(settingsFile); }
                        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
                }
            }
            await dispatcher.BeginInvoke(() => FinishUsageRefresh(outcome, found));
        });
    }

    void FinishUsageRefresh(UsageRefreshOutcome outcome, string? found)
    {
        var now = DateTimeOffset.Now;
        usageRefresh.Finish(outcome, now);
        claudeLocation = found;
        usageProblemAt = outcome == UsageRefreshOutcome.Refreshed ? null : now;
        usageProblem = UsageRefreshProblems.From(outcome, found is not null);
        if (usageProblem is { } problem) Log.Write("usage refresh problem: " + problem);
        claudeStateTime = null;
        lastClaudeStateCheck = DateTimeOffset.MinValue;
        PresentCommands(PollUsage(now));
    }

    void UpdateUsageMenu()
    {
        UsageMenu.Installed = UsageInstalled;
        UsageMenu.Reading = Usage;
        UsageMenu.Refreshing = usageRefresh.Running;
        UsageMenu.Problem = usageProblem;
    }

    /// <summary>Pinch's status line, in the same settings file as the hooks.</summary>
    public StatusLineSetup StatusLine => new(Paths, ClaudeSettingsPath, Home);

    void UpdateStatusLineConfig()
    {
        if (UsageInstalled) StatusLine.Update(Prefs, Strings);
    }

    /// <summary>Adds Pinch's status line. Returns an error message, or null once it is in.</summary>
    public string? TurnOnUsage()
    {
        try
        {
            var backup = StatusLine.Install(Prefs, Strings);
            UsageInstalled = StatusLine.IsInstalled;
            Log.Write($"usage turned on (installed {UsageInstalled}, backup {(backup is null ? "none" : Path.GetFileName(backup))})");
            PresentCommands([]);
            return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InstallerException)
        {
            Log.Write("could not turn usage on: " + e.Message);
            return StatusLineSetup.Message(e, Strings);
        }
    }

    /// <summary>Takes Pinch's status line out (the user's own comes back). Returns an error message, or null.</summary>
    public string? TurnOffUsage()
    {
        try
        {
            StatusLine.Uninstall();
            UsageInstalled = StatusLine.IsInstalled;
            usage = null;
            statusLineUsage = null;
            usageFileTime = null;
            Log.Write($"usage turned off (installed {UsageInstalled})");
            PresentCommands([]);
            return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InstallerException)
        {
            Log.Write("could not turn usage off: " + e.Message);
            return StatusLineSetup.Message(e, Strings);
        }
    }

    /// <summary>The menu's "Turn on usage…": asks first, since it changes Claude Code's settings.</summary>
    public void OfferUsage() =>
        UsageOffer.Open(Strings, DisplayPath(ClaudeSettingsPath), TurnOnUsage, () => Preferences.Update(p => p.UsageOfferDismissed = true));

    /// <summary>claude.ai's usage page in the default browser.</summary>
    public void OpenUsagePage()
    {
        try { Process.Start(new ProcessStartInfo(UsagePageUrl) { UseShellExecute = true })?.Dispose(); }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            Log.Write("could not open the usage page: " + e.Message);
        }
    }

    /// <summary>A path under the user's folder as <c>~\...</c> (the Mac's <c>abbreviatingWithTildeInPath</c>).</summary>
    string DisplayPath(string path) =>
        Home.Length > 0 && path.StartsWith(Home.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase) ? "~" + path[Home.TrimEnd('\\').Length..] : path;

    public void SetLocked(bool value)
    {
        if (locked == value) return;
        locked = value;
        Log.Write(value ? "session locked" : "session unlocked");
    }

    void PresentCommands(IReadOnlyList<PresentationCommand> commands)
    {
        if (commands.Count > 0) Present?.Invoke(commands);
        UpdateUsageMenu();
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
        var installed = StatusLine.IsInstalled;
        if (installed != UsageInstalled) Log.Write("usage installed: " + installed);
        UsageInstalled = installed;
        UpdateStatusLineConfig();   // e.g. labels in a new language
        UpdateUsageMenu();          // a menu built right after this check shows what it found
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
