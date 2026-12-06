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
        if (args.Length >= 3 && args[0] == "--write-dev-settings")
        {
            Shutdown(DevSettings.Write(args[1], args[2]));
            return;
        }
        model = new AppModel(Dispatcher, Environment(), AppContext.BaseDirectory);
        var power = new PowerWatcher();
        power.ScreensAsleepChanged += model.SetScreensAsleep;
        parts.Add(power);
        foreach (var part in Shell.Build(model)) parts.Add(part);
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
