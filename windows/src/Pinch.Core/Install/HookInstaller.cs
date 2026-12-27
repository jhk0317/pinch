using System.Text.Json;
using System.Text.Json.Nodes;

namespace Pinch.Core;

/// <summary>
/// Adds and removes Pinch's hooks in Claude Code's settings.json (Mac spec §6.3–6.4), keeping everything
/// else as it was. Port of <c>HookInstaller.swift</c>. Works on text in the Mac's format; <see cref="SettingsFile"/>
/// handles the file (backup, BOM, line ends).
/// </summary>
public static class HookInstaller
{
    public static readonly IReadOnlyList<string> Events =
    [
        "SessionStart", "UserPromptSubmit", "PreToolUse", "PostToolUse", "PostToolUseFailure",
        "PermissionRequest", "Notification", "Stop", "SessionEnd",
    ];

    public static readonly IReadOnlySet<string> MatcherEvents =
        new HashSet<string> { "PreToolUse", "PostToolUse", "PostToolUseFailure", "PermissionRequest", "Notification" };

    /// <summary>Codex's events (https://developers.openai.com/codex/hooks). It has no <c>Notification</c>; <c>Interrupt</c> is Esc.</summary>
    public static readonly IReadOnlyList<string> CodexEvents =
        ["SessionStart", "UserPromptSubmit", "PreToolUse", "PostToolUse", "PermissionRequest", "Interrupt", "Stop", "SessionEnd"];

    /// <summary>Every command any copy of Pinch installs contains this (Mac and Windows paths alike).</summary>
    public const string Marker = "/bin/notifier-hook";

    const int TimeoutSeconds = 10;

    /// <summary>The Mac's shell form: runs the helper only while it exists (<c>[ -x … ] &amp;&amp; … || true</c>).</summary>
    public static string MacCommand(string helperPath)
    {
        var quoted = $"\"{MacMarker(helperPath)}\"";
        return $"[ -x {quoted} ] && {quoted} || true";
    }

    /// <summary>The helper path as it appears inside a Mac command (shell-escaped inside double quotes).</summary>
    public static string MacMarker(string helperPath)
    {
        var sb = new System.Text.StringBuilder();
        foreach (var c in helperPath)
        {
            if (c is '"' or '\\' or '$' or '`') sb.Append('\\');
            sb.Append(c);
        }
        return sb.ToString();
    }

    public static JsonObject MacEntry(string command) => new()
    {
        ["type"] = "command", ["command"] = command, ["async"] = true, ["timeout"] = TimeoutSeconds,
    };

    /// <summary>On Windows the command is the helper itself, with forward slashes (Windows spec §6.3).</summary>
    public static string WindowsCommand(string helperPath) => helperPath.Replace('\\', '/');

    /// <summary>Exec form: no shell, so spaces, Hangul and quotes in the path need no escaping.</summary>
    public static JsonObject WindowsEntry(string helperPath) => new()
    {
        ["type"] = "command", ["command"] = WindowsCommand(helperPath), ["args"] = new JsonArray(), ["async"] = true, ["timeout"] = TimeoutSeconds,
    };

    /// <summary>
    /// Codex runs its hooks through a shell, PowerShell or cmd depending on the PC: this form works in both, and does
    /// nothing when the helper is gone. Never change it in a release: Codex trusts a hook by its exact definition, so
    /// everyone would have to trust it again.
    /// </summary>
    public static string CodexCommand(string helperPath)
    {
        var quoted = $"\"{WindowsCommand(helperPath)}\"";
        return $"cmd /c if exist {quoted} {quoted} codex";
    }

    /// <summary>
    /// Codex runs <c>SessionEnd</c> in the foreground whatever it says, and warns when it says <c>async</c>. It gives
    /// <c>SessionEnd</c> and <c>Interrupt</c> 3 seconds at most. No matcher means every tool.
    /// </summary>
    static JsonObject CodexGroup(string e, string command)
    {
        var entry = new JsonObject { ["type"] = "command", ["command"] = command };
        if (e != "SessionEnd") entry["async"] = true;
        entry["timeout"] = e is "SessionEnd" or "Interrupt" ? 3 : TimeoutSeconds;
        return new JsonObject { ["hooks"] = new JsonArray(entry) };
    }

    /// <summary>Pinch's hooks in Codex's <c>hooks.json</c>, which has the same shape as Claude Code's settings.</summary>
    public static string InstallCodex(string? settings, string command) => Install(settings, CodexEvents, e => CodexGroup(e, command));

    /// <summary>Removes every copy's entries (any command with <see cref="Marker"/>), then adds <paramref name="entry"/> for each event.</summary>
    public static string Install(string? settings, JsonObject entry) => Install(settings, Events, e => Group(e, (JsonObject)entry.DeepClone()));

    static string Install(string? settings, IReadOnlyList<string> events, Func<string, JsonObject> group)
    {
        var root = Stripped(Load(settings), Marker);
        if (!root.ContainsKey("hooks")) root["hooks"] = new JsonObject();
        if (root["hooks"] is not JsonObject hooks) throw new InstallerException("unexpectedShape:hooks");
        foreach (var e in events)
        {
            if (!hooks.ContainsKey(e)) hooks[e] = new JsonArray();
            if (hooks[e] is not JsonArray groups) throw new InstallerException("unexpectedShape:hooks." + e);
            groups.Add((JsonNode)group(e));
        }
        return OrderedJson.Serialize(root);
    }

    public static string Uninstall(string settings, string marker = Marker) => OrderedJson.Serialize(Stripped(Load(settings), marker));

    public static bool IsInstalled(string settings, string command, Agent agent = Agent.Claude)
    {
        if (OrderedJson.TryParse(settings) is not JsonObject root || root["hooks"] is not JsonObject hooks) return false;
        return (agent == Agent.Codex ? CodexEvents : Events).All(e => hooks[e] is JsonArray groups && groups.Any(g =>
            g is JsonObject group && group["hooks"] is JsonArray entries && entries.Any(x => Command(x) == command)));
    }

    /// <summary>True when this copy's hooks are installed in an older command form that should be rewritten.</summary>
    public static bool NeedsUpgrade(string settings, string marker, string current)
    {
        if (OrderedJson.TryParse(settings) is not JsonObject root || root["hooks"] is not JsonObject hooks) return false;
        foreach (var (_, value) in hooks)
        {
            if (value is not JsonArray groups) continue;
            foreach (var g in groups)
                if (g is JsonObject group && group["hooks"] is JsonArray entries)
                    foreach (var x in entries)
                        if (Command(x) is { } c && c.Contains(marker, StringComparison.Ordinal) && c != current) return true;
        }
        return false;
    }

    static string? Command(JsonNode? entry) =>
        entry is JsonObject o && o["command"] is JsonValue v && v.TryGetValue(out string? s) ? s : null;

    static JsonObject Group(string e, JsonObject entry)
    {
        var group = new JsonObject();
        if (MatcherEvents.Contains(e)) group["matcher"] = "*";
        group["hooks"] = new JsonArray(entry);
        return group;
    }

    /// <summary>The settings root: <c>{}</c> for no file or only whitespace.</summary>
    public static JsonObject Load(string? settings)
    {
        if (settings is null || settings.All(c => c is ' ' or '\t' or '\n' or '\r')) return new JsonObject();
        if (!OrderedJson.TryParse(settings, out var root)) throw new InstallerException("invalidJSON");
        return root as JsonObject ?? throw new InstallerException("unexpectedShape:root");
    }

    /// <summary>Without the entries whose command contains <paramref name="marker"/>; containers emptied by that go too.</summary>
    static JsonObject Stripped(JsonObject root, string marker)
    {
        if (!root.ContainsKey("hooks")) return root;
        if (root["hooks"] is not JsonObject events) throw new InstallerException("unexpectedShape:hooks");
        var kept = new JsonObject();
        var removedAny = false;
        foreach (var (e, value) in events.ToList())
        {
            if (value is not JsonArray groups) throw new InstallerException("unexpectedShape:hooks." + e);
            var keptGroups = new JsonArray();
            var removedHere = false;
            foreach (var g in groups.ToList())
            {
                if (g is not JsonObject group || group["hooks"] is not JsonArray entries)
                {
                    keptGroups.Add((JsonNode?)g?.DeepClone());
                    continue;
                }
                var keptEntries = entries.Where(x => Command(x) is not { } c || !c.Contains(marker, StringComparison.Ordinal)).ToList();
                if (keptEntries.Count == entries.Count) keptGroups.Add((JsonNode)group.DeepClone());
                else
                {
                    removedHere = true;
                    if (keptEntries.Count > 0)
                    {
                        var copy = (JsonObject)group.DeepClone();
                        OrderedJson.Set(copy, "hooks", new JsonArray(keptEntries.Select(x => x?.DeepClone()).ToArray()));
                        keptGroups.Add((JsonNode)copy);
                    }
                }
            }
            removedAny |= removedHere;
            if (!(removedHere && keptGroups.Count == 0)) kept.Add(e, keptGroups);
        }
        var result = (JsonObject)root.DeepClone();
        if (removedAny && kept.Count == 0) result.Remove("hooks");
        else OrderedJson.Set(result, "hooks", kept);
        return result;
    }
}

/// <summary>Whether Claude Code will actually call our hooks, judged from its settings file.</summary>
[System.Text.Json.Serialization.JsonConverter(typeof(CamelEnum<HookHealth>))]
public enum HookHealth
{
    Ok,
    NotInstalled,
    /// <summary><c>"disableAllHooks": true</c> turns every hook off, ours included.</summary>
    Disabled,
    Unreadable,
    /// <summary>Codex only: installed, but the person hasn't trusted the hooks yet, so Codex skips them.</summary>
    Untrusted,
}

public static class HealthCheck
{
    public static HookHealth Evaluate(string? settings, string command, Agent agent = Agent.Claude)
    {
        if (settings is null) return HookHealth.NotInstalled;
        if (!OrderedJson.TryParse(settings, out var root)) return HookHealth.Unreadable;
        if (root is JsonObject o && o["disableAllHooks"] is JsonValue v && v.GetValueKind() == JsonValueKind.True) return HookHealth.Disabled;
        return HookInstaller.IsInstalled(settings, command, agent) ? HookHealth.Ok : HookHealth.NotInstalled;
    }

    /// <summary>
    /// Health over every environment: Pinch's hooks in a WSL distro count as installed, so a WSL-only install (Windows
    /// unticked in the first run) isn't "hooks broken"; otherwise the Windows file's own health.
    /// </summary>
    public static HookHealth Combine(HookHealth windows, bool hooksInWsl) => hooksInWsl ? HookHealth.Ok : windows;
}
