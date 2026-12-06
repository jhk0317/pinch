using System.IO;
using Pinch.Core;

namespace Pinch.App;

/// <summary>
/// <c>Pinch.exe --write-dev-settings &lt;settings&gt; &lt;helper&gt;</c>: Pinch's hooks (Windows exec form) and a
/// status line in a development copy of Claude Code's settings, for <c>claude --settings &lt;file&gt;</c>. The
/// status line is installed in the Windows form (<see cref="WindowsStatusLineCommand"/>).
/// Never used on the user's real settings file.
/// </summary>
public static class DevSettings
{
    public static int Write(string settingsPath, string helperPath)
    {
        try
        {
            var existing = File.Exists(settingsPath) ? File.ReadAllText(settingsPath) : null;
            var withHooks = HookInstaller.Install(existing, HookInstaller.WindowsEntry(helperPath));
            var withLine = StatusLineInstaller.Install(withHooks, helperPath,
                new WindowsStatusLineCommand(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)));
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(settingsPath))!);
            File.WriteAllText(settingsPath, withLine);
            return 0;
        }
        catch (Exception e)
        {
            Console.Error.WriteLine("could not write the development settings: " + e.Message);
            return 1;
        }
    }

    /// <summary>
    /// <c>Pinch.exe --wsl-dev-install</c>: hooks and status line into each installable distro's settings file as
    /// redirected by <see cref="WslEnvironments.SettingsDirOverrideKey"/>. Refused (exit 2) without that and
    /// <c>NOTIFIER_ROOT</c>, so it can only ever write test files.
    /// </summary>
    public static int InstallWsl(IReadOnlyDictionary<string, string> env)
    {
        var dir = env.GetValueOrDefault(WslEnvironments.SettingsDirOverrideKey);
        if (string.IsNullOrWhiteSpace(dir) || string.IsNullOrWhiteSpace(env.GetValueOrDefault(AppPaths.RootOverrideKey)))
        {
            Console.Error.WriteLine($"--wsl-dev-install needs {AppPaths.RootOverrideKey} and {WslEnvironments.SettingsDirOverrideKey}");
            return 2;
        }
        var paths = AppPaths.Default(env);
        var code = 0;
        foreach (var e in WslEnvironments.List(env))
        {
            if (!e.SettingsUncPath.StartsWith(Path.GetFullPath(dir), StringComparison.OrdinalIgnoreCase)) return 2;   // belt and braces
            if (!e.Installable)
            {
                Console.WriteLine($"{e.Distro}: skipped ({e.ReasonKey})");
                continue;
            }
            try
            {
                var setup = new WslHookSetup(paths, e, Path.Combine(AppContext.BaseDirectory, AppPaths.HelperFileName));
                var hooks = setup.Install();
                var line = setup.InstallStatusLine();
                Console.WriteLine($"{e.Distro}: installed in {e.SettingsUncPath} (backups {hooks ?? "none"}, {line ?? "none"})");
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"{e.Distro}: {ex.Message}");
                code = 1;
            }
        }
        return code;
    }
}
