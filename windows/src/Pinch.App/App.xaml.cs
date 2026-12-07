using System.Collections;
using System.Globalization;
using System.Windows;
using Pinch.Core;

namespace Pinch.App;

/// <summary>
/// Entry point. <c>--self-test</c> checks that everything the app needs loads and exits with 0 (CI);
/// <c>--write-dev-settings &lt;settings&gt; &lt;helper&gt;</c> writes Pinch's hooks and status line into a
/// development copy of Claude Code's settings (windows/tools/dev-run.ps1); <c>--uninstall-quiet</c> is the installer's
/// uninstaller's first step; <c>--login</c> is how the login item starts it, <c>--after-install</c> how the installer
/// does. Otherwise it runs, one copy per data folder.
/// </summary>
public partial class App : Application
{
    AppModel? model;
    InstanceLock? instanceLock;
    readonly List<IDisposable> parts = [];

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        var args = e.Args;
        if (args.Length >= 1 && args[0] == "--self-test")
        {
            Shutdown(SelfTest.Run(Dispatcher));
            return;
        }
        if (args.Length >= 1 && args[0] == "--taskbar-info")
        {
            // Dev aid: what the taskbar locator sees on this PC.
            SelfTest.AttachParentConsole();
            Console.WriteLine(Taskbar.TaskbarLocator.Find()?.ToString() ?? "no taskbar found");
            Shutdown(0);
            return;
        }
        if (args.Length >= 1 && args[0] == "--wt-tabs")
        {
            // Dev aid: the Windows Terminal windows' tabs as UI Automation shows them (read only, nothing selected).
            SelfTest.AttachParentConsole();
            Console.OutputEncoding = System.Text.Encoding.UTF8;
            Console.WriteLine(Navigation.WindowsTerminalTabs.Describe());
            Shutdown(0);
            return;
        }
        if (args.Length >= 1 && args[0] == "--wsl-info")
        {
            // Dev aid: the WSL distros as Pinch sees them (read only: probes inside each distro, reads its settings file).
            SelfTest.AttachParentConsole();
            Console.OutputEncoding = System.Text.Encoding.UTF8;
            var env = Environment();
            Console.WriteLine(WslEnvironments.Describe(env, AppPaths.Default(env)));
            Shutdown(0);
            return;
        }
        if (args.Length >= 1 && args[0] == "--wsl-dev-install")
        {
            // Dev aid: Pinch's hooks and status line into every installable distro's redirected settings file. Only a
            // development copy (NOTIFIER_ROOT) with NOTIFIER_WSL_SETTINGS_DIR set: never a distro's real file.
            SelfTest.AttachParentConsole();
            Shutdown(DevSettings.InstallWsl(Environment()));
            return;
        }
        if (args.Length >= 3 && args[0] == "--write-dev-settings")
        {
            Shutdown(DevSettings.Write(args[1], args[2]));
            return;
        }
        if (args.Length is 1 or 2 && args[0] == "--uninstall-quiet")
        {
            Shutdown(UninstallQuietly(args.Length == 2 ? args[1] : null));
            return;
        }
        if (args.Length > 0 && !(args.Length == 1 && args[0] is "--login" or AfterInstallSwitch))
        {
            // An unknown switch never starts the real app (it would use the real data folder).
            SelfTest.AttachParentConsole();
            Console.Error.WriteLine("Pinch: unknown arguments: " + string.Join(' ', args));
            Shutdown(2);
            return;
        }
        var environment = Environment();
        var paths = AppPaths.Default(environment);
        Log.Open(paths.Root);
        if (!TakeLock(paths))
        {
            // Another copy runs on this data folder: say so and leave before anything reads or drains the spool.
            Log.Write($"another copy is running (pid {System.Environment.ProcessId}); exit code 0");
            if (args.Length == 1 && args[0] == AfterInstallSwitch)
            {
                // The installer's "Run Pinch" and its restart of the copy it closed may both start one: no message.
                Shutdown(0);
                return;
            }
            var strings = Strings.Load(AppContext.BaseDirectory, CultureInfo.CurrentUICulture);
            MessageBox.Show(strings.F("alert.alreadyRunning", AppPaths.AppName), AppPaths.AppName, MessageBoxButton.OK, MessageBoxImage.Information);
            Shutdown(0);
            return;
        }
        if (args.Length == 1) Log.Write(args[0] == AfterInstallSwitch ? "started by the installer" : "started at login");
        // The installer closes Pinch to replace its files (Restart Manager) and starts it again afterwards: only an
        // app registered for restart is started again. Not after a crash or a hang (it would loop), not after a reboot.
        RegisterApplicationRestart(AfterInstallSwitch, RestartNoCrash | RestartNoHang | RestartNoReboot);
        model = new AppModel(Dispatcher, environment, AppContext.BaseDirectory);
        model.ReleaseInstanceLock = () =>
        {
            instanceLock?.Dispose();
            instanceLock = null;
        };
        // A bug in one corner of the UI is logged and survived: the app's job is to keep watching sessions.
        DispatcherUnhandledException += (_, ex) =>
        {
            Log.Write("unexpected error: " + ex.Exception);
            ex.Handled = true;
        };
        var power = new PowerWatcher();
        power.ScreensAsleepChanged += model.SetScreensAsleep;
        power.LockedChanged += model.SetLocked;
        parts.Add(power);
        parts.AddRange(Shell.Build(model, Dispatcher, start: true));
        model.Start();
    }

    /// <summary>
    /// <c>--uninstall-quiet [&lt;message file&gt;]</c>: run by the installer's uninstaller (windows/installer/Pinch.iss)
    /// before it removes the app. A running Pinch from this same folder is closed first (the data folder goes), then
    /// <see cref="AppModel.UninstallQuietly"/>. Exit 0 when done; 1 when it stopped before removing anything, with the
    /// place it stopped at on the message file's first line and the details after it (UTF-8), for the uninstaller's
    /// message.
    /// </summary>
    int UninstallQuietly(string? messageFile)
    {
        var environment = Environment();
        var paths = AppPaths.Default(environment);
        Log.Open(paths.Root);
        Log.Write($"uninstall (installer): started (pid {System.Environment.ProcessId})");
        StopOtherCopies();
        if (!TakeLock(paths)) Log.Write("uninstall (installer): another copy still holds the data folder; going on");
        try
        {
            model = new AppModel(Dispatcher, environment, AppContext.BaseDirectory);
            model.ReleaseInstanceLock = () =>
            {
                instanceLock?.Dispose();
                instanceLock = null;
            };
            if (model.UninstallQuietly() is not { } stop) return 0;
            WriteMessage(messageFile, stop.Place + "\n" + stop.Details);
            return 1;
        }
        catch (Exception e)
        {
            Log.Write("uninstall (installer) failed: " + e);
            WriteMessage(messageFile, paths.Root + "\n" + e.Message);
            return 1;
        }
    }

    static void WriteMessage(string? file, string text)
    {
        if (string.IsNullOrEmpty(file)) return;
        try { System.IO.File.WriteAllText(file, text, new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: true)); }
        catch (Exception e) when (e is System.IO.IOException or UnauthorizedAccessException) { Log.Write("could not write " + file + ": " + e.Message); }
    }

    /// <summary>Closes the other Pinch processes started from this same Pinch.exe (the user's running copy).</summary>
    static void StopOtherCopies()
    {
        var self = System.Environment.ProcessPath;
        if (self is null) return;
        foreach (var process in System.Diagnostics.Process.GetProcessesByName("Pinch"))
        {
            using (process)
            {
                try
                {
                    if (process.Id == System.Environment.ProcessId) continue;
                    if (!string.Equals(process.MainModule?.FileName, self, StringComparison.OrdinalIgnoreCase)) continue;
                    Log.Write($"uninstall (installer): closing the running copy (pid {process.Id})");
                    process.Kill();
                    process.WaitForExit(5000);
                }
                catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException)
                {
                    Log.Write($"uninstall (installer): could not close pid {process.Id}: {e.Message}");
                }
            }
        }
    }

    /// <summary>
    /// How the installer starts Pinch ("Run Pinch" at the end, and the restart of the copy it closed for an upgrade):
    /// like a plain start, but a copy already running is no reason for the "already running" message.
    /// </summary>
    const string AfterInstallSwitch = "--after-install";

    const uint RestartNoCrash = 1, RestartNoHang = 2, RestartNoReboot = 8;

    [System.Runtime.InteropServices.LibraryImport("kernel32.dll", StringMarshalling = System.Runtime.InteropServices.StringMarshalling.Utf16)]
    private static partial int RegisterApplicationRestart(string? commandLine, uint flags);

    /// <summary>
    /// The instance lock (Mac <c>InstanceLock</c>). False only when another copy truly holds it; an unexpected error
    /// (e.g. no access to the lock file) is logged and the app runs rather than not starting at all.
    /// </summary>
    bool TakeLock(AppPaths paths)
    {
        try
        {
            instanceLock = InstanceLock.Acquire(paths.LockFile);
            return instanceLock is not null;
        }
        catch (Exception e)
        {
            Log.Write("could not take the instance lock (" + e.GetType().Name + ": " + e.Message + "); running without it");
            return true;
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        foreach (var part in parts) part.Dispose();
        model?.Dispose();
        instanceLock?.Dispose();
        base.OnExit(e);
    }

    public static IReadOnlyDictionary<string, string> Environment()
    {
        var env = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (DictionaryEntry entry in System.Environment.GetEnvironmentVariables())
            if (entry.Key is string key && entry.Value is string value) env[key] = value;
        return env;
    }
}
