using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows.Threading;
using Pinch.App.Navigation;
using Pinch.Core;

namespace Pinch.App;

/// <summary>
/// Owns the session store and the attention policy, feeds them spool events and timer ticks, and tells the
/// widget and the overlay what to show. Port of the Mac's AppModel.swift event flow and its usage parts (status line,
/// Claude Code's state file, the /usage refresh), the app plumbing of Plan 4 (helper copy, hook upgrade, the shortcut,
/// sharing quiet, open at login, the helper self-test), going to a session and "looking at" (Navigation/), and what the
/// Settings window (Settings/) asks of it.
/// </summary>
public sealed class AppModel : IDisposable
{
    public const string TestSessionId = "__test__";
    static readonly TimeSpan PruneInterval = TimeSpan.FromSeconds(30);
    const double InterruptStaleness = 15;
    static readonly TimeSpan HealthCheckInterval = TimeSpan.FromSeconds(60);
    const int TranscriptTailBytes = 16 * 1024;
    /// <summary>Claude Code writes a session's title again after each turn; a large tool result can push it further back.</summary>
    const int TitleTailBytes = 64 * 1024;
    /// <summary>After these a session's title is looked up: it starts, gets a prompt, or may alert (Mac 1.0.2).</summary>
    static readonly HashSet<string> TitleEvents = ["SessionStart", "UserPromptSubmit", "Stop", "PermissionRequest", "Notification"];
    /// <summary>How often Claude Code's state file is looked at (its write time; read only when it changed).</summary>
    static readonly TimeSpan ClaudeStateCheckInterval = TimeSpan.FromSeconds(2);
    public const string UsagePageUrl = "https://claude.ai/settings/usage";
    public const string SupportUrl = "https://buymeacoffee.com/jhk0317";

    readonly Dispatcher dispatcher;
    readonly IReadOnlyDictionary<string, string> environment;
    SessionStore store = new();
    AttentionCenter attention = new();
    UsageMonitor usageMonitor = new();
    DispatcherTimer? tickTimer;
    readonly SessionNavigator navigator = new();
    readonly FocusReader focus;
    /// <summary>The sessions last logged as looked at (the log says when this changes, not every tick).</summary>
    readonly HashSet<string> lookedAt = [];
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
    /// <summary>Starting the next session as soon as one resets (Settings › Usage › Start the next session right away).</summary>
    readonly SessionKickoffPolicy kickoff = new();
    /// <summary>When to run <c>/usage</c> after a send, to learn when the session it started ends.</summary>
    DateTimeOffset? kickoffRefreshAt;
    bool locked;
    /// <summary><c>CLAUDE_CONFIG_DIR</c> in the user environment, read at start and with each health check.</summary>
    string? userConfigDir;
    GlobalHotKey? hotKey;
    HotKeyChoice? registeredHotKey;

    public AppPaths Paths { get; }
    public string AppDirectory { get; }
    public Strings Strings { get; }
    public CultureInfo Culture { get; } = CultureInfo.CurrentCulture;
    public PreferencesStore Preferences { get; }
    /// <summary>Claude Code's settings file in use (<see cref="ClaudeSettingsLocator"/>; follows the <c>claudeSettingsPath</c> preference).</summary>
    public string ClaudeSettingsPath => ClaudeSettingsLocator.Path(environment, Prefs, userConfigDir);
    /// <summary>True when <c>NOTIFIER_CLAUDE_SETTINGS</c> points at a test file (then only that file is changed).</summary>
    public bool UsesTestSettings => ClaudeSettingsLocator.UsesTestOverride(environment);
    /// <summary>False when Windows refused the chosen shortcut (another app owns it; shown in Settings).</summary>
    public bool HotKeyAvailable { get; private set; } = true;
    /// <summary>The screen is mirrored (Duplicate) or in presentation mode, read each tick.</summary>
    public bool Sharing { get; private set; }
    /// <summary>Shown in the menu so the quiet isn't a mystery.</summary>
    public bool IsQuietForSharing => Sharing && Prefs.QuietWhileSharing;
    public HelperSelfTest HelperSelfTest { get; } = new();
    /// <summary>Updates from the Mac's feed (Mac spec §5.10); null for a copy without one (not installed, or the feed or key unusable).</summary>
    public Updates.Updater? Updater { get; private set; }
    /// <summary>"Open at login" (a development copy uses its own value name).</summary>
    public LoginItem LoginItem { get; }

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
    /// <summary>
    /// The last drained event from a real, interactive Claude Code session (not the helper self-test, not an SDK run):
    /// the first-run window's "Got a signal" (Mac <c>HealthMonitor.lastInteractiveEventAt</c>).
    /// </summary>
    public DateTimeOffset? LastInteractiveEventAt { get; private set; }
    public bool ScreensAsleep { get; private set; }

    /// <summary>Something the widget or the menu shows changed.</summary>
    public event Action? StateChanged;
    /// <summary>Presentation commands for the overlay.</summary>
    public event Action<IReadOnlyList<PresentationCommand>>? Present;
    public event Action<RestingMood>? RestingMoodChanged;
    public event Action<bool>? ScreensAsleepChanged;
    /// <summary>A session's name may read differently now (a new title, or Settings › Session name length): a bubble on screen redraws.</summary>
    public event Action? NamesChanged;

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
        userConfigDir = ClaudeSettingsLocator.UserConfigDir();
        Home = ClaudeSettingsLocator.Home(environment);
        focus = new FocusReader(assumeActive: environment.GetValueOrDefault("NOTIFIER_ASSUME_ACTIVE") == "1");
        LoginItem = LoginItem.For(environment, Environment.ProcessPath ?? Path.Combine(appDirectory, "Pinch.exe"));
        Preferences.Changed += () =>
        {
            ApplyHotKey();
            UpdateStatusLineConfig();
            StateChanged?.Invoke();
            NamesChanged?.Invoke();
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
    /// <summary>The helper shipped next to Pinch.exe.</summary>
    public string BundledHelper => Path.Combine(AppDirectory, AppPaths.HelperFileName);
    /// <summary>Pinch's hooks in the settings file in use.</summary>
    public HookSetup Hooks => new(Paths, ClaudeSettingsPath, BundledHelper);

    /// <summary>
    /// The Mac's <c>start()</c> order: the shortcut, the helper copy, the hook upgrade, (onboarding, Task 5), then a quiet
    /// catch-up on events from while the app was not running (no jump storm), the watcher and the 1 s tick.
    /// </summary>
    public void Start()
    {
        Log.Write($"start: root {Paths.Root}, settings {ClaudeSettingsPath}");
        hotKey = new GlobalHotKey();
        hotKey.Pressed += JumpToNewest;
        ApplyHotKey();
        Updater = Updates.Updater.MakeIfConfigured(environment, AppDirectory, Preferences, Strings, Settings.AboutTab.Version);
        if (Updater is not null) Updater.Changed += () => StateChanged?.Invoke();
        var hooks = Hooks;
        try { Log.Write("helper: " + hooks.RefreshHelper() switch
        {
            HelperRefresh.Copied => "copied to " + Paths.HelperExecutable,
            HelperRefresh.UpToDate => "up to date",
            HelperRefresh.NoBundledHelper => "none next to Pinch.exe",
            var other => other.ToString().ToLowerInvariant(),
        }); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Write("could not install the hook helper: " + e.Message);
        }
        try
        {
            if (hooks.UpgradeIfNeeded() is { } backup) Log.Write("rewrote the hooks in the current command form; backup " + backup);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InstallerException)
        {
            Log.Write("could not upgrade the hooks: " + e.Message);
        }
        // The first run (Mac order: before the catch-up drain), at every launch until its Done.
        var onboardingStep = OnboardingDevAid(environment.GetValueOrDefault("NOTIFIER_OPEN"));
        if (!Prefs.OnboardingDone || onboardingStep is not null) ShowOnboarding(onboardingStep ?? 1);
        Sharing = ScreenShareDetector.IsActive();
        Log.Write("sharing " + Sharing.ToString().ToLowerInvariant());
        if (environment.GetValueOrDefault("NOTIFIER_ASSUME_ACTIVE") == "1") Log.Write("dev aid: the user counts as active (NOTIFIER_ASSUME_ACTIVE)");
        CheckHealth();
        // Catch up on events from while the app was not running without a jump storm. After the relaunch an update's
        // installer did, those few seconds' events alert as usual and the alerts the user hadn't checked come back out,
        // without a sound (Mac spec §5.10).
        var afterUpdate = Updates.Updater.TakeRelaunchMark(Preferences, DateTimeOffset.Now);
        if (afterUpdate) Log.Write("relaunched after an update: unchecked alerts come back");
        Drain(quiet: !afterUpdate);
        // Background waits that went quiet while the app was off become done like the drained events: with the badge
        // only, unless this is the relaunch after an update.
        PresentCommands(attention.Handle(store.SettleBackgroundWaits(DateTimeOffset.Now, IsClaudeAlive()), Prefs, DateTimeOffset.Now,
            !afterUpdate, Sharing, IsLookingAt));
        if (afterUpdate) PresentCommands(attention.Resume(Prefs, DateTimeOffset.Now, Sharing));
        watcher = new SpoolWatcher(Paths.Events, dispatcher, () => Drain(quiet: false));
        tickTimer = new DispatcherTimer(TimeSpan.FromSeconds(1), DispatcherPriority.Background, (_, _) => Tick(), dispatcher);
        tickTimer.Start();
        if (environment.GetValueOrDefault("NOTIFIER_OPEN") is { } open && open.StartsWith("activate:", StringComparison.Ordinal))
        {
            // Dev aid: NOTIFIER_OPEN=activate:<session id> clicks that session once, 3 s after start.
            var id = open["activate:".Length..];
            var timer = new DispatcherTimer(DispatcherPriority.Background, dispatcher) { Interval = TimeSpan.FromSeconds(3) };
            timer.Tick += (_, _) =>
            {
                timer.Stop();
                Activate(id);
            };
            timer.Start();
        }
        if (SettingsDevAid(environment.GetValueOrDefault("NOTIFIER_OPEN")) is { } settingsTab)
        {
            // Dev aid: NOTIFIER_OPEN=settings or settings:<tab> opens Settings once the rest is up; with PINCH_SNAPSHOT
            // each tab is also rendered to a PNG.
            var timer = new DispatcherTimer(DispatcherPriority.Background, dispatcher) { Interval = TimeSpan.FromSeconds(1.5) };
            timer.Tick += (_, _) =>
            {
                timer.Stop();
                OpenSettings(settingsTab);
                if (environment.GetValueOrDefault("PINCH_SNAPSHOT") is { Length: > 0 } folder) Settings.SettingsWindow.Current?.SnapshotTabs(folder);
            };
            timer.Start();
        }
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
        if (environment.GetValueOrDefault("NOTIFIER_OPEN") is "uninstall" or "uninstall:auto")
        {
            // Dev aid: "Uninstall Pinch…" once the rest is up. uninstall:auto (a development copy only: NOTIFIER_ROOT and
            // NOTIFIER_CLAUDE_SETTINGS) presses each dialog's first button itself and saves the dialogs' text (and PNGs) to
            // PINCH_SNAPSHOT, else %TEMP%\pinch-uninstall-dialogs.
            var auto = environment["NOTIFIER_OPEN"] == "uninstall:auto";
            if (auto && (UsesTestSettings && !string.IsNullOrEmpty(environment.GetValueOrDefault(AppPaths.RootOverrideKey))))
                UninstallDialog.AutoAnswer = environment.GetValueOrDefault("PINCH_SNAPSHOT") is { Length: > 0 } folder
                    ? folder : Path.Combine(Path.GetTempPath(), "pinch-uninstall-dialogs");
            else if (auto) Log.Write("dev aid uninstall:auto refused: not a development copy");
            var timer = new DispatcherTimer(DispatcherPriority.Background, dispatcher) { Interval = TimeSpan.FromSeconds(2) };
            timer.Tick += (_, _) =>
            {
                timer.Stop();
                ConfirmUninstall();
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
        if (events.Any(e => e.SessionId != HelperSelfTest.SessionId && Interactivity.IsInteractive(e.Origin))) LastInteractiveEventAt = LastEventAt;
        HelperSelfTest.Record(events);
        // Like the Mac: an event that may alert needs to know, now, whether the user is looking at its session.
        focus.Read(!quiet && (attention.HasPendingWork || events.Any(e => e.Event is "Stop" or "PermissionRequest" or "Notification")), waitForTabs: true);
        var commands = new List<PresentationCommand>();
        foreach (var e in events)
        {
            var effects = store.Apply(e, Prefs.WaitingGrace);
            commands.AddRange(attention.Handle(effects, Prefs, DateTimeOffset.Now, quiet, Sharing, IsLookingAt));
        }
        RefreshTitles(events.Where(e => TitleEvents.Contains(e.Event)).Select(e => e.SessionId));
        commands.AddRange(SettleAcknowledged(DateTimeOffset.Now));
        Log.Write($"drained {events.Count} events");
        PresentCommands(commands);
    }

    void Tick()
    {
        var now = DateTimeOffset.Now;
        var commands = new List<PresentationCommand>();
        focus.Read(attention.HasPendingWork);
        var sharing = ScreenShareDetector.IsActive();
        if (sharing != Sharing)
        {
            Sharing = sharing;
            Log.Write("sharing " + sharing.ToString().ToLowerInvariant());
        }
        // Sharing starting while Clawd is out sends him back (AttentionCenter.Tick, HeldBack); when it ends with
        // alerts waiting, Tick jumps once.
        if (HelperSelfTest.Expire(now)) StateChanged?.Invoke();
        if (now - lastHealthCheck >= HealthCheckInterval) CheckHealth();
        var fullPass = now - lastPrune >= PruneInterval;
        if (fullPass)
        {
            lastPrune = now;
            var effects = store.Prune(now, IsClaudeAlive()).Concat(DropContinued()).ToList();
            commands.AddRange(attention.Handle(effects, Prefs, now, false, Sharing, IsLookingAt));
            RefreshTitles(store.Sessions.Keys);   // a rename between turns
        }
        commands.AddRange(attention.Handle(DetectInterrupts(now, fullPass), Prefs, now, false, Sharing, IsLookingAt));
        // A background wait quiet for 2 minutes is a finished turn (a dev server never wakes Claude up).
        commands.AddRange(attention.Handle(store.SettleBackgroundWaits(now, IsClaudeAlive()), Prefs, now, false, Sharing, IsLookingAt));
        commands.AddRange(attention.Tick(Prefs, now, Sharing, IsLookingAt, HasUsedSince));
        commands.AddRange(SettleAcknowledged(now));
        commands.AddRange(PollUsage(now));
        if (Prefs.SnoozeUntil is { } until && now >= until)
            Preferences.Update(p => { p.SnoozeMode = null; p.SnoozeUntil = null; });
        PresentCommands(commands);
        if (Updater is { } updater)
        {
            updater.Tick(now);
            updater.InstallIfQuiet(UserActivity.IdleSeconds(), attention.HasPendingWork, blocked: uninstalling, now);
        }
    }

    /// <summary>
    /// Whether a session's claude process still runs. WSL sessions carry a Linux PID: they count as alive here and end
    /// with SessionEnd or the idle timeout.
    /// </summary>
    Func<int, bool> IsClaudeAlive()
    {
        var wslPids = store.Sessions.Values.Where(s => s.Origin.WslDistro is not null && s.Origin.ClaudePid is not null)
            .Select(s => s.Origin.ClaudePid!.Value).ToHashSet();
        return pid => wslPids.Contains(pid) || ProcessLiveness.IsAlive(pid);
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

    /// <summary>
    /// A session's titles (the Claude desktop app's name for it or <c>/rename</c>, and Claude Code's own) are in its
    /// transcript, not in a hook event (Mac 1.0.2, 2026-12-11). A WSL session's transcript has a Linux path, which isn't
    /// read here (nor for Esc).
    /// </summary>
    void RefreshTitles(IEnumerable<string> ids)
    {
        var renamed = false;
        foreach (var id in ids.Distinct().ToList())
        {
            if (!store.Sessions.TryGetValue(id, out var session) || session.TranscriptPath is not { } path
                || Tail(path, TitleTailBytes) is not { } tail) continue;
            if (TranscriptProbe.CustomTitle(tail) is { } title && store.SetTitle(title, id)) renamed = true;
            if (TranscriptProbe.AiTitle(tail) is { } aiTitle && store.SetAiTitle(aiTitle, id)) renamed = true;
        }
        // The menu and the saved state follow with PresentCommands, which both callers run next.
        if (renamed) NamesChanged?.Invoke();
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
        // Not paused while idle or locked: the next session starts whenever the last one ends.
        if (kickoffRefreshAt is { } refreshAt && now >= refreshAt && !usageRefresh.Running)
        {
            kickoffRefreshAt = null;
            RefreshUsage();
        }
        if (kickoff.IsDue(now, usage, Prefs.StartNextSession && UsageInstalled && !usageRefresh.Stopped))
            StartNextSession();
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

    /// <summary>
    /// Sends Haiku the one-word message that starts the next 5-hour session (<see cref="SessionKickoffCommand"/>), found
    /// and run like <c>/usage</c> in <see cref="RefreshUsage"/>.
    /// </summary>
    void StartNextSession()
    {
        if (!kickoff.Begin(DateTimeOffset.Now)) return;
        var known = claudeLocation;
        var directory = Paths.Root;
        var extra = SessionKickoffCommand.EnvironmentFor(ClaudeSettingsPath, Home, File.Exists);
        var forceNotFound = environment.GetValueOrDefault("NOTIFIER_CLAUDE") == "none";
        Task.Run(async () =>
        {
            var found = forceNotFound ? null : known is not null && File.Exists(known) ? known : ClaudeLocator.Find(environment, File.Exists);
            var sent = false;
            if (found is null) Log.Write("next session start: claude not found");
            else
            {
                string? settingsFile = null;
                try
                {
                    if (found.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase))
                    {
                        // cmd.exe re-parses a .cmd's arguments, so the settings JSON goes through a file (as for /usage).
                        settingsFile = Path.Combine(directory, $"kickoff-settings-{Guid.NewGuid():N}.json");
                        File.WriteAllText(settingsFile, UsageCommand.Settings);
                    }
                    var watch = Stopwatch.StartNew();
                    var result = await UsageCommandRunner.RunAsync(found, directory, SessionKickoffCommand.Timeout, extra: extra,
                        arguments: SessionKickoffCommand.Arguments(settingsFile ?? UsageCommand.Settings));
                    sent = result.ExitCode == 0;
                    // The answer is the model's one word: not logged. A failure's start can say why (not logged in, offline).
                    Log.Write($"next session start: {(sent ? "sent" : "failed")}, exit {result.ExitCode}, {watch.Elapsed.TotalSeconds:0.0} s, "
                        + Path.GetFileName(found) + (sent ? "" : ": " + Shorten(result.Output, 200)));
                }
                catch (Exception e)
                {
                    // Whatever went wrong, the send must finish (or none would ever start again).
                    Log.Write("next session start failed: " + e.GetType().Name + ": " + e.Message);
                }
                finally
                {
                    if (settingsFile is not null)
                        try { File.Delete(settingsFile); }
                        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
                }
            }
            await dispatcher.BeginInvoke(() => FinishKickoff(sent, found));
        });
    }

    static string Shorten(string text, int length)
    {
        var line = text.ReplaceLineEndings(" ").Trim();
        return line.Length <= length ? line : line[..length];
    }

    /// <summary>After a send, <c>/usage</c> once Claude Code saves new numbers again, so the next reset is known.</summary>
    void FinishKickoff(bool sent, string? found)
    {
        var now = DateTimeOffset.Now;
        kickoff.Finish(sent, now);
        if (found is not null) claudeLocation = found;
        if (sent) kickoffRefreshAt = now.AddSeconds(UsageCommand.ClaudeSaveInterval + 5);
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
    public StatusLineSetup StatusLine => new(Paths, ClaudeSettingsPath, Home, BundledHelper);

    void UpdateStatusLineConfig()
    {
        if (UsageInstalled) StatusLine.Update(Prefs, Strings);
    }

    /// <summary>
    /// Adds Pinch's status line to every environment (the Settings toggle and the usage offer): Windows, and each WSL
    /// distro where Pinch's hooks are installed and that can run them (one that already has it is left alone). Returns
    /// the errors, one line per environment ("Ubuntu (WSL): …" once a distro is involved), or null when all went in.
    /// </summary>
    public string? TurnOnUsage()
    {
        var errors = new List<(string Where, string Message)>();
        try
        {
            var backup = StatusLine.Install(Prefs, Strings);
            Log.Write($"usage turned on in Windows (backup {(backup is null ? "none" : Path.GetFileName(backup))})");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InstallerException)
        {
            Log.Write("could not turn usage on in Windows: " + e.Message);
            errors.Add((Strings.T("settings.environments.windows"), StatusLineSetup.Message(e, Strings)));
        }
        var distros = KnownWsl().Where(e => e.HooksInstalled && e.Installable && !e.StatusLineInstalled).ToList();
        if (distros.Count > 0) StatusLine.Update(Prefs, Strings);   // the helper's settings exist before a line first runs
        foreach (var e in distros)
        {
            try
            {
                var backup = WslHooks(e).InstallStatusLine();
                Log.Write($"usage turned on in {e.Distro} (backup {(backup is null ? "none" : Path.GetFileName(backup))})");
            }
            catch (Exception x) when (x is IOException or UnauthorizedAccessException or InstallerException or InvalidOperationException)
            {
                Log.Write($"could not turn usage on in {e.Distro}: {x.Message}");
                errors.Add((Strings.F("settings.environments.wsl", e.Distro), StatusLineSetup.Message(x, Strings)));
            }
        }
        return FinishUsageChange(on: true, errors, distros.Count > 0);
    }

    /// <summary>
    /// Takes Pinch's status line out of every environment that has it (Windows and each WSL distro; the user's own
    /// comes back in each). Returns the errors, one line per environment, or null.
    /// </summary>
    public string? TurnOffUsage()
    {
        var errors = new List<(string Where, string Message)>();
        try { StatusLine.Uninstall(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InstallerException)
        {
            Log.Write("could not turn usage off in Windows: " + e.Message);
            errors.Add((Strings.T("settings.environments.windows"), StatusLineSetup.Message(e, Strings)));
        }
        var distros = KnownWsl().Where(e => e.StatusLineInstalled).ToList();
        foreach (var e in distros)
        {
            try { WslHooks(e).UninstallStatusLine(); }
            catch (Exception x) when (x is IOException or UnauthorizedAccessException or InstallerException)
            {
                Log.Write($"could not turn usage off in {e.Distro}: {x.Message}");
                errors.Add((Strings.F("settings.environments.wsl", e.Distro), StatusLineSetup.Message(x, Strings)));
            }
        }
        usage = null;
        statusLineUsage = null;
        usageFileTime = null;
        return FinishUsageChange(on: false, errors, distros.Count > 0);
    }

    /// <summary>The distros as last looked at; looked at now (and waited for) when they never were.</summary>
    IReadOnlyList<WslEnvironment> KnownWsl()
    {
        if (Wsl is null && WslAllowed && !WslChecking) Wsl = ProbeWsl();
        return Wsl ?? [];
    }

    /// <summary>Re-reads every environment's status line, logs, and joins the errors (named by environment once WSL is involved).</summary>
    string? FinishUsageChange(bool on, List<(string Where, string Message)> errors, bool wslInvolved)
    {
        if (Wsl is not null) Wsl = [.. Wsl.Select(WithState)];
        UsageInstalled = StatusLine.IsInstalled || (Wsl?.Any(e => e.StatusLineInstalled) ?? false);
        Log.Write($"usage turned {(on ? "on" : "off")} (installed anywhere {UsageInstalled}, {errors.Count} errors)");
        WslChanged?.Invoke();
        PresentCommands([]);
        if (errors.Count == 0) return null;
        return string.Join("\n", errors.Select(e => wslInvolved ? e.Where + ": " + e.Message : e.Message));
    }

    /// <summary>The menu's "Turn on usage…": asks first, since it changes Claude Code's settings.</summary>
    public void OfferUsage() =>
        UsageOffer.Open(Strings, DisplayPath(ClaudeSettingsPath), TurnOnUsage, () => Preferences.Update(p => p.UsageOfferDismissed = true));

    /// <summary>claude.ai's usage page in the default browser.</summary>
    public void OpenUsagePage() => OpenUrl(UsagePageUrl);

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

    /// <summary>
    /// The user is surely looking at this session (Windows spec §5.3, FocusRules): active in the last 60 s and its
    /// Windows Terminal tab selected in the front window, or its console window in front. Anything unsure is false.
    /// </summary>
    bool IsLookingAt(string id)
    {
        if (!store.Sessions.TryGetValue(id, out var session)) return false;
        var target = NavigationTarget.Resolve(session.Origin, session.Cwd);
        var snapshot = focus.Latest;
        var state = snapshot.State with { ForegroundTabs = SessionNavigator.ClaudeTabs(snapshot.State.ForegroundTabs) };
        if (target is NavigationTarget.Console console)
            state = state with { ForegroundConsolePid = ConsoleInFront(snapshot, console.ClaudePid) ? console.ClaudePid : null };
        var looking = FocusRules.IsLookingAt(target, state, ClaudeSessionsInWindowsTerminal(), store.TabNames(id));
        if (looking ? lookedAt.Add(id) : lookedAt.Remove(id))
            Log.Write(looking
                ? $"looking at {id} ({SessionNavigator.Describe(target)}; front tab \"{state.ForegroundTabs.FirstOrDefault(t => t.Selected)?.Title}\", idle {state.IdleSeconds:0} s)"
                : $"no longer looking at {id}");
        return looking;
    }

    /// <summary>
    /// The person used the session's VS Code or Claude desktop window after its alert showed (FocusRules.HasUsedSince).
    /// The windows are looked up only once there was such input and a window of that kind is in front.
    /// </summary>
    bool HasUsedSince(string id, DateTimeOffset shownAt)
    {
        var snapshot = focus.Latest;
        if (!FocusRules.HasUsedSince(shownAt, snapshot.ForegroundSince, snapshot.State.IdleSeconds, snapshot.At)) return false;
        if (snapshot.ForegroundWindow == IntPtr.Zero || ProcessWindows.ClassName(snapshot.ForegroundWindow) != ProcessWindows.ElectronClass) return false;
        if (!store.Sessions.TryGetValue(id, out var session)) return false;
        var target = NavigationTarget.Resolve(session.Origin, session.Cwd);
        var used = target switch
        {
            NavigationTarget.VsCode code => ProcessWindows.VsCodeWindowFor(code.Folder, session.Origin.ClaudePid)?.Handle == snapshot.ForegroundWindow,
            NavigationTarget.Desktop => ProcessWindows.ClaudeDesktopWindows().Any(w => w.Handle == snapshot.ForegroundWindow),
            _ => false,
        };
        if (used) Log.Write($"used the window of {id} ({SessionNavigator.Describe(target)}) after its alert");
        return used;
    }

    /// <summary>Sessions whose tab is in Windows Terminal (WSL ones there too): with more than one, a Claude Code tab alone doesn't say which.</summary>
    int ClaudeSessionsInWindowsTerminal() => store.Sessions.Values.Count(s =>
        NavigationTarget.Resolve(s.Origin, s.Cwd) is NavigationTarget.WindowsTerminal or NavigationTarget.Wsl { WtSession: not null });

    /// <summary>
    /// The front window is the console window that hosts claude (the nearest console in its ancestry,
    /// FocusRules.IsHostConsoleInFront), not just any console of an ancestor. Looked up only while a console is in front.
    /// </summary>
    static bool ConsoleInFront(FocusSnapshot snapshot, int claudePid)
    {
        if (snapshot.State.ForegroundConsolePid is null) return false;
        var consoles = ProcessWindows.TopLevelWindows().Where(w => w.ClassName == ProcessWindows.ConsoleClass).ToList();
        return FocusRules.IsHostConsoleInFront(snapshot.ForegroundWindow.ToInt64(), ProcessWindows.SelfAndAncestors(claudePid),
            pid => consoles.FirstOrDefault(w => w.ProcessId == pid)?.Handle.ToInt64());
    }

    // MARK: actions

    /// <summary>
    /// A click on a session (its bubble row, Clawd, its menu row, the shortcut): takes the user to its window, then
    /// acknowledges it (the Mac's <c>activate</c>). The test alert has no window to go to.
    /// </summary>
    public void Activate(string sessionId)
    {
        Log.Write("activate " + sessionId);
        if (sessionId != TestSessionId && store.Sessions.TryGetValue(sessionId, out var session))
            navigator.Reveal(session, store.TabNames(sessionId));
        Acknowledge(sessionId);
    }

    void Acknowledge(string sessionId)
    {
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
        if (attention.NewestLine is { } line) Activate(line.SessionId);
    }

    /// <summary>Registers the chosen shortcut (at start and on every preference change; skipped when unchanged).</summary>
    void ApplyHotKey()
    {
        if (hotKey is null || registeredHotKey == Prefs.HotKey) return;
        registeredHotKey = Prefs.HotKey;
        HotKeyAvailable = hotKey.Register(Prefs.HotKey);
        Log.Write($"hotkey {Prefs.HotKey} ({HotKeys.For(Prefs.HotKey)?.Label ?? "off"}) registered={HotKeyAvailable}");
    }

    /// <summary>
    /// The Settings window on a tab (0 General, 1 Alerts, 2 Usage, 3 Sound, 4 About; null keeps the open one's), raised
    /// when it is open. Opening re-checks the hooks' health and the status line first (the Mac's opening refresh).
    /// </summary>
    public void OpenSettings(int? tab = null)
    {
        Log.Write($"open settings (tab {tab?.ToString(CultureInfo.InvariantCulture) ?? "-"})");
        CheckHealth();
        Settings.SettingsWindow.Open(this, tab);
    }

    /// <summary>
    /// The first-run window (Mac <c>showOnboarding</c>) on <paramref name="step"/> (1…4), raised when it is open. Dev aid:
    /// with <c>PINCH_SNAPSHOT</c> each step is also rendered to <c>onboarding-&lt;n&gt;.png</c>.
    /// </summary>
    public void ShowOnboarding(int step = 1)
    {
        Log.Write($"show onboarding (step {step.ToString(CultureInfo.InvariantCulture)})");
        var window = Onboarding.OnboardingWindow.Open(this, step);
        if (environment.GetValueOrDefault("PINCH_SNAPSHOT") is { Length: > 0 } folder && OnboardingDevAid(environment.GetValueOrDefault("NOTIFIER_OPEN")) is not null)
            window.SnapshotSteps(folder);
    }

    /// <summary><c>onboarding</c> → 1, <c>onboarding:&lt;n&gt;</c> → n (1…4); anything else null.</summary>
    public static int? OnboardingDevAid(string? open)
    {
        if (open == "onboarding") return 1;
        if (open is null || !open.StartsWith("onboarding:", StringComparison.Ordinal)) return null;
        return int.TryParse(open["onboarding:".Length..], NumberStyles.None, CultureInfo.InvariantCulture, out var step) && step is >= 1 and <= 4 ? step : null;
    }

    /// <summary><c>settings</c> → 0, <c>settings:&lt;n&gt;</c> → n (0…4); anything else null.</summary>
    public static int? SettingsDevAid(string? open)
    {
        if (open == "settings") return 0;
        if (open is null || !open.StartsWith("settings:", StringComparison.Ordinal)) return null;
        return int.TryParse(open["settings:".Length..], NumberStyles.None, CultureInfo.InvariantCulture, out var tab) && tab is >= 0 and <= 4 ? tab : null;
    }

    /// <summary>
    /// Settings' "Install": the helper, then the hooks (with a backup), then the helper self-test. The line to show
    /// (the backup, or why nothing changed); <paramref name="installed"/> says whether the hooks went in.
    /// </summary>
    public string? InstallHooks(out bool installed)
    {
        installed = false;
        try
        {
            var backup = Hooks.Install();
            installed = true;
            Log.Write($"hooks installed in {ClaudeSettingsPath} (backup {(backup is null ? "none" : Path.GetFileName(backup))})");
            CheckHealth();
            RunHelperSelfTest();
            return backup is null ? null : Strings.F("settings.hooks.backup", backup);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InstallerException)
        {
            Log.Write("could not install the hooks: " + e.Message);
            return HookSetup.Message(e, Strings);
        }
    }

    /// <summary>Settings' "Remove": this copy's hooks out of the settings file (with a backup). The line to show, or null.</summary>
    public string? RemoveHooks()
    {
        try
        {
            var backup = Hooks.Uninstall();
            Log.Write($"hooks removed from {ClaudeSettingsPath} (backup {(backup is null ? "none" : Path.GetFileName(backup))})");
            CheckHealth();
            return backup is null ? null : Strings.F("settings.hooks.backup", backup);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InstallerException)
        {
            Log.Write("could not remove the hooks: " + e.Message);
            return HookSetup.Message(e, Strings);
        }
    }

    // MARK: WSL (Windows spec §6.3)

    /// <summary>False in a development copy without <c>NOTIFIER_WSL_SETTINGS_DIR</c>: then no distro is ever looked at or changed.</summary>
    public bool WslAllowed => WslEnvironments.Allowed(environment);
    /// <summary>
    /// The distros found by the last look (<see cref="RefreshWsl"/>); null before the first. Which of them have Pinch's
    /// hooks is remembered in the preferences, so health counts them from launch on (<see cref="CheckHealth"/>).
    /// </summary>
    public IReadOnlyList<WslEnvironment>? Wsl
    {
        get => wsl;
        private set
        {
            wsl = value;
            if (value is null || uninstalling) return;
            var known = WslStatus.RememberHookDistros(Preferences.Windows.WslHookDistros,
                value.Select(e => new WslHookRow(e.Distro, e.Reach, e.HooksInstalled)));
            if (!known.SequenceEqual(Preferences.Windows.WslHookDistros)) Preferences.UpdateWindows(w => w.WslHookDistros = known);
        }
    }
    IReadOnlyList<WslEnvironment>? wsl;
    public bool WslChecking { get; private set; }
    /// <summary>The WSL list or a distro's state changed (the first-run window and Settings rebuild their rows).</summary>
    public event Action? WslChanged;

    public WslHookSetup WslHooks(WslEnvironment e) => new(Paths, e, BundledHelper);

    /// <summary>Self-test: takes these distros as found (their installed state read from their files) instead of asking wsl.exe.</summary>
    public void UseWslEnvironments(IReadOnlyList<WslEnvironment> found)
    {
        Wsl = [.. found.Select(WithState)];
        WslChanged?.Invoke();
    }

    /// <summary>Looks for the WSL distros off the UI thread (it can take seconds and starts a stopped distro).</summary>
    public void RefreshWsl()
    {
        if (WslChecking) return;
        if (!WslAllowed)
        {
            if (Wsl is not null) return;
            Wsl = [];
            Log.Write("wsl: left out (a development copy without " + WslEnvironments.SettingsDirOverrideKey + ")");
            WslChanged?.Invoke();
            return;
        }
        WslChecking = true;
        WslChanged?.Invoke();
        Task.Run(ProbeWsl).ContinueWith(task => dispatcher.BeginInvoke(() =>
        {
            Wsl = task.IsCompletedSuccessfully ? task.Result : [];
            WslChecking = false;
            Log.Write("wsl: " + (Wsl.Count == 0 ? "no distros" : string.Join(", ", Wsl.Select(e =>
                $"{e.Distro} ({(e.Installable ? "installable" : e.ReasonKey)}, hooks {e.HooksInstalled}, status line {e.StatusLineInstalled})"))));
            CheckHealth();
            WslChanged?.Invoke();
            StateChanged?.Invoke();
        }));
    }

    IReadOnlyList<WslEnvironment> ProbeWsl() => [.. WslEnvironments.List(environment).Select(WithState)];

    WslEnvironment WithState(WslEnvironment e)
    {
        if (!e.Answered) return e;
        var setup = WslHooks(e);
        return e with { HooksInstalled = setup.IsInstalled, StatusLineInstalled = setup.IsStatusLineInstalled };
    }

    void Reread(WslEnvironment e)
    {
        if (Wsl is null) return;
        var fresh = WithState(e);
        Wsl = [.. Wsl.Select(x => x.Distro == e.Distro ? fresh : x)];
        CheckHealth();
        WslChanged?.Invoke();
        StateChanged?.Invoke();
    }

    /// <summary>
    /// Pinch's hooks into one distro (with a backup), and its status line too when <paramref name="withUsage"/>. The line
    /// to show (the backups, or the error); <paramref name="installed"/> says whether the hooks went in.
    /// </summary>
    public string? InstallWsl(WslEnvironment e, bool withUsage, out bool installed)
    {
        installed = false;
        var setup = WslHooks(e);
        try
        {
            var backup = setup.Install();
            installed = true;
            string? lineBackup = null;
            if (withUsage)
            {
                StatusLine.Update(Prefs, Strings);   // the helper's settings exist before the line first runs
                lineBackup = setup.InstallStatusLine();
            }
            var first = backup ?? lineBackup;
            Log.Write($"wsl: installed in {e.Distro} ({e.SettingsUncPath}; usage {withUsage}; backup {(first is null ? "none" : Path.GetFileName(first))})");
            return first is null ? null : Strings.F("settings.hooks.backup", first);
        }
        catch (Exception x) when (x is IOException or UnauthorizedAccessException or InstallerException or InvalidOperationException)
        {
            Log.Write($"wsl: could not install in {e.Distro}: {x.Message}");
            return x is InvalidOperationException && e.ReasonKey is { } reason ? Strings.T(reason) : HookSetup.Message(x, Strings);
        }
        finally
        {
            Reread(e);
        }
    }

    /// <summary>This copy's hooks and status line out of one distro (its own status line comes back). The line to show, or null.</summary>
    public string? RemoveWsl(WslEnvironment e)
    {
        try
        {
            var backup = WslHooks(e).Uninstall();
            Log.Write($"wsl: removed from {e.Distro} (backup {(backup is null ? "none" : Path.GetFileName(backup))})");
            return backup is null ? null : Strings.F("settings.hooks.backup", backup);
        }
        catch (Exception x) when (x is IOException or UnauthorizedAccessException or InstallerException)
        {
            Log.Write($"wsl: could not remove from {e.Distro}: {x.Message}");
            return HookSetup.Message(x, Strings);
        }
        finally
        {
            Reread(e);
        }
    }

    /// <summary>
    /// The menu's Quit: a ready update installs as Pinch quits (Mac spec §5.10), then Pinch shuts down. Uninstall and
    /// Windows signing out shut down without this.
    /// </summary>
    public void Quit()
    {
        Updater?.InstallOnQuit(blocked: uninstalling);
        System.Windows.Application.Current?.Shutdown();
    }

    // MARK: uninstall (inventory §4)

    bool uninstalling;
    /// <summary>Lets go of the instance lock so the data folder can go (set by <see cref="App"/>).</summary>
    public Action? ReleaseInstanceLock { get; set; }

    /// <summary>One settings file "Uninstall" cleans, and how (Windows form, or a distro's WSL form).</summary>
    sealed record UninstallTarget(string File, Func<string?> Remove);

    /// <summary>
    /// The settings files Pinch's hooks are taken out of: the file in use and the standard one (only the test file in a
    /// development copy), then every WSL distro whose file mentions this copy's helper (redirected ones only in a
    /// development copy). Looks into WSL (each distro gets 20 s to start), and returns the distros that still didn't
    /// answer: any of those stops the uninstall; one that can't run the probe (no sh) is passed over
    /// (<see cref="WslStatus.UninstallFiles"/>).
    /// </summary>
    (List<UninstallTarget> Targets, IReadOnlyList<string> Unanswered) UninstallTargets()
    {
        var probed = WslAllowed ? WslEnvironments.List(environment, WslEnvironments.UninstallProbeTimeout) : [];
        var decision = WslStatus.UninstallFiles(probed.Select(e => new WslUninstallRow(e.Distro, e.Reach, e.Answered && WslHooks(e).Mentioned, e.SettingsUncPath)));
        var byFile = probed.Where(e => decision.Files.Contains(e.SettingsUncPath)).ToDictionary(e => e.SettingsUncPath, StringComparer.OrdinalIgnoreCase);
        var files = UsesTestSettings
            ? [ClaudeSettingsPath, .. decision.Files]
            : UninstallPlan.SettingsFiles(ClaudeSettingsPath, ClaudeSettingsLocator.Standard(environment), false, decision.Files);
        var hooksMarker = Hooks.Marker;
        List<UninstallTarget> targets = [.. files.Select(file => byFile.TryGetValue(file, out var e)
            ? new UninstallTarget(file, () => WslHooks(e).Uninstall())
            : new UninstallTarget(file, () =>
            {
                // The status line too, putting back the user's own (Mac spec §5.11).
                var hooksBackup = HookSetup.RemoveHooks(file, hooksMarker);
                var lineBackup = new StatusLineSetup(Paths, file, Home, BundledHelper).Uninstall();
                return hooksBackup ?? lineBackup;
            }))];
        return (targets, decision.Unanswered);
    }

    (List<UninstallTarget> Targets, IReadOnlyList<string> Unanswered) UninstallTargetsWaiting()
    {
        System.Windows.Input.Mouse.OverrideCursor = System.Windows.Input.Cursors.Wait;
        try { return UninstallTargets(); }
        finally { System.Windows.Input.Mouse.OverrideCursor = null; }
    }

    /// <summary>
    /// A distro that didn't answer may hold hooks pointing at the helper uninstall deletes: stop before removing
    /// anything, like a settings file that can't be cleaned (the "Uninstall stopped" alert). True when it stopped.
    /// </summary>
    bool StoppedForUnanswered(IReadOnlyList<string> unanswered)
    {
        if (unanswered.Count == 0) return false;
        var names = string.Join(", ", unanswered.Select(d => Strings.F("settings.environments.wsl", d)));
        Log.Write("uninstall stopped: no answer from " + names);
        UninstallDialog.Ask(Strings.T("uninstall.failed.title"), Strings.F("uninstall.failed.wsl.windows", names),
            [Strings.T("onboarding.done")], DialogStyle.Critical);
        return true;
    }

    /// <summary>
    /// "Uninstall Pinch…" (menu and Settings › About): asks first (the Mac's warning alert with every settings file),
    /// then <see cref="Uninstall"/>.
    /// </summary>
    public void ConfirmUninstall()
    {
        if (uninstalling) return;
        Log.Write("uninstall: asking");
        var (targets, unanswered) = UninstallTargetsWaiting();
        if (StoppedForUnanswered(unanswered)) return;
        var body = Strings.F("uninstall.body.windows", string.Join("\n", targets.Select(t => DisplayPath(t.File))));
        var answer = UninstallDialog.Ask(Strings.F("uninstall.title", AppPaths.AppName), body,
            [Strings.T("uninstall.confirm"), Strings.T("uninstall.cancel")], DialogStyle.Warning);
        if (answer != 0)
        {
            Log.Write("uninstall: cancelled");
            return;
        }
        Uninstall(targets);
    }

    /// <summary>Uninstalls without asking first (with the report dialogs): every environment Pinch is installed in. The installer's uninstaller uses <see cref="UninstallQuietly"/>.</summary>
    public void Uninstall()
    {
        var (targets, unanswered) = UninstallTargetsWaiting();
        if (!StoppedForUnanswered(unanswered)) Uninstall(targets);
    }

    /// <summary>Where <see cref="UninstallQuietly"/> stopped (a settings file, or the distros that didn't answer) and why.</summary>
    public sealed record QuietUninstallStop(string Place, string Details);

    /// <summary>
    /// <c>Pinch.exe --uninstall-quiet</c> (the installer's uninstaller, when started from Windows "Installed apps"): the
    /// steps of "Uninstall Pinch…" without the App one (the uninstaller removes the app) and without any dialog; the log
    /// says what happened. Null when the hooks came out of every file (the later steps' problems are only logged);
    /// otherwise where it stopped, with nothing else removed (the Mac's rule: the helper the hooks point at stays).
    /// </summary>
    public QuietUninstallStop? UninstallQuietly()
    {
        Log.Write("uninstall (installer): looking for the settings files");
        var (targets, unanswered) = UninstallTargets();
        if (unanswered.Count > 0)
        {
            var names = string.Join(", ", unanswered.Select(d => Strings.F("settings.environments.wsl", d)));
            Log.Write("uninstall (installer) stopped: no answer from " + names);
            return new QuietUninstallStop(names, Strings.F("uninstall.failed.wsl.windows", names));
        }
        Log.Write("uninstall (installer): " + string.Join(", ", targets.Select(t => t.File)));
        var report = UninstallPlan.Run(new UninstallActions(this, targets, removeApp: false), e => HookSetup.Message(e, Strings));
        if (!report.Finished)
        {
            Log.Write($"uninstall (installer) stopped at {report.FailedFile}: {report.FailedMessage}");
            return new QuietUninstallStop(DisplayPath(report.FailedFile!), report.FailedMessage!);
        }
        // The log file went with the data folder: these lines reach the debugger only.
        Log.Write("uninstall (installer): done; backups " + (report.Backups.Count > 0 ? string.Join(", ", report.Backups) : "none")
            + "; problems " + (report.Problems.Count > 0 ? string.Join(", ", report.Problems) : "none"));
        return null;
    }

    /// <summary>
    /// Inventory §4's order (<see cref="UninstallPlan"/>): the hooks and status line out of every file (a failure stops
    /// everything else, the app keeps running), then open at login, the preferences, the data folder and the app, each
    /// tried even when an earlier one failed. Then the report, and Pinch quits.
    /// </summary>
    void Uninstall(List<UninstallTarget> targets)
    {
        Log.Write("uninstall: " + string.Join(", ", targets.Select(t => t.File)));
        var report = UninstallPlan.Run(new UninstallActions(this, targets, removeApp: true), e => HookSetup.Message(e, Strings));
        if (!report.Finished)
        {
            Log.Write($"uninstall stopped at {report.FailedFile}: {report.FailedMessage}");
            UninstallDialog.Ask(Strings.T("uninstall.failed.title"), Strings.F("uninstall.failed.body", DisplayPath(report.FailedFile!), report.FailedMessage!),
                [Strings.T("onboarding.done")], DialogStyle.Critical);
            return;
        }
        var parts = new List<string>();
        if (report.Backups.Count > 0) parts.Add(Strings.F("uninstall.done.backup", string.Join("\n", report.Backups.Select(DisplayPath))));
        if (report.Problems.Count > 0)
            parts.Add(Strings.T("uninstall.done.problems") + "\n" + string.Join("\n", report.Problems.Select(p => "• " + ProblemText(p))));
        UninstallDialog.Ask(Strings.F("uninstall.done.title", AppPaths.AppName), string.Join("\n\n", parts), [Strings.T("onboarding.done")],
            DialogStyle.Informational);
        System.Windows.Application.Current?.Shutdown();
    }

    /// <summary>The Windows wording of what's left to do by hand (the Mac's <c>uninstall.problem.*</c> name macOS places).</summary>
    string ProblemText(UninstallStep step) => step switch
    {
        UninstallStep.LoginItem => Strings.T("uninstall.problem.loginItem.windows"),
        UninstallStep.Preferences => Strings.F("uninstall.problem.preferences.windows", Preferences.FilePath),
        UninstallStep.Data => Strings.F("uninstall.problem.data.windows", Paths.Root),
        _ => Strings.F("uninstall.problem.app.windows", AppDirectory.TrimEnd('\\')),
    };

    /// <summary>Stops everything that writes the data folder (the Mac's <c>isUninstalling</c>), once the hooks are out.</summary>
    void StopForUninstall()
    {
        if (uninstalling) return;
        uninstalling = true;
        tickTimer?.Stop();
        saveTimer?.Stop();
        saveTimer = null;
        watcher?.Dispose();
        watcher = null;
    }

    /// <summary>The installer's uninstaller (Plan 5's Inno Setup) next to Pinch.exe.</summary>
    string InstalledUninstaller => Path.Combine(AppDirectory, "unins000.exe");

    /// <summary>
    /// The app itself: an installed Pinch runs its installer's uninstaller (silently, once Pinch has quit), which takes
    /// the app folder and the "Installed apps" entry. A copy without one (a development or unpacked copy) removes nothing
    /// of the app: the report says which folder to delete.
    /// </summary>
    void RemoveApp()
    {
        if (!string.IsNullOrEmpty(environment.GetValueOrDefault(AppPaths.RootOverrideKey)) || !File.Exists(InstalledUninstaller))
            throw new IOException("no installer's uninstaller next to Pinch.exe; the app folder stays");
        // /FROMPINCH: the uninstaller skips its own "Pinch.exe --uninstall-quiet" (this copy has just done that work).
        var script = $"Wait-Process -Id {System.Environment.ProcessId} -ErrorAction SilentlyContinue; Start-Process -FilePath '{InstalledUninstaller.Replace("'", "''")}' -ArgumentList '/SILENT','/FROMPINCH'";
        var info = new ProcessStartInfo("powershell.exe") { UseShellExecute = false, CreateNoWindow = true };
        foreach (var a in new[] { "-NoProfile", "-NonInteractive", "-WindowStyle", "Hidden", "-Command", script }) info.ArgumentList.Add(a);
        Process.Start(info)?.Dispose();
        Log.Write("uninstall: the installer's uninstaller runs once Pinch has quit");
    }

    /// <summary>The real steps; <paramref name="removeApp"/> false leaves the app to the installer's uninstaller.</summary>
    sealed class UninstallActions(AppModel model, List<UninstallTarget> targets, bool removeApp) : IUninstallActions
    {
        public IReadOnlyList<string> SettingsFiles { get; } = [.. targets.Select(t => t.File)];

        public string? RemoveHooks(string file)
        {
            var backup = targets.First(t => t.File == file).Remove();
            Log.Write($"uninstall: cleaned {file} (backup {backup ?? "none"})");
            return backup;
        }

        public void DisableLoginItem()
        {
            model.StopForUninstall();
            model.LoginItem.Disable();
            if (model.LoginItem.IsEnabled) throw new IOException("the login item is still there");
        }

        public void DeletePreferences()
        {
            if (File.Exists(model.Preferences.FilePath)) File.Delete(model.Preferences.FilePath);
        }

        public void DeleteData()
        {
            Log.Write("uninstall: deleting the data folder " + model.Paths.Root);
            Log.Close();
            model.ReleaseInstanceLock?.Invoke();
            var log = Path.Combine(model.Paths.Root, "pinch.log");
            if (File.Exists(log)) File.Delete(log);
            model.Paths.RemoveOwnedItems();
        }

        public void MoveAppAway()
        {
            if (removeApp) model.RemoveApp();
        }
    }

    /// <summary>"Settings file…" (a path) or "Use ~/.claude/settings.json" (null): the <c>claudeSettingsPath</c> preference, then a health check.</summary>
    public void UseClaudeSettingsFile(string? path)
    {
        Preferences.Update(p => p.ClaudeSettingsPath = path);
        Log.Write("claude settings file: " + ClaudeSettingsPath);
        CheckHealth();
        StateChanged?.Invoke();
    }

    /// <summary>Plays a sound through the overlay's player (Settings' previews; set by <see cref="Shell"/>).</summary>
    public Action<string, AlertKind, double>? SoundPreview { get; set; }

    public void PreviewSound(string soundId, AlertKind kind) => SoundPreview?.Invoke(soundId, kind, Prefs.Volume);

    public void OpenSupportPage() => OpenUrl(SupportUrl);

    /// <summary>Explorer on the character's folder (the Mac reveals Skins/clawd in Finder).</summary>
    public void OpenSkinFolder() => OpenUrl(Path.GetDirectoryName(SkinPath)!);

    static void OpenUrl(string target)
    {
        try { Process.Start(new ProcessStartInfo(target) { UseShellExecute = true })?.Dispose(); }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            Log.Write("could not open " + target + ": " + e.Message);
        }
    }

    /// <summary>Runs the installed helper once and watches the spool for its event (Settings and onboarding show the result).</summary>
    public void RunHelperSelfTest()
    {
        HelperSelfTest.Run(Paths);
        StateChanged?.Invoke();
    }

    /// <summary>Turns "Open at login" on or off; the preference mirrors the real state. Returns an error message, or null.</summary>
    public string? SetLaunchAtLogin(bool enabled)
    {
        string? error = null;
        try { LoginItem.Set(enabled); }
        catch (Exception e) when (e is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            Log.Write("could not change open at login: " + e.Message);
            error = Strings.F("error.generic", e.Message);
        }
        var actual = LoginItem.IsEnabled;
        Log.Write($"open at login {(enabled ? "on" : "off")} requested, now {actual} ({LoginItem.ValueName})");
        Preferences.Update(p => p.LaunchAtLogin = actual);
        return error;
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
        userConfigDir = ClaudeSettingsLocator.UserConfigDir();
        // Hooks in a WSL distro count too (as last looked at, remembered across launches: reading WSL files would start
        // the distro), so a WSL-only install isn't "hooks broken".
        Health = HealthCheck.Combine(
            HealthCheck.Evaluate(ClaudeSettings.Read(ClaudeSettingsPath), HookInstaller.WindowsCommand(Paths.HelperExecutable)),
            hooksInWsl: WslAllowed && Preferences.Windows.WslHookDistros.Count > 0);
        // A status line in a WSL distro counts too (as last looked at: reading WSL files would start the distro).
        var installed = StatusLine.IsInstalled || (Wsl?.Any(e => e.StatusLineInstalled) ?? false);
        if (installed != UsageInstalled) Log.Write("usage installed: " + installed);
        UsageInstalled = installed;
        UpdateStatusLineConfig();   // e.g. labels in a new language
        UpdateUsageMenu();          // a menu built right after this check shows what it found
    }

    // MARK: what the widget and the menu show

    public bool IsAnySessionWorking => store.Sessions.Values.Any(s => s.HasActivity && s.State == SessionState.Working);
    /// <summary>The warning look (Mac): only once onboarding is done, so a first run isn't greeted by a warning.</summary>
    public bool HooksBroken => Prefs.OnboardingDone && Health != HookHealth.Ok;
    public bool JumpSnoozed => Prefs.StopsJump(DateTimeOffset.Now, Sharing);
    /// <summary>The bubble's name, as long as Settings › Session name length allows.</summary>
    public string DisplayName(string id) => store.DisplayName(id, Prefs.NameLength.Characters());
    /// <summary>The menu's name, short whatever that setting is (<see cref="SessionStore.MenuNameLength"/>, Mac 1.0.3).</summary>
    public string MenuName(string id) => store.DisplayName(id);

    // MARK: state file

    string SnapshotKey() =>
        store.ToJson() + attention.ToJson() + LastEventAt?.ToUnixTimeSeconds() + usageMonitor.Session + usageMonitor.Weekly;

    /// <summary>Writes state.json a second after it changes, and only when it would change.</summary>
    void ScheduleSave()
    {
        if (uninstalling || saveTimer is not null || SnapshotKey() == lastSaved) return;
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
        if (uninstalling) return;   // the data folder is being deleted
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
        hotKey?.Dispose();
        Updater?.Dispose();
        SaveNow();
    }
}
