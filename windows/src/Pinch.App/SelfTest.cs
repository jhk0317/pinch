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
                return model.Health == HookHealth.NotInstalled;
            });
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
