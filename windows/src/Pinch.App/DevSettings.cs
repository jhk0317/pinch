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
}
