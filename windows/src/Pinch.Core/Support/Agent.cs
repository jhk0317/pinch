using System.Text.Json;
using System.Text.Json.Serialization;

namespace Pinch.Core;

/// <summary>
/// The coding tool a session belongs to, Claude first wherever both show. Saved files and events from before Codex
/// support carry none, which means Claude Code. Port of <c>Agent.swift</c>.
/// </summary>
[JsonConverter(typeof(CamelEnum<Agent>))]
public enum Agent { Claude, Codex }

/// <summary>A list of tools in a file: sorted, once each, without the ones this version doesn't know, never empty.</summary>
public sealed class AgentListConverter : JsonConverter<IReadOnlyList<Agent>>
{
    public static IReadOnlyList<Agent> Normalized(IEnumerable<Agent> agents) => agents.Distinct().Order().ToArray() is { Length: > 0 } known ? known : [Agent.Claude];

    public override IReadOnlyList<Agent> Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
    {
        using var doc = JsonDocument.ParseValue(ref reader);
        if (doc.RootElement.ValueKind != JsonValueKind.Array) throw new JsonException();
        return Normalized(doc.RootElement.EnumerateArray().Select(e => e.ValueKind == JsonValueKind.String ? e.GetString() : null)
            .SelectMany(name => name switch { "claude" => [Agent.Claude], "codex" => [Agent.Codex], _ => Array.Empty<Agent>() }));
    }

    public override void Write(Utf8JsonWriter writer, IReadOnlyList<Agent> value, JsonSerializerOptions options)
    {
        writer.WriteStartArray();
        foreach (var agent in value) writer.WriteStringValue(agent == Agent.Codex ? "codex" : "claude");
        writer.WriteEndArray();
    }
}

/// <summary>Where Codex keeps its files: <c>%CODEX_HOME%</c>, else <c>%USERPROFILE%\.codex</c>.</summary>
public static class CodexConfig
{
    public static string Home(string? custom, string userHome)
    {
        if (string.IsNullOrWhiteSpace(custom)) return userHome + @"\.codex";
        var dir = custom.Trim();
        if (dir.StartsWith('~')) dir = userHome + dir[1..];
        while (dir.Length > 3 && dir[^1] is '\\' or '/') dir = dir[..^1];
        return dir;
    }
}

/// <summary>What the first line of a Codex transcript (<c>session_meta</c>) says about who runs the session.</summary>
public static class CodexTranscript
{
    /// <summary>The line also holds Codex's instructions, tens of kilobytes; this much always covers it.</summary>
    public const int HeadBytes = 512 * 1024;

    /// <summary>
    /// The entrypoint Pinch files the session under: <c>sdk-codex-exec</c> for <c>codex exec</c> (nobody is at the
    /// keyboard, see <see cref="Interactivity"/>), else <c>codex-</c> and the source Codex names (<c>cli</c>, <c>vscode</c>, …).
    /// A terminal session run by Codex's shared server also says <c>vscode</c>; its originator tells. Not a documented
    /// format: null when it can't be read.
    /// </summary>
    public static string? Entrypoint(ReadOnlySpan<byte> head)
    {
        var end = head.IndexOf((byte)'\n');
        try
        {
            using var doc = JsonDocument.Parse((end < 0 ? head : head[..end]).ToArray());
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object || Str(root, "type") != "session_meta" || !root.TryGetProperty("payload", out var meta)
                || meta.ValueKind != JsonValueKind.Object || Str(meta, "source") is not { } source) return null;
            if (Str(meta, "originator") == "codex-tui") return "codex-cli";
            // The app also says "vscode". The Mac tells it by its bundle id; the name is in codex.exe, not seen live.
            if (Str(meta, "originator") == "Codex Desktop") return "codex-desktop";
            return source == "exec" ? "sdk-codex-exec" : "codex-" + source;
        }
        catch (JsonException) { return null; }
    }

    /// <summary>Codex may be writing the file: it is opened for sharing.</summary>
    public static string? Entrypoint(string path)
    {
        try
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var head = new byte[(int)Math.Min(HeadBytes, file.Length)];
            return Entrypoint(head.AsSpan(0, file.ReadAtLeast(head, head.Length, throwOnEndOfStream: false)));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return null; }
    }

    static string? Str(JsonElement o, string name) => o.TryGetProperty(name, out var e) && e.ValueKind == JsonValueKind.String ? e.GetString() : null;
}

/// <summary>
/// Codex's list of thread names, <c>$CODEX_HOME/session_index.jsonl</c>: one line per change, the newest last.
/// Not a documented format: no title when it can't be read.
/// </summary>
public static class CodexIndex
{
    public static string? Title(string sessionId, string tail)
    {
        foreach (var line in tail.Split(['\n', '\r'], StringSplitOptions.RemoveEmptyEntries).Reverse())
        {
            if (!line.Contains(sessionId, StringComparison.Ordinal)) continue;
            try
            {
                using var doc = JsonDocument.Parse(line);
                var root = doc.RootElement;
                if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("id", out var id) || id.ValueKind != JsonValueKind.String || id.GetString() != sessionId
                    || !root.TryGetProperty("thread_name", out var name) || name.ValueKind != JsonValueKind.String) continue;
                if (PromptText.Flat(name.GetString()!) is { Length: > 0 } flat) return flat;
            }
            catch (JsonException) { }
        }
        return null;
    }
}
