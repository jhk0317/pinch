using System.Text.Json;
using System.Text.Json.Serialization;

namespace Pinch.Core;

/// <summary>
/// Where a Claude Code session runs, as seen from inside its hook process. Used to jump back to the
/// session and to tell interactive sessions from <c>claude -p</c>/SDK runs. Same JSON as the Mac's.
/// </summary>
public sealed record Origin
{
    [JsonPropertyName("term_program")] public string? TermProgram { get; init; }
    [JsonPropertyName("iterm_session_id")] public string? ItermSessionId { get; init; }
    [JsonPropertyName("term_session_id")] public string? TermSessionId { get; init; }
    [JsonPropertyName("bundle_id")] public string? BundleId { get; init; }
    [JsonPropertyName("entrypoint")] public string? Entrypoint { get; init; }
    /// <summary><c>CLAUDE_CODE_SESSION_ATTENDED</c>: true for a person at the keyboard, false for <c>-p</c>.</summary>
    [JsonPropertyName("attended")] public bool? Attended { get; init; }
    [JsonPropertyName("claude_pid")] public int? ClaudePid { get; init; }
    [JsonPropertyName("tty")] public string? Tty { get; init; }
    /// <summary><c>WT_SESSION</c> when the session runs in Windows Terminal.</summary>
    [JsonPropertyName("wt_session")] public string? WtSession { get; init; }
    /// <summary>The WSL distro and the Linux PID of <c>claude</c> when the session runs inside WSL.</summary>
    [JsonPropertyName("wsl_distro")] public string? WslDistro { get; init; }
    [JsonPropertyName("wsl_pid")] public int? WslPid { get; init; }
    /// <summary>Codex: the hook ran in a Codex app server, not in the terminal the session shows in (<c>CodexTerminal</c>).</summary>
    [JsonPropertyName("via_server")] public bool? ViaServer { get; init; }

    /// <summary>The Claude desktop app's Code tab: <c>claude-desktop</c>, or <c>claude-desktop-3p</c> when the app uses another provider.</summary>
    [JsonIgnore] public bool IsClaudeDesktop => Entrypoint is "claude-desktop" or "claude-desktop-3p";
    /// <summary>The VS Code extension (Claude's or Codex's), or either tool in a VS Code terminal.</summary>
    [JsonIgnore] public bool IsVsCode => TermProgram == "vscode" || Entrypoint is "claude-vscode" or "codex-vscode";

    public static Origin FromJson(ReadOnlySpan<byte> json) =>
        JsonSerializer.Deserialize(json, PinchJsonContext.Default.Origin) ?? new Origin();
}

/// <summary>One slimmed hook event in the spool (schema v1, <c>docs/event-schema.md</c>). Same JSON as the Mac's.</summary>
public sealed record HookEvent
{
    public const int SchemaVersion = 1;

    [JsonPropertyName("v")] public int V { get; init; } = SchemaVersion;
    /// <summary>Unix seconds.</summary>
    [JsonPropertyName("ts"), JsonRequired] public double Ts { get; init; }
    [JsonPropertyName("event"), JsonRequired] public required string Event { get; init; }
    [JsonPropertyName("session_id"), JsonRequired] public required string SessionId { get; init; }
    /// <summary>The working directory now: follows Claude's <c>cd</c>.</summary>
    [JsonPropertyName("cwd")] public string? Cwd { get; init; }
    /// <summary><c>CLAUDE_PROJECT_DIR</c>: the folder the session started in. Stays put when Claude runs <c>cd</c>.</summary>
    [JsonPropertyName("project_dir")] public string? ProjectDir { get; init; }
    [JsonPropertyName("transcript_path")] public string? TranscriptPath { get; init; }
    [JsonPropertyName("prompt")] public string? Prompt { get; init; }
    [JsonPropertyName("notification_type")] public string? NotificationType { get; init; }
    [JsonPropertyName("message")] public string? Message { get; init; }
    [JsonPropertyName("tool_name")] public string? ToolName { get; init; }
    [JsonPropertyName("source")] public string? Source { get; init; }
    [JsonPropertyName("reason")] public string? Reason { get; init; }
    [JsonPropertyName("background_task_count")] public int? BackgroundTaskCount { get; init; }
    /// <summary>The <c>id</c> of each running background task, in order (null when any has no id). The store compares
    /// them with the last turn end's to spot tasks Claude isn't waiting for, like a dev server.</summary>
    [JsonPropertyName("background_task_ids")] public IReadOnlyList<string>? BackgroundTaskIds { get; init; }
    [JsonPropertyName("session_cron_count")] public int? SessionCronCount { get; init; }
    [JsonPropertyName("stop_hook_active")] public bool? StopHookActive { get; init; }
    /// <summary>The tool whose hook this is; none from a helper older than Codex support, or for Claude Code.</summary>
    [JsonPropertyName("agent")] public Agent? Agent { get; init; }
    /// <summary>Codex: the turn this belongs to.</summary>
    [JsonPropertyName("turn_id")] public string? TurnId { get; init; }
    [JsonPropertyName("origin"), JsonRequired] public required Origin Origin { get; init; }

    public string ToJson() => JsonSerializer.Serialize(this, PinchJsonContext.Default.HookEvent);

    /// <summary>null when the bytes are not a v1 event.</summary>
    public static HookEvent? FromJson(ReadOnlySpan<byte> json)
    {
        try { return JsonSerializer.Deserialize(json, PinchJsonContext.Default.HookEvent); }
        catch (JsonException) { return null; }
    }
}

/// <summary>
/// Decides whether a session has a person at the keyboard. <c>claude -p</c> and SDK runs report
/// <c>CLAUDE_CODE_ENTRYPOINT=sdk-*</c>; alerting for those would be noise.
/// </summary>
public static class Interactivity
{
    public static bool IsInteractive(Origin origin) => origin.Entrypoint is not { } e || !e.StartsWith("sdk", StringComparison.Ordinal);
}
