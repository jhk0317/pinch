using System.Text;

namespace Pinch.Core;

/// <summary>
/// The Windows form of Pinch's status line command: <c>~/AppData/Local/Pinch/bin/notifier-hook.exe statusline [base64]</c>.
/// Claude Code runs it through Git Bash on one machine and PowerShell on another; both expand a leading <c>~</c> and
/// run a bare program path, so a path with Hangul in the user name needs no quoting. A helper outside the user
/// profile is written as its absolute path with forward slashes, also unquoted (PowerShell cannot parse a quoted
/// program followed by arguments). Only a path with other characters is quoted.
/// </summary>
public sealed class WindowsStatusLineCommand(string userProfile) : IStatusLineCommand
{
    readonly string profile = userProfile.Replace('\\', '/').TrimEnd('/');

    // Allow-list: ASCII letters and digits, any non-ASCII letter, and / . _ - :
    static bool IsSafe(string text) => text.All(c =>
        c is (>= 'a' and <= 'z') or (>= 'A' and <= 'Z') or (>= '0' and <= '9') or '/' or '.' or '_' or '-' or ':'
        || (c > 127 && char.IsLetter(c)));

    /// <summary>The command's program part, as it appears in the command.</summary>
    public string Marker(string helperPath)
    {
        var path = HookInstaller.WindowsCommand(helperPath);
        if (profile.Length > 0 && path.StartsWith(profile + "/", StringComparison.OrdinalIgnoreCase))
        {
            var rest = path[profile.Length..];
            if (IsSafe(rest)) return "~" + rest;
        }
        if (IsSafe(path)) return path;
        // The quoted form runs in Git Bash only; PowerShell fails to parse it with arguments after it.
        return $"\"{path}\"";
    }

    public string Build(string helperPath, string? previous)
    {
        var chained = previous is null ? "" : " " + Convert.ToBase64String(Encoding.UTF8.GetBytes(previous));
        return $"{Marker(helperPath)} {StatusLineInstaller.Mode}{chained}";
    }

    public bool IsOurs(string command, string marker) => StartsWithWord(command, $"{marker} {StatusLineInstaller.Mode}");

    static bool StartsWithWord(string command, string prefix) =>
        command.StartsWith(prefix, StringComparison.Ordinal)
        && (command.Length == prefix.Length || command[prefix.Length] == ' ');

    public bool IsPinch(string command) =>
        command.Contains($"notifier-hook.exe {StatusLineInstaller.Mode}", StringComparison.Ordinal)
        || command.Contains($"notifier-hook.exe\" {StatusLineInstaller.Mode}", StringComparison.Ordinal);

    public string? Carried(string command)
    {
        var key = $" {StatusLineInstaller.Mode} ";
        var at = command.IndexOf(key, StringComparison.Ordinal);
        if (at < 0) return null;
        var rest = command[(at + key.Length)..];
        var space = rest.IndexOf(' ');
        return StatusLineInstaller.CarriedText(space < 0 ? rest : rest[..space]);
    }
}
