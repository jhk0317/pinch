using System.Collections;
using System.Globalization;
using System.Windows;
using Pinch.Core;

namespace Pinch.App;

/// <summary>
/// Entry point. <c>--self-test</c> checks that everything the app needs loads and exits with 0 (CI);
/// <c>--write-dev-settings &lt;settings&gt; &lt;helper&gt;</c> writes Pinch's hooks and status line into a
/// development copy of Claude Code's settings (windows/tools/dev-run.ps1); <c>--login</c> is how the login item starts
/// it. Otherwise it runs, one copy per data folder.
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
        if (args.Length > 0 && !(args.Length == 1 && args[0] == "--login"))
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
            var strings = Strings.Load(AppContext.BaseDirectory, CultureInfo.CurrentUICulture);
            MessageBox.Show(strings.F("alert.alreadyRunning", AppPaths.AppName), AppPaths.AppName, MessageBoxButton.OK, MessageBoxImage.Information);
            Shutdown(0);
            return;
        }
        if (args.Length == 1) Log.Write("started at login");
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
