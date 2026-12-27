using System.Text.Json;

namespace Pinch.Core;

/// <summary>
/// All known Claude Code sessions and the rules that move them between states (Mac spec §5.1).
/// Pure: feed events in, get effects out. Port of <c>SessionStore.swift</c>.
/// </summary>
public sealed class SessionStore
{
    static readonly HashSet<string> HandledEvents =
    [
        "SessionStart", "UserPromptSubmit", "PreToolUse", "PostToolUse", "PostToolUseFailure",
        "PermissionRequest", "Notification", "Stop", "SessionEnd", "Interrupt",
    ];
    static readonly HashSet<string> InputNotifications = ["elicitation_dialog", "elicitation_url_dialog"];

    /// <summary>Claude resumes by itself after a background task with a synthetic prompt that starts like this.</summary>
    const string SelfResumePrefix = "<task-notification>";
    /// <summary>Prompts that Claude Code or another session sent, not the person: they don't name the session.</summary>
    static readonly string[] NotTypedPrefixes = [SelfResumePrefix, "<cross-session-message"];

    /// <summary>How long to wait before alerting for a Stop inside a Stop-hook loop.</summary>
    public const double StopHookDelay = 15;

    /// <summary>A turn that a Stop hook keeps going moves on later than this (seconds), and counts as work again.</summary>
    const double LateHookWindow = 1;

    public Dictionary<string, Session> Sessions { get; init; } = new(StringComparer.Ordinal);

    public IReadOnlyList<StoreEffect> Apply(HookEvent e, double waitingGrace)
    {
        if (!Interactivity.IsInteractive(e.Origin) || !HandledEvents.Contains(e.Event)) return [];
        var id = e.SessionId;
        var at = UnixTime.FromSeconds(e.Ts);
        if (e.Event == "SessionEnd")
        {
            Sessions.Remove(id);
            return [new StoreEffect.Retract(id)];
        }
        if (e.Event == "Notification")
        {
            var type = e.NotificationType ?? "";
            if (type != "permission_prompt" && !InputNotifications.Contains(type)) return [];
        }
        // The session's folder is where it started; Cwd alone would follow Claude's cd (an older helper sends only that).
        var folder = e.ProjectDir ?? e.Cwd;
        if (!Sessions.TryGetValue(id, out var session))
            session = new Session { Id = id, Cwd = folder ?? "", State = SessionState.Idle, StateSince = at, LastEventAt = at, Origin = e.Origin };
        session.LastEventAt = at;
        session.Origin = e.Origin;
        if (e.Agent == Agent.Codex) session.Tool = Agent.Codex;
        if (e.Event != "SessionStart") session.HasActivity = true;
        if (folder is not null) session.Cwd = folder;
        if (e.TranscriptPath is { } transcript) session.TranscriptPath = transcript;

        var effects = new List<StoreEffect>();
        void Move(SessionState state)
        {
            if (state == session.State) return;
            session.State = state;
            session.StateSince = at;
            if (!state.NeedsAttention()) effects.Add(new StoreEffect.Retract(id));
        }

        if (e.TurnId is { } turn)
        {
            if (e.Event is "Stop" or "Interrupt") session.EndedTurn = turn;
            else if (turn == session.EndedTurn && (at - session.StateSince).TotalSeconds < LateHookWindow)
            {
                // Codex runs its hooks side by side: one from before the end can arrive after it.
                Sessions[id] = session;
                return [];
            }
        }

        switch (e.Event)
        {
            case "UserPromptSubmit":
                if (e.Prompt is { } prompt && IsTyped(prompt)) session.LastPrompt = prompt;
                // A prompt the user typed starts a turn: what runs in the background now is not what this turn
                // will wait for. A self-resume (a task finished) continues the same turn.
                if (!(e.Prompt?.StartsWith(SelfResumePrefix, StringComparison.Ordinal) ?? false)) session.TaskIdsAtPrompt = session.BackgroundTaskIds;
                Move(SessionState.Working);
                if (effects.Count == 0) effects.Add(new StoreEffect.Retract(id));
                break;
            case "Stop":
                // Tasks already running when the user sent this turn's prompt (a dev server) are not what Claude
                // waits for; only a task started during the turn makes the Stop a background wait. A loop wakes
                // up on its own anyway, so it stays "looping" whatever runs in the background.
                session.BackgroundTaskIds = e.BackgroundTaskIds;
                if ((e.SessionCronCount ?? 0) > 0) Move(SessionState.Looping);
                else if ((e.BackgroundTaskCount ?? 0) > 0 && !OnlyCarriedOver(e.BackgroundTaskIds, session.TaskIdsAtPrompt)) Move(SessionState.BackgroundWait);
                else
                {
                    Move(SessionState.Done);
                    var delay = e.StopHookActive == true ? StopHookDelay : 0;
                    effects.Add(new StoreEffect.Raise(id, AlertKind.Done, at.AddSeconds(delay)));
                }
                break;
            case "PermissionRequest":
                Move(SessionState.Waiting);
                session.WaitingDetail = e.ToolName;
                // CLI sessions send Notification(permission_prompt) only while the prompt is still open after
                // ~6 s; other clients fall back to the grace period.
                if (session.Agent == Agent.Codex || e.Origin.IsClaudeDesktop || e.Origin.Entrypoint == "claude-vscode")
                    effects.Add(new StoreEffect.Raise(id, AlertKind.Waiting, at.AddSeconds(waitingGrace)));
                break;
            case "Notification":
                if (e.NotificationType == "permission_prompt")
                {
                    if (session.State != SessionState.Waiting)
                    {
                        Move(SessionState.Waiting);
                        session.WaitingDetail = e.Message;
                    }
                    effects.Add(new StoreEffect.Raise(id, AlertKind.Waiting, at));
                }
                else
                {
                    Move(SessionState.Waiting);
                    session.WaitingDetail = e.Message;
                    effects.Add(new StoreEffect.Raise(id, AlertKind.Waiting, at.AddSeconds(waitingGrace)));
                }
                break;
            case "Interrupt":
                // Codex reports Esc; Claude Code doesn't, so the app reads its transcript instead (MarkInterrupted).
                Move(SessionState.Idle);
                break;
            case "PostToolUse" or "PostToolUseFailure":
                Move(SessionState.Working);
                break;
            case "PreToolUse":
                // A PreToolUse arrives just before its own PermissionRequest, so it cannot end a wait.
                if (session.State != SessionState.Waiting) Move(SessionState.Working);
                break;
        }
        Sessions[id] = session;
        return effects;
    }

    /// <summary>The user checked a finished session: it becomes idle. A waiting session stays waiting until it moves on.</summary>
    public IReadOnlyList<StoreEffect> Acknowledge(string id, DateTimeOffset now)
    {
        if (!Sessions.TryGetValue(id, out var session) || session.State != SessionState.Done) return [];
        session.State = SessionState.Idle;
        session.StateSince = now;
        return [new StoreEffect.Retract(id)];
    }

    /// <summary>
    /// Removes sessions whose claude process is gone, and idle sessions with no events for <paramref name="idleTimeout"/>
    /// seconds. An unacknowledged done session is kept even if its process exited.
    /// </summary>
    public IReadOnlyList<StoreEffect> Prune(DateTimeOffset now, Func<int, bool> isAlive, double idleTimeout = 86_400)
    {
        var effects = new List<StoreEffect>();
        foreach (var (id, session) in Sessions.OrderBy(p => p.Key, StringComparer.Ordinal).ToList())
        {
            var dead = session.State != SessionState.Done && session.Origin.ClaudePid is { } pid && !isAlive(pid);
            var stale = session.State == SessionState.Idle && (now - session.LastEventAt).TotalSeconds > idleTimeout;
            if (!dead && !stale) continue;
            Sessions.Remove(id);
            effects.Add(new StoreEffect.Retract(id));
        }
        return effects;
    }

    /// <summary>
    /// A background wait with no event for <paramref name="after"/> seconds is a finished turn: whatever runs in the
    /// background isn't waking Claude up (Mac spec §3, 2026-12-07). A session whose claude process is gone is left
    /// to <see cref="Prune"/>. Mirrors the Mac <c>settleBackgroundWaits</c>.
    /// </summary>
    public IReadOnlyList<StoreEffect> SettleBackgroundWaits(DateTimeOffset now, Func<int, bool> isAlive, double after = 120)
    {
        var effects = new List<StoreEffect>();
        foreach (var (id, session) in Sessions.OrderBy(p => p.Key, StringComparer.Ordinal).ToList())
        {
            if (session.State != SessionState.BackgroundWait || (now - session.LastEventAt).TotalSeconds < after) continue;
            if (session.Origin.ClaudePid is { } pid && !isAlive(pid)) continue;
            session.State = SessionState.Done;
            session.StateSince = now;
            effects.Add(new StoreEffect.Raise(id, AlertKind.Done, now));
        }
        return effects;
    }

    /// <summary>True when every running task was already running when the user sent the turn's prompt.</summary>
    static bool OnlyCarriedOver(IReadOnlyList<string>? current, IReadOnlyList<string>? previous) =>
        current is { Count: > 0 } && previous is not null && current.All(previous.Contains);

    /// <summary>Esc and a permission denial send no hook event; the app detects them from the transcript.</summary>
    public IReadOnlyList<StoreEffect> MarkInterrupted(string id, DateTimeOffset now)
    {
        if (!Sessions.TryGetValue(id, out var session) || session.State is not (SessionState.Working or SessionState.Waiting)) return [];
        session.State = SessionState.Idle;
        session.StateSince = now;
        return [new StoreEffect.Retract(id)];
    }

    /// <summary>
    /// Claude Code moved this session's conversation into another session (it parks an interactive session
    /// into a background job, which resumes it as a fork with a new id). The old process stays alive to show
    /// it, so <see cref="Prune"/> alone would keep a second, frozen copy in the menu.
    /// </summary>
    public IReadOnlyList<StoreEffect> MarkContinued(string id) =>
        Sessions.Remove(id) ? [new StoreEffect.Retract(id)] : [];

    /// <summary>A prompt with words in it that the person sent (not a task's or another session's message).</summary>
    static bool IsTyped(string prompt) =>
        PromptText.Flat(prompt).Length > 0 && !NotTypedPrefixes.Any(p => prompt.StartsWith(p, StringComparison.Ordinal));

    /// <summary>
    /// Names the session by its title (a transcript's <c>custom-title</c>: what the Desktop app calls the session,
    /// or <c>/rename</c>). A blank title changes nothing. Returns whether the name changed.
    /// </summary>
    public bool SetTitle(string title, string id)
    {
        var flat = PromptText.Flat(title);
        if (flat.Length == 0 || !Sessions.TryGetValue(id, out var session) || session.Title == flat) return false;
        session.Title = flat;
        return true;
    }

    /// <summary>
    /// Keeps Claude Code's own title for the session (a transcript's <c>ai-title</c>). A blank one changes nothing.
    /// Returns whether it changed.
    /// </summary>
    public bool SetAiTitle(string aiTitle, string id)
    {
        var flat = PromptText.Flat(aiTitle);
        if (flat.Length == 0 || !Sessions.TryGetValue(id, out var session) || session.AiTitle == flat) return false;
        session.AiTitle = flat;
        return true;
    }

    /// <summary>The menu's names stay this short whatever the bubble's length: a long name made the Mac 1.0.2 menu over 600 pt wide.</summary>
    public static readonly int MenuNameLength = NameLength.Short.Characters();

    /// <summary>The menu's name (<see cref="MenuNameLength"/>).</summary>
    public string DisplayName(string id) => DisplayName(id, MenuNameLength);

    /// <summary>
    /// The session's title when it has one. Otherwise the folder name, then Claude Code's own title for the session,
    /// or without one the start of the last prompt when another session shares the folder name. The title, or what
    /// follows the folder, is cut at <paramref name="maxLength"/>.
    /// </summary>
    public string DisplayName(string id, int maxLength)
    {
        if (!Sessions.TryGetValue(id, out var session)) return id;
        if (session.Title is { } title) return PromptText.Cut(title, maxLength);
        var name = session.FolderName;
        if (session.AiTitle is { } aiTitle) return $"{name} · {PromptText.Cut(aiTitle, maxLength)}";
        var shared = Sessions.Values.Any(s => s.Id != id && s.HasActivity && s.FolderName == name);
        var prompt = session.LastPrompt is { } last ? PromptText.ForName(last) : "";
        if (!shared || prompt.Length == 0) return name;
        return $"{name} · {PromptText.Cut(prompt, maxLength)}";
    }

    /// <summary>
    /// The titles the session's terminal tab may have, whole (a cut name would never be one): its name, and Claude
    /// Code's own title, which Claude Code shows in the tab after a spinner ("◐ 맥 개선 사항의 Windows 포팅", seen in
    /// Windows Terminal 2026-12-11) while the name is <c>folder · aiTitle</c>.
    /// </summary>
    public IReadOnlyList<string> TabNames(string id)
    {
        // Codex titles its tab "thread | folder"; before the thread has a name only the folder, which could be any tab.
        if (Sessions.TryGetValue(id, out var codex) && codex.Agent == Agent.Codex) return codex.AiTitle is { } thread ? [$"{thread} | {codex.FolderName}"] : [];
        var name = DisplayName(id, int.MaxValue);
        return Sessions.TryGetValue(id, out var session) && session.AiTitle is { } aiTitle && aiTitle != name ? [name, aiTitle] : [name];
    }

    /// <summary>Needs-attention first (newest first), then working, background, looping, idle.</summary>
    public IReadOnlyList<Session> OrderedForMenu =>
        Sessions.Values.Where(s => s.HasActivity)
            .OrderBy(s => s.State switch
            {
                SessionState.Done or SessionState.Waiting => 0,
                SessionState.Working => 1,
                SessionState.BackgroundWait => 2,
                SessionState.Looping => 3,
                _ => 4,
            })
            .ThenByDescending(s => s.StateSince)
            .ThenBy(s => s.Id, StringComparer.Ordinal)
            .ToList();

    public string ToJson() => JsonSerializer.Serialize(this, PinchJsonContext.Default.SessionStore);
}

/// <summary>
/// Detects an Esc interrupt or a permission denial from the tail of a session transcript (JSONL): both
/// leave a <c>user</c> entry starting with the marker. Only the last user/assistant entry counts.
/// </summary>
public static class TranscriptProbe
{
    public const string InterruptMarker = "[Request interrupted by user";

    /// <summary>
    /// The session's title: the last <c>{"type":"custom-title","customTitle":…}</c> record that names one.
    /// Claude Code writes it again after each turn, so the tail of a long transcript still has it.
    /// </summary>
    public static string? CustomTitle(string tail) => LastTitle("custom-title", "customTitle", tail);

    /// <summary>
    /// Claude Code's own title for the session: the last <c>{"type":"ai-title","aiTitle":…}</c> record that names one.
    /// It appears after the first prompt and, like <c>custom-title</c>, is written again after each turn. Claude Code
    /// also shows it as the terminal tab's title ("◐ " and the title, seen in Windows Terminal 2026-12-11).
    /// </summary>
    public static string? AiTitle(string tail) => LastTitle("ai-title", "aiTitle", tail);

    static string? LastTitle(string type, string field, string tail)
    {
        foreach (var line in tail.Split(['\n', '\r'], StringSplitOptions.RemoveEmptyEntries).Reverse())
        {
            if (!line.Contains($"\"{type}\"", StringComparison.Ordinal)) continue;
            try
            {
                using var doc = JsonDocument.Parse(line);
                var root = doc.RootElement;
                if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("type", out var t) || t.ValueKind != JsonValueKind.String
                    || t.GetString() != type || !root.TryGetProperty(field, out var title)
                    || title.ValueKind != JsonValueKind.String) continue;
                var flat = PromptText.Flat(title.GetString()!);
                if (flat.Length > 0) return flat;
            }
            catch (JsonException) { }
        }
        return null;
    }

    public static bool WasInterrupted(string tail)
    {
        foreach (var line in tail.Split(['\n', '\r'], StringSplitOptions.RemoveEmptyEntries).Reverse())
        {
            string? type;
            try
            {
                using var doc = JsonDocument.Parse(line);
                if (doc.RootElement.ValueKind != JsonValueKind.Object || !doc.RootElement.TryGetProperty("type", out var t)
                    || t.ValueKind != JsonValueKind.String) continue;
                type = t.GetString();
            }
            catch (JsonException) { continue; }
            if (type is not ("user" or "assistant")) continue;
            return type == "user" && line.Contains(InterruptMarker, StringComparison.Ordinal);
        }
        return false;
    }

    /// <summary>
    /// The session this transcript's conversation moved to: its last record is
    /// <c>{"type":"continued-in","continuedInSessionId":…}</c> with no message after it.
    /// </summary>
    public static string? ContinuedIn(string tail)
    {
        foreach (var line in tail.Split(['\n', '\r'], StringSplitOptions.RemoveEmptyEntries).Reverse())
        {
            try
            {
                using var doc = JsonDocument.Parse(line);
                var root = doc.RootElement;
                if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("type", out var t) || t.ValueKind != JsonValueKind.String) continue;
                var type = t.GetString();
                if (type is "user" or "assistant") return null;
                if (type != "continued-in") continue;
                return root.TryGetProperty("continuedInSessionId", out var next) && next.ValueKind == JsonValueKind.String
                    && next.GetString() is { Length: > 0 } id ? id : null;
            }
            catch (JsonException) { }
        }
        return null;
    }
}
