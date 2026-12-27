using System.Text.Json.Serialization;

namespace Pinch.Core;

[JsonConverter(typeof(CamelEnum<SessionState>))]
public enum SessionState
{
    Idle,
    Working,
    Done,
    Waiting,
    /// <summary>Stopped with background tasks running: Claude will resume by itself.</summary>
    BackgroundWait,
    /// <summary>Stopped with a <c>/loop</c> or scheduled run: not the user's turn either.</summary>
    Looping,
}

public static class SessionStates
{
    public static bool NeedsAttention(this SessionState state) => state is SessionState.Done or SessionState.Waiting;
}

/// <summary>One Claude Code session as the menu shows it. Same JSON as the Mac's.</summary>
public sealed class Session
{
    public required string Id { get; set; }
    public required string Cwd { get; set; }
    public SessionState State { get; set; }
    public DateTimeOffset StateSince { get; set; }
    public DateTimeOffset LastEventAt { get; set; }
    public string? LastPrompt { get; set; }
    public string? WaitingDetail { get; set; }
    public required Origin Origin { get; set; }
    /// <summary>The tool, when it isn't Claude Code (older saved sessions have none).</summary>
    public Agent? Tool { get; set; }
    /// <summary>Codex: the last turn that ended.</summary>
    public string? EndedTurn { get; set; }
    [JsonIgnore] public Agent Agent => Tool ?? Agent.Claude;
    public string? TranscriptPath { get; set; }
    /// <summary>The session's title from its transcript (the Desktop app's name for it, or <c>/rename</c>); names it.</summary>
    public string? Title { get; set; }
    /// <summary>Claude Code's own title for the session (<c>ai-title</c>); names it as <c>folder · aiTitle</c> when there is no <see cref="Title"/>.</summary>
    public string? AiTitle { get; set; }
    /// <summary>A session that only started (a spare, or one never used) stays out of the menu.</summary>
    public bool HasActivity { get; set; }
    /// <summary>The background tasks still running at this session's last <c>Stop</c>.</summary>
    [JsonPropertyName("backgroundTaskIDs")] public IReadOnlyList<string>? BackgroundTaskIds { get; set; }
    /// <summary><see cref="BackgroundTaskIds"/> as they were when the user last typed a prompt. A <c>Stop</c> with
    /// only these is a real turn end: Claude isn't waiting for them, e.g. a dev server (Mac spec §3, 2026-12-07).</summary>
    [JsonPropertyName("taskIDsAtPrompt")] public IReadOnlyList<string>? TaskIdsAtPrompt { get; set; }

    /// <summary>
    /// The last part of the folder. Windows paths use <c>\</c>, WSL and Mac paths <c>/</c>: both separate here,
    /// whatever system this runs on. The whole path when there is no last part.
    /// </summary>
    [JsonIgnore]
    public string FolderName
    {
        get
        {
            var trimmed = Cwd.TrimEnd('/', '\\');
            var name = trimmed[(trimmed.LastIndexOfAny(['/', '\\']) + 1)..];
            return name.Length == 0 ? Cwd : name;
        }
    }
}

/// <summary>What the store asks the attention policy to do.</summary>
public abstract record StoreEffect
{
    /// <summary>Alert for this session at <c>At</c> (now, or after the waiting grace period).</summary>
    public sealed record Raise(string SessionId, AlertKind Kind, DateTimeOffset At) : StoreEffect;

    /// <summary>Drop any pending or shown alert for this session, silently.</summary>
    public sealed record Retract(string SessionId) : StoreEffect;
}
