using System.Text;

namespace Pinch.Core;

/// <summary>
/// The Windows form of Pinch's status line command: <c>~/AppData/Local/Pinch/bin/notifier-hook.exe statusline [base64]</c>.
/// Claude Code runs it through Git Bash on one machine and PowerShell on another; both expand a leading <c>~</c> and
/// run a bare program path, so a path with Hangul or spaces in the user name needs no quoting. A helper outside the
/// user profile is written quoted with forward slashes.
/// </summary>
public sealed class WindowsStatusLineCommand(string userProfile) : IStatusLineCommand
{
    static readonly char[] Unsafe = " \"'`$&();".ToCharArray();
    readonly string profile = userProfile.Replace('\\', '/').TrimEnd('/');

    /// <summary>The command's program part, as it appears in the command.</summary>
    public string Marker(string helperPath)
    {
        var path = HookInstaller.WindowsCommand(helperPath);
        if (profile.Length > 0 && path.StartsWith(profile + "/", StringComparison.OrdinalIgnoreCase))
        {
            var rest = path[profile.Length..];
            if (rest.IndexOfAny(Unsafe) < 0) return "~" + rest;
        }
        return $"\"{path}\"";
    }

    public string Build(string helperPath, string? previous)
    {
        var chained = previous is null ? "" : " " + Convert.ToBase64String(Encoding.UTF8.GetBytes(previous));
        return $"{Marker(helperPath)} {StatusLineInstaller.Mode}{chained}";
    }

    public bool IsOurs(string command, string marker) => command.StartsWith($"{marker} {StatusLineInstaller.Mode}", StringComparison.Ordinal);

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
