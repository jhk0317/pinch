using System.Text.Json;

namespace Pinch.Core;

/// <summary>What survives a restart of the attention center: the lines and the raises not yet due.</summary>
public sealed record AttentionState(List<AttentionLine> Lines, List<AttentionLine> Scheduled);

/// <summary>
/// Decides when Clawd jumps, hops, rebounces and returns (Mac spec §5.2–5.3, §5.5 snooze). Pure: time and
/// focus are passed in. Port of <c>AttentionCenter.swift</c>; only <c>lines</c> and <c>scheduled</c> persist.
/// </summary>
public sealed class AttentionCenter
{
    public const int MaxVisibleLines = 5;

    readonly List<AttentionLine> lines = [];
    /// <summary>Raises whose time has not come yet (waiting grace). <c>RaisedAt</c> is the due time.</summary>
    readonly List<AttentionLine> scheduled = [];
    // Overlay state: never persisted, so a relaunch starts with Clawd in the menu bar.
    DateTimeOffset? lastHop, lastJump;
    bool wasJumpSuppressed;
    /// <summary>Sessions the user checked since the last <see cref="TakeAcknowledged"/>.</summary>
    readonly List<string> acknowledged = [];

    public AttentionCenter() { }

    public AttentionCenter(AttentionState state)
    {
        lines.AddRange(state.Lines);
        scheduled.AddRange(state.Scheduled);
    }

    public IReadOnlyList<AttentionLine> Lines => lines;
    public bool IsOut { get; private set; }
    public IReadOnlyList<AttentionLine> VisibleLines => lines.Skip(Math.Max(0, lines.Count - MaxVisibleLines)).ToList();
    public int Overflow => Math.Max(0, lines.Count - MaxVisibleLines);
    public AttentionLine? NewestLine => lines.Count > 0 ? lines[^1] : null;
    public int BadgeCount => lines.Count;
    /// <summary>Whether anything is shown or due, i.e. whether focus needs to be checked.</summary>
    public bool HasPendingWork => lines.Count > 0 || scheduled.Count > 0;

    public AttentionState State => new([.. lines], [.. scheduled]);

    public string ToJson() => JsonSerializer.Serialize(State, PinchJsonContext.Default.AttentionState);

    public static AttentionCenter FromJson(string json) =>
        new(JsonSerializer.Deserialize(json, PinchJsonContext.Default.AttentionState) ?? new AttentionState([], []));

    /// <summary>Returns and clears the sessions acknowledged since the last call, so the store can mark them idle.</summary>
    public IReadOnlyList<string> TakeAcknowledged()
    {
        var taken = acknowledged.ToList();
        acknowledged.Clear();
        return taken;
    }

    public IReadOnlyList<PresentationCommand> Handle(IReadOnlyList<StoreEffect> effects, AppPreferences prefs, DateTimeOffset now,
        bool quiet, bool sharing, Func<string, bool> isLookingAt)
    {
        var added = new List<AttentionLine>();
        var removed = false;
        if (prefs.StopsJump(now, sharing)) wasJumpSuppressed = true;
        foreach (var effect in effects)
        {
            switch (effect)
            {
                case StoreEffect.Raise(var id, var kind, var at):
                    scheduled.RemoveAll(l => l.SessionId == id);
                    if (lines.Any(l => l.SessionId == id && l.Kind == kind)) continue;   // already alerting
                    if (at > now) scheduled.Add(new AttentionLine(id, kind, at));
                    else if (Admit(id, kind, at, isLookingAt) is { } line)
                    {
                        added.RemoveAll(l => l.SessionId == id);
                        added.Add(line);
                    }
                    break;
                case StoreEffect.Retract(var id):
                    scheduled.RemoveAll(l => l.SessionId == id);
                    if (Remove(id))
                    {
                        removed = true;
                        added.RemoveAll(l => l.SessionId == id);
                    }
                    break;
            }
        }
        if (quiet) return [];
        return Present(added, removed, prefs, now, sharing);
    }

    /// <param name="hasUsedSince">
    /// The person used the session's window after the given time, for windows that don't tell whether the session is on
    /// screen (<see cref="FocusRules.HasUsedSince"/>). Unlike <paramref name="isLookingAt"/> it never stops an alert from showing.
    /// </param>
    public IReadOnlyList<PresentationCommand> Tick(AppPreferences prefs, DateTimeOffset now, bool sharing, Func<string, bool> isLookingAt,
        Func<string, DateTimeOffset, bool>? hasUsedSince = null)
    {
        var added = new List<AttentionLine>();
        var due = scheduled.Where(l => l.RaisedAt <= now).ToList();
        scheduled.RemoveAll(l => l.RaisedAt <= now);
        foreach (var item in due)
            if (Admit(item.SessionId, item.Kind, item.RaisedAt, isLookingAt) is { } line) added.Add(line);
        var before = lines.Count;
        // An alert held back by a snooze or sharing hasn't been shown yet, so using its window doesn't check it.
        var heldBack = wasJumpSuppressed || prefs.StopsJump(now, sharing);
        bool Used(AttentionLine line) => !heldBack && hasUsedSince is not null
            && hasUsedSince(line.SessionId, lastJump is { } jump && jump > line.RaisedAt ? jump : line.RaisedAt);
        lines.RemoveAll(line =>
        {
            if (added.Contains(line) || !(isLookingAt(line.SessionId) || Used(line))) return false;
            acknowledged.Add(line.SessionId);
            return true;
        });
        var commands = Present(added, lines.Count < before, prefs, now, sharing).ToList();
        var suppressed = prefs.StopsJump(now, sharing);
        if (suppressed && IsOut)
        {
            IsOut = false;
            commands.Add(new PresentationCommand.ReturnToMenuBar(ReturnReason.HeldBack));
        }
        if (wasJumpSuppressed && !suppressed && lines.Count > 0 && !IsOut)
        {
            var audible = prefs.SoundEnabled && !prefs.MutesSound(now, sharing);
            commands.Add(JumpOut(audible ? lines[^1].Kind : null, now));
        }
        wasJumpSuppressed = suppressed;
        if (IsOut && commands.Count == 0)
        {
            switch (prefs.AlertMode)
            {
                case AlertMode.StayUntilAcknowledged:
                    if (lastHop is { } hop && (now - hop).TotalSeconds >= prefs.RebounceInterval)
                    {
                        lastHop = now;
                        var replay = prefs.SoundOnRebounce && prefs.SoundEnabled && !prefs.MutesSound(now, sharing);
                        commands.Add(new PresentationCommand.Rebounce(replay ? lines[^1].Kind : null));
                    }
                    break;
                case AlertMode.NotifyOnce:
                    if (lastJump is { } jump && (now - jump).TotalSeconds >= prefs.NotifyOnceHold)
                    {
                        IsOut = false;
                        commands.Add(new PresentationCommand.ReturnToMenuBar(ReturnReason.TimedOut));
                    }
                    break;
            }
        }
        return commands;
    }

    /// <summary>
    /// After Pinch relaunched for an update: Clawd comes back out for the restored alerts the user hadn't
    /// checked, silently. While snoozed or sharing it waits, like any held-back alert.
    /// </summary>
    public IReadOnlyList<PresentationCommand> Resume(AppPreferences prefs, DateTimeOffset now, bool sharing)
    {
        if (lines.Count == 0 || IsOut) return [];
        if (prefs.StopsJump(now, sharing))
        {
            wasJumpSuppressed = true;
            return [];
        }
        return [JumpOut(null, now)];
    }

    public IReadOnlyList<PresentationCommand> Acknowledge(string sessionId, AppPreferences prefs, DateTimeOffset now, bool sharing)
    {
        scheduled.RemoveAll(l => l.SessionId == sessionId);
        acknowledged.Add(sessionId);
        if (!Remove(sessionId)) return [];
        return Present([], true, prefs, now, sharing);
    }

    /// <summary>Adds (or replaces) the line for a session unless the user is already looking at it.</summary>
    AttentionLine? Admit(string id, AlertKind kind, DateTimeOffset at, Func<string, bool> isLookingAt)
    {
        if (lines.Any(l => l.SessionId == id && l.Kind == kind)) return null;
        if (isLookingAt(id))
        {
            acknowledged.Add(id);
            return null;
        }
        lines.RemoveAll(l => l.SessionId == id);
        var line = new AttentionLine(id, kind, at);
        lines.Add(line);
        return line;
    }

    bool Remove(string id) => lines.RemoveAll(l => l.SessionId == id) > 0;

    List<PresentationCommand> Present(List<AttentionLine> added, bool removed, AppPreferences prefs, DateTimeOffset now, bool sharing)
    {
        if (added.Count > 0)
        {
            AlertKind? sound = prefs.SoundEnabled && !prefs.MutesSound(now, sharing) ? added[^1].Kind : null;
            if (prefs.StopsJump(now, sharing)) return sound is { } s ? [new PresentationCommand.SoundCue(s)] : [];
            if (IsOut)
            {
                lastHop = now;
                lastJump = now;
                return [new PresentationCommand.Update(VisibleLines, Overflow, true, sound)];
            }
            return [JumpOut(sound, now)];
        }
        if (!removed || !IsOut) return [];
        if (lines.Count == 0)
        {
            IsOut = false;
            return [new PresentationCommand.ReturnToMenuBar(ReturnReason.Acknowledged)];
        }
        return [new PresentationCommand.Update(VisibleLines, Overflow, false, null)];
    }

    PresentationCommand JumpOut(AlertKind? sound, DateTimeOffset now)
    {
        IsOut = true;
        lastHop = now;
        lastJump = now;
        return new PresentationCommand.JumpOut(VisibleLines, Overflow, sound);
    }
}
