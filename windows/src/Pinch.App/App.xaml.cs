using System.Collections;
using System.Windows;

namespace Pinch.App;

/// <summary>
/// Entry point. <c>--self-test</c> checks that everything the app needs loads and exits with 0 (CI);
/// <c>--write-dev-settings &lt;settings&gt; &lt;helper&gt;</c> writes Pinch's hooks and status line into a
/// development copy of Claude Code's settings (windows/tools/dev-run.ps1). Otherwise it runs.
/// </summary>
public partial class App : Application
{
    AppModel? model;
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
        if (args.Length >= 3 && args[0] == "--write-dev-settings")
        {
            Shutdown(DevSettings.Write(args[1], args[2]));
            return;
        }
        if (args.Length > 0)
        {
            // An unknown switch never starts the real app (it would use the real data folder).
            SelfTest.AttachParentConsole();
            Console.Error.WriteLine("Pinch: unknown arguments: " + string.Join(' ', args));
            Shutdown(2);
            return;
        }
        model = new AppModel(Dispatcher, Environment(), AppContext.BaseDirectory);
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

    protected override void OnExit(ExitEventArgs e)
    {
        foreach (var part in parts) part.Dispose();
        model?.Dispose();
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
