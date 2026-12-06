using System.Text;
using System.Text.Json.Nodes;

namespace Pinch.Core;

/// <summary>
/// Pinch's hook and status line inside one WSL distro (Windows spec §6.3): a shell-form command that calls the Windows
/// helper through <c>/mnt/&lt;drive&gt;/…</c> and passes the distro and the shell's parent PID (claude's) via WSLENV.
/// </summary>
public sealed class WslHookCommand : IStatusLineCommand
{
    const string EnvPrefix = "PINCH_WSL_DISTRO=\"$WSL_DISTRO_NAME\" PINCH_WSL_PID=\"$PPID\" WSLENV=\"PINCH_WSL_DISTRO:PINCH_WSL_PID:$WSLENV\"";

    public WslHookCommand(string distro, string helperWindowsPath)
    {
        Distro = distro;
        Marker = Escape(ToMnt(helperWindowsPath));
    }

    public string Distro { get; }
    /// <summary>The helper as WSL sees it, escaped for single quotes; what recognises our entries.</summary>
    public string Marker { get; }
    public string Command => $"{EnvPrefix} '{Marker}'";

    public JsonObject Entry(string evt) => new()
    {
        ["type"] = "command", ["command"] = Command, ["async"] = true, ["timeout"] = 10,
    };

    public bool IsOurs(string command) => command.Contains($"'{Marker}'", StringComparison.Ordinal);

    // IStatusLineCommand: the helper path argument is ignored, this form already knows its own.
    public string Build(string helperPath, string? previous)
    {
        var chained = previous is null ? "" : " " + Convert.ToBase64String(Encoding.UTF8.GetBytes(previous));
        return $"{Command} {StatusLineInstaller.Mode}{chained}";
    }

    public bool IsOurs(string command, string marker) => command.Contains($"'{marker}' {StatusLineInstaller.Mode}", StringComparison.Ordinal);

    public bool IsPinch(string command) => command.Contains($"notifier-hook.exe' {StatusLineInstaller.Mode}", StringComparison.Ordinal);

    public string? Carried(string command)
    {
        var key = $"' {StatusLineInstaller.Mode} ";
        var at = command.IndexOf(key, StringComparison.Ordinal);
        if (at < 0) return null;
        var rest = command[(at + key.Length)..];
        var space = rest.IndexOf(' ');
        return StatusLineInstaller.CarriedText(space < 0 ? rest : rest[..space]);
    }

    /// <summary><c>C:\Users\x\a.exe</c> becomes <c>/mnt/c/Users/x/a.exe</c>.</summary>
    public static string ToMnt(string windowsPath)
    {
        var p = windowsPath.Replace('\\', '/');
        return p.Length >= 2 && p[1] == ':' ? $"/mnt/{char.ToLowerInvariant(p[0])}{p[2..]}" : p;
    }

    static string Escape(string s) => s.Replace("'", "'\\''");
}
