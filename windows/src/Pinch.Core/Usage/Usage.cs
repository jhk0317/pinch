using System.Text.Json;

namespace Pinch.Core;

/// <summary>One rate-limit window as Claude Code reports it to its status line (Mac spec §5.11).</summary>
public sealed record UsageWindow(double UsedPercentage, DateTimeOffset ResetsAt);

/// <summary>
/// The 5-hour ("session") and 7-day ("weekly") windows from Claude Code's status line input, and when
/// they were seen. Claude Code sends them only to Pro, Max and Ultra subscribers, and only after a
/// session's first response, so either may be missing. Port of <c>Usage.swift</c>.
/// </summary>
public sealed record UsageReading(UsageWindow? Session, UsageWindow? Weekly, DateTimeOffset ObservedAt)
{
    /// <summary>null when the input carries no usable window (no subscription, no response yet, other JSON).</summary>
    public static UsageReading? Parse(ReadOnlySpan<byte> statusLineInput, DateTimeOffset now)
    {
        try
        {
            using var doc = JsonDocument.Parse(statusLineInput.ToArray());   // rejects trailing garbage, like the Mac
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("rate_limits", out var limits)
                || limits.ValueKind != JsonValueKind.Object) return null;
            UsageWindow? session = Window(limits, "five_hour"), weekly = Window(limits, "seven_day");
            return session is null && weekly is null ? null : new UsageReading(session, weekly, now);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    static UsageWindow? Window(JsonElement limits, string name)
    {
        if (!limits.TryGetProperty(name, out var window) || window.ValueKind != JsonValueKind.Object) return null;
        if (!Number(window, "used_percentage", out var used) || !Number(window, "resets_at", out var resets)) return null;
        // Clamped, so a strange value can never break a conversion to int.
        return new UsageWindow(Math.Clamp(used, 0, 1000), UnixTime.FromSeconds(resets));
    }

    static bool Number(JsonElement o, string name, out double value)
    {
        value = 0;
        return o.TryGetProperty(name, out var e) && e.ValueKind == JsonValueKind.Number && e.TryGetDouble(out value) && double.IsFinite(value);
    }

    /// <summary>
    /// This reading (from one session's status line) folded into the saved one; null when nothing changed,
    /// so the file and its time stay. Within one window usage only grows, so a session repeating an older
    /// number can't lower it; a window this session doesn't report is kept until it resets.
    /// </summary>
    public UsageReading? MergedInto(UsageReading? saved, DateTimeOffset now)
    {
        UsageWindow? Merge(UsageWindow? fresh, UsageWindow? old)
        {
            old = old is not null && old.ResetsAt > now ? old : null;
            if (fresh is null) return old;
            if (old is null || Math.Abs((fresh.ResetsAt - old.ResetsAt).TotalSeconds) > UsageMonitor.SamePeriodTolerance) return fresh;
            return new UsageWindow(Math.Max(fresh.UsedPercentage, old.UsedPercentage), fresh.ResetsAt);
        }
        UsageWindow? session = Merge(Session, saved?.Session), weekly = Merge(Weekly, saved?.Weekly);
        if (saved is not null && session == saved.Session && weekly == saved.Weekly) return null;
        return new UsageReading(session, weekly, now);
    }

    /// <summary>Without the windows that have reset since: their old numbers no longer mean anything.</summary>
    public UsageReading Current(DateTimeOffset now) =>
        this with { Session = Session is { } s && s.ResetsAt > now ? s : null, Weekly = Weekly is { } w && w.ResetsAt > now ? w : null };

    public UsageWindow? Window(UsageWindowKind kind) => kind == UsageWindowKind.Session ? Session : Weekly;

    /// <summary>usage.json, in the Mac app's format; null when it isn't a reading.</summary>
    public static UsageReading? FromJson(ReadOnlySpan<byte> json)
    {
        try { return JsonSerializer.Deserialize(json, PinchJsonContext.Default.UsageReading); }
        catch (JsonException) { return null; }
    }

    public string ToJson() => JsonSerializer.Serialize(this, PinchJsonContext.Default.UsageReading);
}

[System.Text.Json.Serialization.JsonConverter(typeof(CamelEnum<UsageWindowKind>))]
public enum UsageWindowKind { Session, Weekly }

/// <summary>How close a window is to its limit: orange from the lowest threshold the user set, red from 95%.</summary>
public enum UsageLevel { Normal, Warning, Critical }

public static class UsageLevels
{
    public const double CriticalPercentage = 95;

    public static UsageLevel Level(double percentage, IReadOnlyCollection<int> thresholds)
    {
        if (percentage >= CriticalPercentage) return UsageLevel.Critical;
        if (thresholds.Count > 0 && percentage >= thresholds.Min()) return UsageLevel.Warning;
        return UsageLevel.Normal;
    }
}

/// <summary>When the number shows next to Clawd.</summary>
[System.Text.Json.Serialization.JsonConverter(typeof(CamelEnum<UsageMenuBarMode>))]
public enum UsageMenuBarMode { Always, WhenWarning, Off }

public static class UsageDisplay
{
    /// <summary>
    /// The session percentage, or the week's ("W 85%") when the week is more urgent or the session window
    /// is missing. null when there's nothing to show in this mode.
    /// </summary>
    public static (bool Weekly, int Percent, UsageLevel Level)? MenuBar(UsageReading? reading, IReadOnlyCollection<int> sessionThresholds,
        IReadOnlyCollection<int> weeklyThresholds, UsageMenuBarMode mode, DateTimeOffset now)
    {
        if (mode == UsageMenuBarMode.Off || reading is null) return null;
        var current = reading.Current(now);
        (bool Weekly, double Pct, UsageLevel Level)? session = current.Session is { } s
            ? (false, s.UsedPercentage, UsageLevels.Level(s.UsedPercentage, sessionThresholds)) : null;
        (bool Weekly, double Pct, UsageLevel Level)? weekly = current.Weekly is { } w
            ? (true, w.UsedPercentage, UsageLevels.Level(w.UsedPercentage, weeklyThresholds)) : null;
        var shown = session is { } a && weekly is { } b ? (b.Level > a.Level ? b : a) : session ?? weekly;
        if (shown is not { } pick || (mode != UsageMenuBarMode.Always && pick.Level < UsageLevel.Warning)) return null;
        return (pick.Weekly, (int)Math.Floor(pick.Pct), pick.Level);
    }
}

public static class UsageThresholds
{
    public static readonly IReadOnlyList<int> Defaults = [80, 100];

    /// <summary>Whole percentages from 1 to 100, each once, in order.</summary>
    public static int[] Normalized(IEnumerable<int> values) => values.Where(v => v is >= 1 and <= 100).Distinct().Order().ToArray();
}
