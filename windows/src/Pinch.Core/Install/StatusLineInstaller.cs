using System.Text;
using System.Text.Json.Nodes;

namespace Pinch.Core;

/// <summary>
/// How Pinch's status line command looks on one system. The replaced status line (its settings object,
/// as text) rides along base64-encoded right after the word <c>statusline</c>, so each settings file can
/// restore its own.
/// </summary>
public interface IStatusLineCommand
{
    string Build(string helperPath, string? previous);
    /// <summary>This copy's line (by its marker).</summary>
    bool IsOurs(string command, string marker);
    /// <summary>Any copy of Pinch's line.</summary>
    bool IsPinch(string command);
    /// <summary>
    /// The status line this command carries (settings text), or null. Each form reads back what its own
    /// <see cref="Build"/> wrote: if this fails, uninstalling would drop the user's line for good.
    /// </summary>
    string? Carried(string command);
}

/// <summary>The Mac form (<c>[ -x "…" ] &amp;&amp; "…" statusline &lt;base64&gt; || true</c>), kept for parity with the Mac's vectors.</summary>
public sealed class MacStatusLineCommand : IStatusLineCommand
{
    public string Build(string helperPath, string? previous)
    {
        var quoted = $"\"{HookInstaller.MacMarker(helperPath)}\"";
        var chained = previous is null ? "" : " " + Convert.ToBase64String(Encoding.UTF8.GetBytes(previous));
        return $"[ -x {quoted} ] && {quoted} {StatusLineInstaller.Mode}{chained} || true";
    }

    public bool IsOurs(string command, string marker) => command.Contains($"\"{marker}\" {StatusLineInstaller.Mode}", StringComparison.Ordinal);

    public bool IsPinch(string command) =>
        command.Contains(HookInstaller.Marker, StringComparison.Ordinal) && command.Contains($"\" {StatusLineInstaller.Mode}", StringComparison.Ordinal);

    public string? Carried(string command)
    {
        var at = command.IndexOf($"\" {StatusLineInstaller.Mode} ", StringComparison.Ordinal);
        if (at < 0) return null;
        var rest = command[(at + StatusLineInstaller.Mode.Length + 3)..];
        var space = rest.IndexOf(' ');
        return StatusLineInstaller.CarriedText(space < 0 ? rest : rest[..space]);
    }
}

/// <summary>Pinch as Claude Code's status line (Mac spec §5.11). Port of <c>StatusLineInstaller.swift</c>.</summary>
public static class StatusLineInstaller
{
    public const string Mode = "statusline";

    public static string Install(string? settings, string helperPath, IStatusLineCommand form)
    {
        var root = HookInstaller.Load(settings);
        string? previous = null;
        JsonNode? padding = null;
        if (root.ContainsKey("statusLine"))
        {
            if (root["statusLine"] is not JsonObject existing) throw new InstallerException("unexpectedShape:statusLine");
            previous = CommandOf(existing) is { } current && form.IsPinch(current)
                ? form.Carried(current)                     // reinstalling: keep carrying the original
                : OrderedJson.Serialize(existing);
            padding = existing["padding"]?.DeepClone();
        }
        var line = new JsonObject { ["type"] = "command", ["command"] = form.Build(helperPath, previous) };
        if (padding is not null) line["padding"] = padding;
        OrderedJson.Set(root, "statusLine", line);
        return OrderedJson.Serialize(root);
    }

    /// <summary>Puts the carried status line back, or removes ours; someone else's line is left as it was (text unchanged).</summary>
    public static string Uninstall(string settings, string marker, IStatusLineCommand form)
    {
        var root = HookInstaller.Load(settings);
        if (root["statusLine"] is not JsonObject line || CommandOf(line) is not { } current || !form.IsOurs(current, marker)) return settings;
        if (form.Carried(current) is { } previous && OrderedJson.TryParse(previous) is JsonObject restored)
        {
            OrderedJson.Set(root, "statusLine", restored.DeepClone());
            return OrderedJson.Serialize(root);
        }
        root.Remove("statusLine");
        return OrderedJson.Serialize(root);
    }

    public static bool IsInstalled(string settings, string marker, IStatusLineCommand form) =>
        OrderedJson.TryParse(settings) is JsonObject root && root["statusLine"] is JsonObject line && CommandOf(line) is { } c && form.IsOurs(c, marker);

    /// <summary>The status line Pinch's (any copy's) line carries, as settings text.</summary>
    public static string? Previous(string settings, IStatusLineCommand form) =>
        OrderedJson.TryParse(settings) is JsonObject root && root["statusLine"] is JsonObject line && CommandOf(line) is { } c && form.IsPinch(c)
            ? form.Carried(c) : null;

    /// <summary>The command of the status line carried in <paramref name="argument"/>; null when garbled or empty.</summary>
    public static string? PreviousCommand(string argument) =>
        CarriedText(argument) is { } text && OrderedJson.TryParse(text) is JsonObject o && o["command"] is JsonValue v
            && v.TryGetValue(out string? command) && command.Length > 0 ? command : null;

    static string? CommandOf(JsonObject line) => line["command"] is JsonValue v && v.TryGetValue(out string? s) ? s : null;

    /// <summary>Strict base64 of UTF-8 text, like Swift's <c>Data(base64Encoded:)</c> + <c>String(data:encoding:.utf8)</c>.</summary>
    public static string? CarriedText(string argument)
    {
        if (argument.Length % 4 != 0 || argument.Any(char.IsWhiteSpace)) return null;
        var buffer = new byte[argument.Length];
        if (!Convert.TryFromBase64String(argument, buffer, out var length)) return null;
        try { return new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(buffer, 0, length); }
        catch (DecoderFallbackException) { return null; }
    }
}
