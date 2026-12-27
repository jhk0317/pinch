using System.Globalization;
using System.Text.Json;

namespace Pinch.Core;

/// <summary><c>notJSON</c>, or <c>missingField:&lt;name&gt;</c>.</summary>
public sealed class HookPayloadException(string code) : Exception(code)
{
    public string Code { get; } = code;
}

/// <summary>
/// Turns the raw JSON a Claude Code hook receives on stdin, plus the hook's environment, into a slim
/// <see cref="HookEvent"/>. Large fields (<c>tool_input</c>, <c>tool_response</c>, …) are dropped.
/// Port of <c>HookPayload.swift</c>.
/// </summary>
public static class HookPayload
{
    public const int MaxTextLength = 200;

    /// <param name="agent">The tool that ran the hook, from the helper's argument. The environment can't tell: Codex started
    /// inside a Claude Code session inherits Claude's variables, which are ignored for it.</param>
    public static HookEvent MakeEvent(ReadOnlySpan<byte> payload, IReadOnlyDictionary<string, string> environment,
        int? claudePid, string? tty, DateTimeOffset now, Agent agent = Agent.Claude, bool viaServer = false)
    {
        JsonDocument doc;
        try { doc = JsonDocument.Parse(payload.ToArray()); }
        catch (JsonException) { throw new HookPayloadException("notJSON"); }
        using (doc)
        {
            var f = doc.RootElement;
            if (f.ValueKind != JsonValueKind.Object) throw new HookPayloadException("notJSON");
            var sessionId = Str(f, "session_id") ?? throw new HookPayloadException("missingField:session_id");
            var hookEvent = Str(f, "hook_event_name") ?? throw new HookPayloadException("missingField:hook_event_name");
            string? Env(string name) => environment.TryGetValue(name, out var v) ? v : null;
            if (agent == Agent.Codex)
            {
                var transcript = Str(f, "transcript_path");
                return new HookEvent
                {
                    Ts = UnixTime.ToSeconds(now),
                    Event = hookEvent,
                    SessionId = sessionId,
                    Cwd = Str(f, "cwd"),
                    TranscriptPath = transcript,
                    Prompt = Truncated(Str(f, "prompt") is { } typed ? PromptText.WithoutInjectedContext(typed) : null),
                    ToolName = Str(f, "tool_name"),
                    Source = Str(f, "source"),
                    Reason = Str(f, "reason"),
                    StopHookActive = Bool(f, "stop_hook_active"),
                    Agent = Agent.Codex,
                    TurnId = Str(f, "turn_id"),
                    Origin = new Origin
                    {
                        TermProgram = Env("TERM_PROGRAM"),
                        Entrypoint = transcript is null ? null : CodexTranscript.Entrypoint(transcript),
                        ClaudePid = claudePid,
                        Tty = tty,
                        WtSession = Env("WT_SESSION"),
                        ViaServer = viaServer ? true : null,
                    },
                };
            }
            var origin = new Origin
            {
                TermProgram = Env("TERM_PROGRAM"),
                ItermSessionId = Env("ITERM_SESSION_ID"),
                TermSessionId = Env("TERM_SESSION_ID"),
                BundleId = Env("__CFBundleIdentifier"),
                Entrypoint = Env("CLAUDE_CODE_ENTRYPOINT"),
                Attended = Env("CLAUDE_CODE_SESSION_ATTENDED") switch { "1" => true, "0" => false, _ => null },
                ClaudePid = claudePid,
                Tty = tty,
                WtSession = Env("WT_SESSION"),
                WslDistro = Env("PINCH_WSL_DISTRO"),
                WslPid = int.TryParse(Env("PINCH_WSL_PID"), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var pid) ? pid : null,
            };
            return new HookEvent
            {
                Ts = UnixTime.ToSeconds(now),
                Event = hookEvent,
                SessionId = sessionId,
                Cwd = Str(f, "cwd"),
                ProjectDir = Env("CLAUDE_PROJECT_DIR") is { Length: > 0 } project ? project : null,
                TranscriptPath = Str(f, "transcript_path"),
                Prompt = Truncated(Str(f, "prompt") is { } prompt ? PromptText.WithoutInjectedContext(prompt) : null),
                NotificationType = Str(f, "notification_type"),
                Message = Truncated(Str(f, "message")),
                ToolName = Str(f, "tool_name"),
                Source = Str(f, "source"),
                Reason = Str(f, "reason"),
                BackgroundTaskCount = Count(f, "background_tasks"),
                BackgroundTaskIds = Ids(f, "background_tasks"),
                SessionCronCount = Count(f, "session_crons"),
                StopHookActive = Bool(f, "stop_hook_active"),
                Origin = origin,
            };
        }
    }

    static string? Str(JsonElement o, string name) =>
        o.TryGetProperty(name, out var e) && e.ValueKind == JsonValueKind.String ? e.GetString() : null;

    /// <summary>Over 200 characters (user-perceived, like Swift's <c>String.count</c>): the first 200 and "…".</summary>
    public static string? Truncated(string? text)
    {
        if (text is null) return null;
        var info = new StringInfo(text);
        return info.LengthInTextElements > MaxTextLength ? info.SubstringByTextElements(0, MaxTextLength) + "…" : text;
    }

    /// <summary>
    /// <c>background_tasks</c> / <c>session_crons</c> are arrays today; objects and plain numbers are
    /// accepted too so a format change doesn't break counting (as the Mac's <c>NSNumber</c> does, booleans count 1/0).
    /// </summary>
    static int? Count(JsonElement o, string name)
    {
        if (!o.TryGetProperty(name, out var e)) return null;
        return e.ValueKind switch
        {
            JsonValueKind.Array => e.GetArrayLength(),
            JsonValueKind.Object => e.EnumerateObject().Count(),
            JsonValueKind.Number => e.TryGetDouble(out var d) && double.IsFinite(d) ? (int)Math.Clamp(Math.Truncate(d), int.MinValue, int.MaxValue) : null,
            JsonValueKind.True => 1,
            JsonValueKind.False => 0,
            _ => null,
        };
    }

    /// <summary>The <c>id</c> of each <c>background_tasks</c> entry; null unless it is an array whose entries all have one.</summary>
    static IReadOnlyList<string>? Ids(JsonElement o, string name)
    {
        if (!o.TryGetProperty(name, out var e) || e.ValueKind != JsonValueKind.Array) return null;
        var ids = new List<string>();
        foreach (var entry in e.EnumerateArray())
        {
            if (entry.ValueKind != JsonValueKind.Object || !entry.TryGetProperty("id", out var id) || id.ValueKind != JsonValueKind.String) return null;
            ids.Add(id.GetString()!);
        }
        return ids;
    }

    /// <summary>true/false, or the numbers 1/0 (Swift bridges those to Bool too).</summary>
    static bool? Bool(JsonElement o, string name)
    {
        if (!o.TryGetProperty(name, out var e)) return null;
        return e.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.Number when e.TryGetDouble(out var d) && d is 0 or 1 => d == 1,
            _ => null,
        };
    }
}
