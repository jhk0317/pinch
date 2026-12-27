using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using Pinch.Core;

namespace Pinch.App;

/// <summary>
/// <c>Pinch.exe --self-test</c>: loads the skin, the words, the sounds, builds the visible parts hidden and
/// drains an empty spool in a temporary data folder. Exit code 0 when everything works; the failures are
/// printed to the console that started it.
/// </summary>
public static partial class SelfTest
{
    public static int Run(Dispatcher dispatcher)
    {
        AttachConsole(-1);
        var failures = new List<string>();
        void Check(string what, Func<bool> test)
        {
            try
            {
                if (!test()) failures.Add(what);
            }
            catch (Exception e)
            {
                failures.Add($"{what}: {e.GetType().Name}: {e.Message}");
            }
        }

        var appDir = AppContext.BaseDirectory;
        Check("skin loads", () => Skin.Load(Path.Combine(appDir, "Skins", "clawd", "skin.json")).Width == 16);
        Check("Codex's skin loads", () => Skin.Load(Path.Combine(appDir, "Skins", "codex", "skin.json")).Width == 16);
        Check("English words", () => Strings.Load(appDir, new CultureInfo("en-US")).T("bubble.done") == "%@ is done!");
        Check("Korean words", () => Strings.Load(appDir, new CultureInfo("ko-KR")).T("state.done") == "끝남");
        var sounds = Path.Combine(appDir, "Sounds");
        if (Directory.Exists(sounds))
            foreach (var id in SoundCatalog.All)
                foreach (var kind in new[] { AlertKind.Done, AlertKind.Waiting })
                    Check($"sound {id} {kind}", () => SoundFiles.Variants(sounds, id, kind).Count > 0);
        else
            Console.WriteLine("self-test: no Sounds folder (render them with tools/sounds); skipped");

        var root = Path.Combine(Path.GetTempPath(), "pinch-selftest-" + Guid.NewGuid().ToString("N"));
        try
        {
            var env = new Dictionary<string, string>(App.Environment(), StringComparer.OrdinalIgnoreCase)
            {
                ["NOTIFIER_ROOT"] = root,
                ["NOTIFIER_CLAUDE_SETTINGS"] = Path.Combine(root, "no-settings.json"),
                [CodexHomeLocator.OverrideKey] = Path.Combine(root, "no-codex"),
            };
            env.Remove("NOTIFIER_OPEN");
            using var model = new AppModel(dispatcher, env, appDir);
            Check("empty spool drains", () =>
            {
                model.Drain(quiet: false);
                return model.Store.Sessions.Count == 0;
            });
            Check("health without settings is not installed", () =>
            {
                model.CheckHealth();
                return Enum.GetValues<Agent>().All(a => model.Of(a).Health == HookHealth.NotInstalled);
            });
            Check("usage is off without Pinch's status line", () => !model.UsageInstalled && model.Usage is null);
            Check("the update feed and EdDSA key from Config/app.env are embedded", () =>
                Updates.Updater.Embedded("FeedUrl") is { } feed && feed.StartsWith("https://", StringComparison.Ordinal) && feed.EndsWith("/appcast.xml", StringComparison.Ordinal)
                && Updates.Updater.Embedded("SparklePublicKey") is { } key && UpdateFeed.IsPublicKey(key));
            Check("an Ed25519 signature checks (BouncyCastle loads)", () =>
                !UpdateFeed.VerifySignature([1, 2, 3], Convert.ToBase64String(new byte[64]), Updates.Updater.Embedded("SparklePublicKey") ?? ""));
            Check("windows and processes can be listed (navigation)", () =>
                Navigation.ProcessWindows.SelfAndAncestors(System.Environment.ProcessId).Count > 0
                && Navigation.ProcessWindows.TopLevelWindows() is not null
                && Navigation.WindowsTerminalTabs.Windows() is not null);
            Check("focus reader reads without terminal state", () =>
                new Navigation.FocusReader().Read(needTerminalState: false).State.ForegroundTabs.Count == 0);
            Check("status line setup round-trips a settings file", () =>
            {
                var paths = new AppPaths(Path.Combine(root, "setup"));
                var settings = Path.Combine(root, "setup-settings.json");
                const string original = "{\n  \"statusLine\": {\n    \"type\": \"command\",\n    \"command\": \"echo mine\"\n  }\n}\n";
                File.WriteAllText(settings, original);
                var fakeHelper = Path.Combine(root, "fake-helper.exe");
                File.WriteAllText(fakeHelper, "helper");
                var setup = new StatusLineSetup(paths, settings, @"C:\Users\someone", fakeHelper);
                if (setup.IsInstalled) return false;
                var backup = setup.Install(new AppPreferences(), model.Strings);
                var installed = setup.IsInstalled && backup is not null && File.Exists(backup) && File.Exists(paths.StatusLineConfig)
                    && StatusLineInstaller.Previous(File.ReadAllText(settings), new WindowsStatusLineCommand(@"C:\Users\someone")) is not null;
                File.WriteAllText(paths.UsageFile, "{}");
                setup.Uninstall();
                return installed && !setup.IsInstalled && File.ReadAllText(settings).Contains("echo mine", StringComparison.Ordinal)
                    && !File.Exists(paths.StatusLineConfig) && !File.Exists(paths.UsageFile);
            });
            Check("status line is not installed without a helper, settings untouched", () =>
            {
                var paths = new AppPaths(Path.Combine(root, "no-helper"));
                var settings = Path.Combine(root, "no-helper-settings.json");
                const string original = "{\n  \"model\": \"opus\"\n}\n";
                File.WriteAllText(settings, original);
                var setup = new StatusLineSetup(paths, settings, @"C:\Users\someone", Path.Combine(root, "missing", "notifier-hook.exe"));
                try
                {
                    setup.Install(new AppPreferences(), model.Strings);
                    return false;
                }
                catch (HelperMissingException e)
                {
                    if (StatusLineSetup.Message(e, model.Strings) != model.Strings.T("error.helperMissing")
                        || model.Strings.T("error.helperMissing") == "error.helperMissing") return false;
                }
                return !setup.IsInstalled && File.ReadAllText(settings) == original
                    && Directory.GetFiles(root, "no-helper-settings*").Length == 1 && !File.Exists(paths.StatusLineConfig);
            });
            Check("hooks are not installed without a helper, settings untouched", () =>
            {
                var paths = new AppPaths(Path.Combine(root, "no-helper-hooks"));
                var settings = Path.Combine(root, "no-helper-hooks-settings.json");
                const string original = "{\n  \"model\": \"opus\"\n}\n";
                File.WriteAllText(settings, original);
                var setup = new HookSetup(paths, settings, Path.Combine(root, "missing", "notifier-hook.exe"));
                try
                {
                    setup.Install();
                    return false;
                }
                catch (HelperMissingException e)
                {
                    if (HookSetup.Message(e, model.Strings) != model.Strings.T("error.helperMissing")) return false;
                }
                return !setup.IsInstalled && File.ReadAllText(settings) == original
                    && Directory.GetFiles(root, "no-helper-hooks-settings*").Length == 1;
            });
            Check("WSL hooks and status line round-trip a CRLF settings file byte for byte", () =>
            {
                var paths = new AppPaths(Path.Combine(root, "wsl"));
                var settings = Path.Combine(root, "wsl-settings.json");
                var original = "{\r\n  \"model\": \"opus\",\r\n  \"statusLine\": {\r\n    \"type\": \"command\",\r\n    \"command\": \"echo mine\"\r\n  }\r\n}\r\n";
                File.WriteAllText(settings, original);
                var fakeHelper = Path.Combine(root, "fake-wsl-helper.exe");
                File.WriteAllText(fakeHelper, "helper");
                var setup = new WslHookSetup(paths, new WslEnvironment("Test-Distro", true, true, settings), fakeHelper);
                setup.Install();
                setup.InstallStatusLine();
                var text = File.ReadAllText(settings);
                var installed = setup.IsInstalled && setup.IsStatusLineInstalled && setup.Mentioned && text.Contains("\r\n", StringComparison.Ordinal)
                    && text.Contains("PINCH_WSL_DISTRO", StringComparison.Ordinal) && text.Contains("'/mnt/", StringComparison.Ordinal);
                var refused = false;
                try { new WslHookSetup(paths, new WslEnvironment("Off", false, true, settings), fakeHelper).Install(); }
                catch (InvalidOperationException) { refused = true; }
                setup.Uninstall();
                return installed && refused && File.ReadAllText(settings) == original && !setup.IsInstalled;
            });
            Check("usage on and off act on Windows and every WSL distro with the hooks, byte for byte back", () =>
            {
                var dir = Path.Combine(root, "usage-all");
                var windowsSettings = Path.Combine(dir, "windows-settings.json");
                var wslDir = Path.Combine(dir, "wsl");
                var usageEnv = new Dictionary<string, string>(env, StringComparer.OrdinalIgnoreCase)
                {
                    ["NOTIFIER_ROOT"] = Path.Combine(dir, "root"),
                    ["NOTIFIER_CLAUDE_SETTINGS"] = windowsSettings,
                    [WslEnvironments.SettingsDirOverrideKey] = wslDir,
                };
                using var usageModel = new AppModel(dispatcher, usageEnv, appDir);
                Directory.CreateDirectory(usageModel.Paths.Bin);
                if (!File.Exists(usageModel.Paths.HelperExecutable)) File.WriteAllText(usageModel.Paths.HelperExecutable, "helper");
                const string windowsOriginal = "{\n  \"statusLine\": {\n    \"type\": \"command\",\n    \"command\": \"echo win\"\n  }\n}\n";
                File.WriteAllText(windowsSettings, windowsOriginal);
                var distro = new WslEnvironment("Self-Test", true, true, WslStatus.SettingsUncPath("Self-Test", "/home/u", wslDir));
                var other = new WslEnvironment("No-Hooks", true, true, WslStatus.SettingsUncPath("No-Hooks", "/home/u", wslDir));
                Directory.CreateDirectory(Path.GetDirectoryName(distro.SettingsUncPath)!);
                Directory.CreateDirectory(Path.GetDirectoryName(other.SettingsUncPath)!);
                File.WriteAllText(distro.SettingsUncPath, "{\r\n  \"statusLine\": {\r\n    \"type\": \"command\",\r\n    \"command\": \"echo wsl\"\r\n  }\r\n}\r\n");
                const string otherOriginal = "{\n  \"model\": \"opus\"\n}\n";
                File.WriteAllText(other.SettingsUncPath, otherOriginal);
                usageModel.WslHooks(distro).Install();
                var withHooks = File.ReadAllText(distro.SettingsUncPath);
                usageModel.UseWslEnvironments([distro, other]);
                if (usageModel.TurnOnUsage() is not null) return false;
                var on = usageModel.UsageInstalled && usageModel.StatusLine.IsInstalled && usageModel.WslHooks(distro).IsStatusLineInstalled
                    && File.ReadAllText(other.SettingsUncPath) == otherOriginal
                    && usageModel.Wsl!.Single(e => e.Distro == "Self-Test").StatusLineInstalled;
                if (usageModel.TurnOffUsage() is not null) return false;
                return on && !usageModel.UsageInstalled && File.ReadAllText(windowsSettings) == windowsOriginal
                    && File.ReadAllText(distro.SettingsUncPath) == withHooks && usageModel.WslHooks(distro).IsInstalled;
            });
            Check("a WSL-only install is healthy, also after a restart, and broken once its hooks are gone", () =>
            {
                // Windows unticked in the first run: its settings file never gets the hooks; one distro (redirected) does.
                var dir = Path.Combine(root, "wsl-only");
                var wslDir = Path.Combine(dir, "wsl");
                var wslEnv = new Dictionary<string, string>(env, StringComparer.OrdinalIgnoreCase)
                {
                    ["NOTIFIER_ROOT"] = Path.Combine(dir, "root"),
                    ["NOTIFIER_CLAUDE_SETTINGS"] = Path.Combine(dir, "windows-settings.json"),
                    [WslEnvironments.SettingsDirOverrideKey] = wslDir,
                };
                var distro = new WslEnvironment("Self-Test", true, true, WslStatus.SettingsUncPath("Self-Test", "/home/u", wslDir));
                Directory.CreateDirectory(Path.GetDirectoryName(distro.SettingsUncPath)!);
                File.WriteAllText(distro.SettingsUncPath, "{\n  \"model\": \"opus\"\n}\n");
                bool installed;
                using (var first = new AppModel(dispatcher, wslEnv, appDir))
                {
                    first.Preferences.Update(p => p.OnboardingDone = true);
                    Directory.CreateDirectory(first.Paths.Bin);
                    if (!File.Exists(first.Paths.HelperExecutable)) File.WriteAllText(first.Paths.HelperExecutable, "helper");
                    first.WslHooks(distro).Install();
                    first.UseWslEnvironments([distro]);
                    first.CheckHealth();
                    installed = first.Of(Agent.Claude).Health == HookHealth.Ok && !first.HooksBroken(Agent.Claude);
                }
                // A restart: WSL isn't looked at until the user looks, the last look still counts.
                using var second = new AppModel(dispatcher, wslEnv, appDir);
                second.CheckHealth();
                var restarted = second.Wsl is null && second.Of(Agent.Claude).Health == HookHealth.Ok && !second.HooksBroken(Agent.Claude);
                second.UseWslEnvironments([distro]);
                second.RemoveWsl(second.Wsl!.Single());
                var removed = second.Of(Agent.Claude).Health == HookHealth.NotInstalled && second.HooksBroken(Agent.Claude);
                Console.WriteLine($"self-test: wsl-only installed {installed}, after restart {restarted}, after removal {removed}");
                return installed && restarted && removed && !File.Exists(Path.Combine(dir, "windows-settings.json"));
            });
            Check("hook setup round-trips a settings file", () =>
            {
                var paths = new AppPaths(Path.Combine(root, "hooks"));
                var settings = Path.Combine(root, "hooks-settings.json");
                const string original = "{\r\n  \"hooks\": {\r\n    \"Stop\": [ { \"hooks\": [ { \"type\": \"command\", \"command\": \"echo mine\" } ] } ]\r\n  }\r\n}\r\n";
                File.WriteAllText(settings, original);
                var fakeHelper = Path.Combine(root, "hooks-helper.exe");
                File.WriteAllText(fakeHelper, "v1");
                var setup = new HookSetup(paths, settings, fakeHelper);
                if (setup.IsInstalled || setup.Uninstall() is not null) return false;
                var backup = setup.Install();
                var installed = setup.IsInstalled && backup is not null && File.Exists(backup)
                    && File.ReadAllText(paths.HelperExecutable) == "v1" && setup.UpgradeIfNeeded() is null;
                var same = setup.RefreshHelper() == HelperRefresh.UpToDate;
                File.WriteAllText(fakeHelper, "v2");
                var copied = setup.RefreshHelper() == HelperRefresh.Copied && File.ReadAllText(paths.HelperExecutable) == "v2"
                    && Directory.GetFiles(paths.Bin).Length == 1;
                var removed = setup.Uninstall() is not null && !setup.IsInstalled;
                var text = File.ReadAllText(settings);
                return installed && same && copied && removed && text.Contains("echo mine", StringComparison.Ordinal)
                    && !text.Contains("notifier-hook", StringComparison.Ordinal) && text.Contains("\r\n", StringComparison.Ordinal);
            });
            Check("Codex's hooks round-trip a hooks file and leave Claude Code's alone", () =>
            {
                var dir = Path.Combine(root, "codex-hooks");
                var home = Path.Combine(dir, "codex home");
                Directory.CreateDirectory(home);
                var codexEnv = new Dictionary<string, string>(env, StringComparer.OrdinalIgnoreCase)
                {
                    ["NOTIFIER_ROOT"] = Path.Combine(dir, "root"),
                    ["NOTIFIER_CLAUDE_SETTINGS"] = Path.Combine(dir, "claude.json"),
                    [CodexHomeLocator.OverrideKey] = home,
                };
                using var codexModel = new AppModel(dispatcher, codexEnv, appDir);
                Directory.CreateDirectory(codexModel.Paths.Bin);
                if (!File.Exists(codexModel.Paths.HelperExecutable)) File.WriteAllText(codexModel.Paths.HelperExecutable, "helper");
                const string original = "{\n  \"hooks\": {\n    \"Stop\": [ { \"hooks\": [ { \"type\": \"command\", \"command\": \"echo mine\" } ] } ]\n  }\n}\n";
                File.WriteAllText(codexModel.CodexHooksPath, original);
                codexModel.Preferences.Update(p => { p.OnboardingDone = true; p.Agents = [Agent.Codex]; });
                var offered = !codexModel.OffersCodex;
                codexModel.InstallHooks(Agent.Codex, out var done);
                // Codex passes over hooks until the person trusts them: a step left, not broken.
                var installed = done && codexModel.Of(Agent.Codex).Health == HookHealth.Untrusted && !codexModel.HooksBroken(Agent.Codex)
                    && codexModel.Shown is [Agent.Codex] && File.ReadAllText(codexModel.CodexHooksPath).Contains("notifier-hook.exe", StringComparison.Ordinal);
                codexModel.RemoveHooks(Agent.Codex);
                var text = File.ReadAllText(codexModel.CodexHooksPath);
                return offered && installed && codexModel.Of(Agent.Codex).Health == HookHealth.NotInstalled && codexModel.HooksBroken(Agent.Codex)
                    && text.Contains("echo mine", StringComparison.Ordinal) && !text.Contains("notifier-hook", StringComparison.Ordinal)
                    && !File.Exists(codexModel.ClaudeSettingsPath) && !File.Exists(Path.Combine(home, "config.toml"));
            });
            Check("a second instance lock fails", () =>
            {
                var file = Path.Combine(root, "lock", ".lock");
                using var first = InstanceLock.Acquire(file);
                return first is not null && InstanceLock.Acquire(file) is null;
            });
            Check("settings path follows the override", () =>
                ClaudeSettingsLocator.Path(env, new AppPreferences { ClaudeSettingsPath = @"X:\picked.json" }) == env["NOTIFIER_CLAUDE_SETTINGS"]);
            Check("screen share detector reads", () =>
            {
                Console.WriteLine($"self-test: sharing {ScreenShareDetector.IsActive()} (duplicate {ScreenShareDetector.IsDuplicated()}, presenting {ScreenShareDetector.IsPresenting()})");
                return true;
            });
            Check("login item reads", () => !new LoginItem("Pinch (self-test)", Path.Combine(appDir, "Pinch.exe")).IsEnabled);
            var bundled = Path.Combine(appDir, AppPaths.HelperFileName);
            if (File.Exists(bundled))
                Check("helper self-test passes through the spool", () =>
                {
                    var paths = new AppPaths(Path.Combine(root, "helper"));
                    if (new HookSetup(paths, Path.Combine(root, "helper-settings.json"), bundled).RefreshHelper() != HelperRefresh.Copied) return false;
                    var test = new HelperSelfTest();
                    test.Run(paths);
                    var spool = new EventSpool(paths.Events);
                    var deadline = DateTimeOffset.Now + HelperSelfTest.Limit;
                    while (test.State == HelperSelfTestState.Running && DateTimeOffset.Now < deadline)
                    {
                        if (Directory.Exists(paths.Events)) test.Record(spool.Drain());
                        Thread.Sleep(100);
                    }
                    return test.State == HelperSelfTestState.Passed;
                });
            else
                Console.WriteLine("self-test: no notifier-hook.exe next to Pinch.exe (publish src/Pinch.Hook first); helper self-test skipped");
            Check("menu builds", () =>
            {
                var now = DateTimeOffset.Now;
                var reading = new UsageReading(new UsageWindow(42, now.AddHours(3)), new UsageWindow(11, now.AddDays(3)), now);
                var usage = new Menu.UsageSection(new UsageMenuState { Installed = true, Reading = reading }, model, new Menu.MenuTheme(true));
                var faces = Enum.GetValues<Agent>().ToDictionary(a => a,
                    a => (System.Windows.Media.ImageSource)new Taskbar.SpriteImages(Skin.Load(model.SkinPath(a))).Body("idle"));
                var entries = Menu.MenuBuilder.Build(model, faces, now).Append(new Menu.MenuEntry("", Custom: usage)).ToList();
                var window = new Menu.MenuWindow(entries, new RectD(0, 0, 0, 0), new Menu.MenuTheme(false));
                window.Close();
                return entries.Count > 3;
            });
            Check("settings window builds every tab", () =>
            {
                var window = new Settings.SettingsWindow(model);
                var ok = window.TabCount == 5 && Settings.AboutTab.Version != "?" && AppModel.SettingsDevAid("settings:3") == 3
                    && AppModel.SettingsDevAid("settings") == 0 && AppModel.SettingsDevAid("settings:9") is null;
                for (var i = 0; i < window.TabCount; i++)
                {
                    window.Select(i);
                    var view = window.TabView(i);
                    view.Measure(new System.Windows.Size(Settings.SettingsForm.Width, double.PositiveInfinity));
                    view.Arrange(new System.Windows.Rect(view.DesiredSize));
                    ok &= window.SelectedTab == i && view.DesiredSize.Height > 100 && view.Children.Count >= 1;
                }
                window.Close();
                return ok;
            });
            Check("onboarding window builds every step", () =>
            {
                var window = new Onboarding.OnboardingWindow(model);
                var ok = AppModel.OnboardingDevAid("onboarding") == 1 && AppModel.OnboardingDevAid("onboarding:4") == 4
                    && AppModel.OnboardingDevAid("onboarding:5") is null && AppModel.OnboardingDevAid("settings") is null;
                for (var step = 1; step <= 4; step++)
                {
                    window.Go(step);
                    var view = window.View;
                    view.Measure(new System.Windows.Size(Onboarding.OnboardingWindow.ContentWidth, double.PositiveInfinity));
                    view.Arrange(new System.Windows.Rect(view.DesiredSize));
                    ok &= window.Step == step && view.DesiredSize.Height > 150;
                }
                // Esc closes it like the close box, and the first run isn't finished by that.
                var closed = false;
                window.Closed += (_, _) => closed = true;
                using (var source = new System.Windows.Interop.HwndSource(new System.Windows.Interop.HwndSourceParameters("selftest")))
                    window.RaiseEvent(new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice, source, 0, System.Windows.Input.Key.Escape)
                        { RoutedEvent = System.Windows.Input.Keyboard.KeyDownEvent });
                ok &= closed;
                if (!closed) window.Close();
                // Building it never finishes the first run or touches the login item.
                return ok && !model.Prefs.OnboardingDone && model.LoginItem.ValueName == LoginItem.DevName;
            });
            // The widget reads the taskbar every 30 s for as long as Pinch runs. (No taskbar, as on a server: nothing to read.)
            Check("reading the taskbar again and again leaves no memory behind", () => Task.Run(() =>
            {
                // The first reads set things up once (some 400 blocks each); a leak goes on (it was 145 in every read).
                const int reads = 20, batches = 8;
                var left = 0.0;
                for (var batch = 0; batch < batches; batch++)
                {
                    var before = Native.HeapBlocks.Count();
                    for (var i = 0; i < reads; i++)
                        if (Taskbar.TaskbarLocator.Find() is null) return true;
                    left = (Native.HeapBlocks.Count() - before) / (double)reads;
                    if (left < 20) return true;
                }
                Console.WriteLine($"  {left:0.0} blocks of memory left per read");
                return false;
            }).GetAwaiter().GetResult());
            foreach (var part in Shell.Build(model, dispatcher, start: false))
                Check($"{part.GetType().Name} builds", () =>
                {
                    part.Dispose();
                    return true;
                });
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); }
            catch (IOException) { }
        }

        foreach (var failure in failures) Console.WriteLine("self-test FAILED: " + failure);
        Console.WriteLine(failures.Count == 0 ? "self-test: OK" : $"self-test: {failures.Count} failed");
        return failures.Count == 0 ? 0 : 1;
    }

    public static void AttachParentConsole() => AttachConsole(-1);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AttachConsole(int processId);
}
