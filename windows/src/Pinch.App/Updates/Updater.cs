using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Reflection;
using Pinch.Core;

namespace Pinch.App.Updates;

/// <summary>
/// Keeps Pinch for Windows up to date from the Mac's own Sparkle feed (Mac spec §5.10, Windows spec §5.8). Once a day
/// (Sparkle's default schedule) it reads <c>appcast.xml</c> and takes the item for Windows (<see cref="UpdateFeed"/>).
/// With automatic installs on, the installer is downloaded to %TEMP% and its EdDSA signature checked with the Mac's
/// public key; it then installs while the user is away (<see cref="QuietInstall"/>), or when the user picks "Restart to
/// Update". With them off, the menu offers "Update available". Installing runs the installer silently: it closes Pinch
/// (Restart Manager), replaces the files and starts Pinch again; the relaunch mark written first makes that Pinch bring
/// unchecked alerts back (the Mac's <c>takeRelaunchMark</c>).
/// <para>
/// A feed that can't be read (the repository is private: 404; no network) means "nothing new": logged once, never a
/// dialog for an automatic check, and the next try waits for the normal schedule.
/// </para>
/// <para>
/// Only an installed copy (the installer's <c>unins000.exe</c> next to Pinch.exe, not a development copy) checks the real
/// feed. <c>PINCH_FEED_URL</c> and <c>PINCH_PUBLIC_KEY</c> point any copy at a test feed; a copy that isn't installed,
/// or <c>PINCH_UPDATE_DRY_RUN=1</c>, logs the installer's command instead of running it.
/// </para>
/// </summary>
public sealed class Updater : IDisposable
{
    /// <summary>Logged when the feed URL or key is unusable (the Mac's <c>Updater.startFailure</c>).</summary>
    public const string StartFailure = "the updater could not start";
    /// <summary>Sparkle's default <c>SUScheduledCheckInterval</c>: a day.</summary>
    public static readonly TimeSpan CheckInterval = TimeSpan.FromDays(1);
    /// <summary>The installer's switches: silent, no reboot, close Pinch and start it again afterwards.</summary>
    public static readonly string[] InstallerSwitches = ["/VERYSILENT", "/SUPPRESSMSGBOXES", "/NORESTART", "/CLOSEAPPLICATIONS", "/RESTARTAPPLICATIONS"];
    /// <summary>
    /// On quit (Mac spec §5.10: "otherwise on quit"): the same, but Pinch stays quit. <c>/NORESTARTAPPLICATIONS</c> and
    /// not just leaving the switch out: Pinch.iss says <c>RestartApplications=yes</c>, so a Pinch still closing when
    /// Restart Manager looks would otherwise be started again.
    /// </summary>
    public static readonly string[] QuitInstallerSwitches = ["/VERYSILENT", "/SUPPRESSMSGBOXES", "/NORESTART", "/CLOSEAPPLICATIONS", "/NORESTARTAPPLICATIONS"];
    const long MaxDownload = 512L * 1024 * 1024;
    /// <summary>The feed is read whole into memory: the same cap as <see cref="UpdateFeed.PickWindowsItem"/>'s parser.</summary>
    const long MaxFeed = 16L * 1024 * 1024;

    readonly PreferencesStore preferences;
    readonly Strings strings;
    readonly HttpClient feedHttp;
    readonly HttpClient downloadHttp;
    readonly UpdateInstallGate gate = new();
    readonly HashSet<string> loggedProblems = [];
    string? readyFile;
    string? readySignature;
    string? readyFeedVersion;
    bool busy;
    /// <summary>A check ran in this launch (a remembered download is looked for again once, at launch).</summary>
    bool checkedThisLaunch;

    public string FeedUrl { get; }
    public string PublicKey { get; }
    public string CurrentVersion { get; }
    /// <summary>
    /// Log the installer's command instead of running it: a copy that isn't installed, <c>PINCH_UPDATE_DRY_RUN=1</c>, or an
    /// installed copy given <c>PINCH_FEED_URL</c> / <c>PINCH_PUBLIC_KEY</c> (a test feed never installs over a real install).
    /// </summary>
    public bool DryRun { get; }
    /// <summary>A newer version found while automatic installs are off: the menu offers it until the user looks.</summary>
    public string? WaitingUpdate { get; private set; }
    /// <summary>The version downloaded, verified and waiting to install ("Restart to Update").</summary>
    public string? ReadyVersion => gate.ReadyVersion;
    public bool ChecksAutomatically => preferences.Windows.ChecksForUpdates;
    /// <summary>The Mac's <c>automaticallyDownloadsUpdates</c>: off while checking is off.</summary>
    public bool InstallsAutomatically => preferences.Windows.ChecksForUpdates && preferences.Windows.InstallsUpdates;
    public DateTimeOffset? LastCheck => preferences.Windows.LastUpdateCheck;
    /// <summary>A check ended or the ready / waiting update changed (the menu and Settings re-read).</summary>
    public event Action? Changed;

    Updater(PreferencesStore preferences, Strings strings, string feedUrl, string publicKey, string currentVersion, bool dryRun)
    {
        this.preferences = preferences;
        this.strings = strings;
        FeedUrl = feedUrl;
        PublicKey = publicKey;
        CurrentVersion = currentVersion;
        DryRun = dryRun;
        feedHttp = Client(currentVersion, MaxFeed, TimeSpan.FromMinutes(1));
        downloadHttp = Client(currentVersion, MaxDownload, TimeSpan.FromMinutes(10));
        if (preferences.Windows.UpdateReadyVersion is { } remembered && !UpdateInstallGate.RememberedStillAhead(remembered, currentVersion))
        {
            // That update is installed (this is it, or newer): forget it and sweep its installer out of %TEMP%.
            Log.Write($"updates: {remembered} is installed; its download is no longer needed");
            ForgetRemembered();
            try
            {
                var folder = DownloadFolder;
                if (Directory.Exists(folder)) foreach (var old in Directory.EnumerateFiles(folder, "Pinch-*-setup.exe")) TryDelete(old);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }

    static string DownloadFolder => Path.Combine(Path.GetTempPath(), "pinch-update");

    void ForgetRemembered() => preferences.UpdateWindows(p =>
    {
        p.UpdateReadyVersion = null;
        p.UpdateReadySince = null;
    });

    /// <summary>A client that never buffers more than <paramref name="maxBytes"/> of a response.</summary>
    static HttpClient Client(string currentVersion, long maxBytes, TimeSpan timeout)
    {
        var client = new HttpClient(new SocketsHttpHandler { AutomaticDecompression = DecompressionMethods.All, PooledConnectionLifetime = TimeSpan.FromMinutes(5) })
        {
            Timeout = timeout,
            MaxResponseContentBufferSize = maxBytes,
        };
        // Only Pinch's version, like the Mac's Sparkle request (no system profile).
        client.DefaultRequestHeaders.UserAgent.ParseAdd($"Pinch/{currentVersion}");
        return client;
    }

    /// <summary>The Config/app.env value embedded at build (Pinch.App.csproj's AssemblyMetadata).</summary>
    public static string? Embedded(string key) =>
        typeof(Updater).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(a => a.Key == key)?.Value;

    /// <summary>
    /// The updater for this copy, or null: a development or unpacked copy without a test feed, or an unusable feed URL or
    /// key (logged, no dialog: the Mac's start failure; Settings hides Updates and the menu its item).
    /// </summary>
    public static Updater? MakeIfConfigured(IReadOnlyDictionary<string, string> environment, string appDirectory, PreferencesStore preferences,
                                            Strings strings, string currentVersion)
    {
        var testFeed = environment.GetValueOrDefault("PINCH_FEED_URL") is { Length: > 0 } feed ? feed : null;
        var installed = File.Exists(Path.Combine(appDirectory, "unins000.exe"))
            && string.IsNullOrEmpty(environment.GetValueOrDefault(AppPaths.RootOverrideKey));
        if (testFeed is null && !installed)
        {
            Log.Write("updates: off (not an installed copy; PINCH_FEED_URL gives a test feed)");
            return null;
        }
        var feedUrl = testFeed ?? Embedded("FeedUrl") ?? "";
        var key = environment.GetValueOrDefault("PINCH_PUBLIC_KEY") is { Length: > 0 } testKey ? testKey : Embedded("SparklePublicKey") ?? "";
        if (!Uri.TryCreate(feedUrl, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttps && !(uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback)))
        {
            Log.Write($"{StartFailure}: the feed URL \"{feedUrl}\" isn't https");
            return null;
        }
        if (!UpdateFeed.IsPublicKey(key))
        {
            Log.Write($"{StartFailure}: the public key isn't a base64 Ed25519 key");
            return null;
        }
        var overridden = testFeed is not null || environment.GetValueOrDefault("PINCH_PUBLIC_KEY") is { Length: > 0 };
        if (installed && overridden) Log.Write("updates: PINCH_FEED_URL / PINCH_PUBLIC_KEY on an installed copy: dry run, the installer is never run");
        var dryRun = !installed || overridden || environment.GetValueOrDefault("PINCH_UPDATE_DRY_RUN") == "1";
        Log.Write($"updates: feed {feedUrl}{(testFeed is not null ? " (PINCH_FEED_URL)" : "")}, version {currentVersion}{(dryRun ? ", dry run (the installer is not run)" : "")}");
        return new Updater(preferences, strings, feedUrl, key, currentVersion, dryRun);
    }

    // MARK: settings

    public void SetChecksAutomatically(bool on) => preferences.UpdateWindows(p => p.ChecksForUpdates = on);

    public void SetInstallsAutomatically(bool on) => preferences.UpdateWindows(p => p.InstallsUpdates = on);

    // MARK: checking

    /// <summary>
    /// Called every tick: an automatic check once a day while checking is on, unless an update already waits; and once at
    /// launch when a download from before the relaunch wasn't installed (it is fetched and verified again, keeping its
    /// ready time).
    /// </summary>
    public void Tick(DateTimeOffset now)
    {
        if (busy || !ChecksAutomatically || ReadyVersion is not null) return;
        var lookAgain = !checkedThisLaunch && UpdateInstallGate.RememberedStillAhead(preferences.Windows.UpdateReadyVersion, CurrentVersion);
        if (!lookAgain && LastCheck is { } last && now - last < CheckInterval && now >= last) return;
        _ = Check(userInitiated: false);
    }

    /// <summary>"Check for Updates…", "Check Now", and "Update available": a check that says what it found.</summary>
    public void CheckNow()
    {
        if (busy) return;
        _ = Check(userInitiated: true);
    }

    async Task Check(bool userInitiated)
    {
        busy = true;
        checkedThisLaunch = true;
        try
        {
            preferences.UpdateWindows(p => p.LastUpdateCheck = DateTimeOffset.Now);
            var (found, problem) = await Read();
            if (problem is not null)
            {
                Problem(problem);
                if (userInitiated) Tell(strings.T("menu.checkForUpdates").TrimEnd('…'), strings.T("update.failed.windows"));
                return;
            }
            if (found is not { } item)
            {
                Log.Write($"updates: nothing newer than {CurrentVersion}");
                if (WaitingUpdate is not null) WaitingUpdate = null;
                if (preferences.Windows.UpdateReadyVersion is not null) ForgetRemembered();
                if (userInitiated) Tell(strings.T("menu.checkForUpdates").TrimEnd('…'), strings.F("update.upToDate.windows", AppPaths.AppName, CurrentVersion));
                return;
            }
            Log.Write($"updates: {item.Version} is available");
            if (userInitiated)
            {
                WaitingUpdate = null;
                var answer = UninstallDialog.Ask(strings.F("menu.updateAvailable", AppPaths.AppName, item.Version).TrimEnd('…'),
                    strings.T("update.install.body.windows"),
                    [strings.F("menu.restartToUpdate", AppPaths.AppName, item.Version), strings.T("usage.offer.notNow")], DialogStyle.Informational);
                if (answer != 0)
                {
                    if (!InstallsAutomatically) WaitingUpdate = item.Version;
                    else await Download(item);
                    return;
                }
                if (await Download(item)) Install(DateTimeOffset.Now);
                else Tell(strings.T("menu.checkForUpdates").TrimEnd('…'), strings.T("update.failed.windows"));
                return;
            }
            if (InstallsAutomatically) await Download(item);
            else WaitingUpdate = item.Version;
        }
        finally
        {
            busy = false;
            Changed?.Invoke();
        }
    }

    /// <summary>The feed's Windows item newer than this copy, or why the feed couldn't be read.</summary>
    async Task<((string Version, string Url, string EdSignature, long Length)? Item, string? Problem)> Read()
    {
        try
        {
            using var response = await feedHttp.GetAsync(FeedUrl, HttpCompletionOption.ResponseContentRead);
            // A private repository's release files need credentials: 404 (or 401/403) is "nothing new".
            if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            {
                LogOnce($"feed {(int)response.StatusCode}", $"updates: the feed answered {(int)response.StatusCode} (a private repository?); nothing new, next check in a day");
                return (null, null);
            }
            if (!response.IsSuccessStatusCode) return (null, $"the feed answered {(int)response.StatusCode}");
            var xml = await response.Content.ReadAsStringAsync();
            return (UpdateFeed.PickWindowsItem(xml, CurrentVersion), null);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or IOException)
        {
            return (null, "could not read the feed: " + e.Message);
        }
    }

    /// <summary>Downloads the installer to %TEMP% and keeps it only if its EdDSA signature is the Mac key's.</summary>
    async Task<bool> Download((string Version, string Url, string EdSignature, long Length) item)
    {
        if (ReadyVersion == item.Version && readyFile is not null && File.Exists(readyFile)) return true;
        try
        {
            if (item.Length > MaxDownload) throw new IOException($"the installer is too large ({item.Length} bytes)");
            // Read whole by the client, so its MaxResponseContentBufferSize (MaxDownload) stops anything larger.
            using var response = await downloadHttp.GetAsync(item.Url, HttpCompletionOption.ResponseContentRead);
            response.EnsureSuccessStatusCode();
            var bytes = await response.Content.ReadAsByteArrayAsync();
            if (item.Length > 0 && bytes.LongLength != item.Length)
            {
                Problem($"refused the {item.Version} download: {bytes.LongLength} bytes, the feed says {item.Length}");
                return false;
            }
            if (!UpdateFeed.VerifySignature(bytes, item.EdSignature, PublicKey))
            {
                Problem($"refused the {item.Version} download: its EdDSA signature doesn't match the public key");
                return false;
            }
            var folder = DownloadFolder;
            Directory.CreateDirectory(folder);
            foreach (var old in Directory.EnumerateFiles(folder, "Pinch-*-setup.exe")) TryDelete(old);
            var file = Path.Combine(folder, $"Pinch-{item.Version}-setup.exe");
            await File.WriteAllBytesAsync(file, bytes);
            if (!OwnVersionAccepted(file, item.Version))
            {
                TryDelete(file);
                return false;
            }
            readyFile = file;
            readySignature = item.EdSignature;
            readyFeedVersion = item.Version;
            // The day's patience counts from the first time this version was ready, across relaunches.
            var now = DateTimeOffset.Now;
            gate.Ready(item.Version, now, UpdateInstallGate.ReadySinceFor(item.Version, now, preferences.Windows.UpdateReadyVersion, preferences.Windows.UpdateReadySince));
            preferences.UpdateWindows(p =>
            {
                p.UpdateReadyVersion = item.Version;
                p.UpdateReadySince = gate.ReadySince;
            });
            WaitingUpdate = null;
            Log.Write($"updates: {item.Version} downloaded and verified ({bytes.LongLength} bytes); waiting for a quiet moment");
            return true;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or IOException or UnauthorizedAccessException)
        {
            Problem($"could not download {item.Version}: {e.Message}");
            return false;
        }
    }

    // MARK: installing

    /// <summary>Called every tick: installs the ready update on its own only while automatic installs are on and the user is away.</summary>
    public void InstallIfQuiet(double idleSeconds, bool hasPendingWork, bool blocked, DateTimeOffset now)
    {
        if (gate.ShouldInstallQuietly(idleSeconds, hasPendingWork, blocked, InstallsAutomatically, now)) Install(now);
    }

    /// <summary>"Restart to Update".</summary>
    public void InstallNowFromMenu() => Install(DateTimeOffset.Now);

    /// <summary>
    /// The user quits Pinch (the menu's Quit; not uninstall, not Windows signing out): a ready update installs now, with
    /// Pinch staying quit (Mac spec §5.10). Called right before Pinch shuts down.
    /// </summary>
    public void InstallOnQuit(bool blocked)
    {
        if (!gate.ShouldInstallOnQuit(InstallsAutomatically, blocked)) return;
        Log.Write($"updates: quitting with {ReadyVersion} ready: installing it");
        Run(DateTimeOffset.Now, relaunch: false);
    }

    void Install(DateTimeOffset now)
    {
        if (!gate.MayAttempt(now)) return;
        Run(now, relaunch: true);
    }

    /// <summary>
    /// Runs the verified installer: with <paramref name="relaunch"/> Pinch is closed and started again (the relaunch
    /// mark first); without it (quit), Pinch stays quit.
    /// </summary>
    void Run(DateTimeOffset now, bool relaunch)
    {
        if (readyFile is not { } file || readySignature is not { } signature || readyFeedVersion is not { } version) return;
        gate.Attempted(now);
        var switches = relaunch ? InstallerSwitches : QuitInstallerSwitches;
        // Checked again right before it runs (the file sat in %TEMP% while it waited), through a handle that lets others
        // only read it, kept open until the installer has started: nothing can change or replace it in between.
        FileStream handle;
        byte[] bytes;
        try
        {
            handle = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read);
            bytes = new byte[handle.Length];
            handle.ReadExactly(bytes);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Problem($"the downloaded update can't be opened ({e.Message}); it downloads again");
            Forget();
            return;
        }
        using (handle)
        {
            if (!UpdateFeed.VerifySignature(bytes, signature, PublicKey))
            {
                Problem("refused to run the downloaded update: its file changed since it was verified");
                Forget();
                return;
            }
            if (!OwnVersionAccepted(file, version))
            {
                Forget();
                return;
            }
            var command = $"\"{file}\" {string.Join(' ', switches)}";
            if (DryRun)
            {
                LogOnce("dry run " + command, relaunch
                    ? $"updates: dry run: would mark the relaunch and run {command}"
                    : $"updates: dry run: would run, on quit, {command}");
                return;
            }
            Log.Write(relaunch ? $"updates: installing {ReadyVersion} and relaunching: {command}" : $"updates: installing {ReadyVersion} as Pinch quits: {command}");
            if (relaunch) preferences.UpdateWindows(p => p.UpdateRelaunchMarkedAt = now);
            try
            {
                var info = new ProcessStartInfo(file) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(file)! };
                foreach (var argument in switches) info.ArgumentList.Add(argument);
                Process.Start(info)?.Dispose();
            }
            catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
            {
                if (relaunch) preferences.UpdateWindows(p => p.UpdateRelaunchMarkedAt = null);
                Problem("could not run the installer: " + e.Message);
            }
        }
    }

    /// <summary>
    /// The signed installer's own version (its ProductVersion: Inno's <c>AppVersion</c>, from VERSION) must be the feed's
    /// and newer than this copy (<see cref="UpdateFeed.AcceptVersion"/>): the feed's version isn't signed.
    /// </summary>
    bool OwnVersionAccepted(string file, string feedVersion)
    {
        string? own;
        try { own = FileVersionInfo.GetVersionInfo(file).ProductVersion; }
        catch (Exception e) when (e is FileNotFoundException or IOException) { own = null; }
        if (UpdateFeed.AcceptVersion(feedVersion, own, CurrentVersion)) return true;
        Problem($"refused the {feedVersion} download: the installer itself is version \"{own ?? "none"}\" (this copy is {CurrentVersion})");
        return false;
    }

    static void TryDelete(string file)
    {
        try { File.Delete(file); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    void Forget()
    {
        gate.Clear();
        readyFile = null;
        readySignature = null;
        readyFeedVersion = null;
        Changed?.Invoke();
    }

    /// <summary>Whether this launch is Pinch coming back from installing an update (the Mac's <c>takeRelaunchMark</c>). Clears the mark.</summary>
    public static bool TakeRelaunchMark(PreferencesStore preferences, DateTimeOffset now)
    {
        var mark = preferences.Windows.UpdateRelaunchMarkedAt;
        if (mark is null) return false;
        preferences.UpdateWindows(p => p.UpdateRelaunchMarkedAt = null);
        return QuietInstall.IsRelaunchAfterUpdate(mark, now);
    }

    // MARK: messages

    void Problem(string message) => LogOnce(message, "updates: " + message);

    /// <summary>Each problem once per run: a feed that stays unreadable doesn't fill the log every day.</summary>
    void LogOnce(string key, string line)
    {
        if (loggedProblems.Add(key)) Log.Write(line);
    }

    void Tell(string title, string body) => UninstallDialog.Ask(title, body, [strings.T("onboarding.done")], DialogStyle.Informational);

    public void Dispose()
    {
        feedHttp.Dispose();
        downloadHttp.Dispose();
    }
}
