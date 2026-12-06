using System.IO;
using System.Text.Json.Nodes;
using Pinch.Core;

namespace Pinch.App;

/// <summary>
/// <c>Pinch.exe --write-dev-settings &lt;settings&gt; &lt;helper&gt;</c>: Pinch's hooks (Windows exec form) and a
/// status line in a development copy of Claude Code's settings, for <c>claude --settings &lt;file&gt;</c>. The
/// final status line form is Plan 4's; this one is the quoted helper path, which Git Bash runs.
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
            var root = JsonNode.Parse(withHooks)!.AsObject();
            root["statusLine"] = new JsonObject
            {
                ["type"] = "command",
                ["command"] = $"\"{HookInstaller.WindowsCommand(helperPath)}\" {StatusLineInstaller.Mode}",
            };
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(settingsPath))!);
            File.WriteAllText(settingsPath, OrderedJson.Serialize(root));
            return 0;
        }
        catch (Exception e)
        {
            Console.Error.WriteLine("could not write the development settings: " + e.Message);
            return 1;
        }
    }
}
