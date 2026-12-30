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

    /// <summary>The same use rounded another way can differ by this much (<c>/usage</c> says 11 for 10.1%).</summary>
    const double RoundingTolerance = 1.0;

    /// <summary>
    /// One window: the fresh number, also when it is lower (usage can drop within a window: moving to a bigger plan
    /// took a week from 22% to 11%), unless that is only rounding; the old one until it resets.
    /// </summary>
    internal static UsageWindow? Merge(UsageWindow? fresh, UsageWindow? old, DateTimeOffset now)
    {
        old = old is not null && old.ResetsAt > now ? old : null;
        if (fresh is null) return old;
        if (old is null || Math.Abs((fresh.ResetsAt - old.ResetsAt).TotalSeconds) > UsageMonitor.SamePeriodTolerance
            || old.UsedPercentage - fresh.UsedPercentage is < 0 or > RoundingTolerance) return fresh;
        return new UsageWindow(old.UsedPercentage, fresh.ResetsAt);
    }

    /// <summary>
    /// The picture from Claude Code's two sources (the status line after each response, <c>/usage</c> on
    /// demand): the newer one's numbers, the older one's for a window it lacks, timed by the newer.
    /// </summary>
    public static UsageReading? Newest(UsageReading? a, UsageReading? b)
    {
        if (a is null || b is null) return a ?? b;
        var (older, newer) = a.ObservedAt <= b.ObservedAt ? (a, b) : (b, a);
        var now = newer.ObservedAt;
        return new UsageReading(Merge(newer.Session, older.Session, now), Merge(newer.Weekly, older.Weekly, now), now);
    }

    /// <summary>
    /// What <c>/usage</c> last fetched, from Claude Code's state file (<c>~/.claude.json</c>,
    /// <c>cachedUsageUtilization</c>). Not a documented format: null when it isn't there or doesn't parse.
    /// <c>utilization</c> is the rounded number claude.ai shows; reset times are cut to whole seconds.
    /// </summary>
    public static UsageReading? ParseClaudeState(ReadOnlySpan<byte> json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json.ToArray());
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("cachedUsageUtilization", out var cached)
                || cached.ValueKind != JsonValueKind.Object || !Number(cached, "fetchedAtMs", out var fetchedMs)
                || !cached.TryGetProperty("utilization", out var windows) || windows.ValueKind != JsonValueKind.Object) return null;
            UsageWindow? session = CachedWindow(windows, "five_hour"), weekly = CachedWindow(windows, "seven_day");
            return session is null && weekly is null ? null : new UsageReading(session, weekly, UnixTime.FromSeconds(fetchedMs / 1000));
        }
        catch (JsonException)
        {
            return null;
        }
    }

    static UsageWindow? CachedWindow(JsonElement windows, string name)
    {
        if (!windows.TryGetProperty(name, out var w) || w.ValueKind != JsonValueKind.Object
            || !w.TryGetProperty("resets_at", out var r) || r.ValueKind != JsonValueKind.String
            || WholeSeconds(r.GetString()!) is not { } resets) return null;
        double used;
        if (Number(w, "utilization", out var rounded)) used = rounded;
        else if (Number(w, "utilization_precise", out var precise)) used = Math.Round(precise, MidpointRounding.AwayFromZero);
        else return null;
        return new UsageWindow(Math.Clamp(used, 0, 1000), resets);
    }

    /// <summary><c>2026-12-04T05:20:00.848836+00:00</c> → 05:20:00 (fraction dropped; any number of digits).</summary>
    static DateTimeOffset? WholeSeconds(string text)
    {
        var trimmed = System.Text.RegularExpressions.Regex.Replace(text, @"\.\d+", "");
        return DateTimeOffset.TryParseExact(trimmed, ["yyyy-MM-dd'T'HH:mm:ssK", "yyyy-MM-dd'T'HH:mm:ss'Z'"],
            System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AssumeUniversal, out var date) ? date : null;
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

/// <summary>What one session last reported.</summary>
public sealed record UsageReport(UsageWindow? Session, UsageWindow? Weekly);

/// <summary>
/// What the helper keeps in <c>usage.json</c>: the reading (its own keys, so the app reads the file as a
/// <see cref="UsageReading"/>), and what each session last reported. A session's status line repeats the numbers
/// of its last response for as long as it is open, so a report counts only when it differs from that session's
/// last one; a repeated one may be hours old, whatever its numbers. Port of <c>StatusLineUsage</c> in Usage.swift.
/// </summary>
/// <param name="Reports">By session id, until the windows it reported have reset; null in a file from before it.</param>
public sealed record StatusLineUsage(UsageWindow? Session, UsageWindow? Weekly, DateTimeOffset ObservedAt,
    Dictionary<string, UsageReport>? Reports = null)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public UsageReading Reading => new(Session, Weekly, ObservedAt);

    /// <summary>
    /// How often a status line repeating the saved numbers moves <see cref="ObservedAt"/> forward. The status
    /// line runs every few hundred ms while Claude answers; the file needn't be rewritten that often.
    /// </summary>
    public const double ConfirmInterval = 15;

    /// <summary>
    /// <paramref name="saved"/> with one session's report folded in; null when there's nothing to write. A window
    /// the session doesn't report is kept until it resets. <see cref="ObservedAt"/> is when the numbers were last
    /// confirmed: repeating the saved numbers moves it forward (at most every <see cref="ConfirmInterval"/>),
    /// repeating others doesn't.
    /// </summary>
    public static StatusLineUsage? Folding(UsageReading report, string sessionId, StatusLineUsage? saved, DateTimeOffset now)
    {
        var fresh = report.Current(now);
        if (fresh.Session is null && fresh.Weekly is null) return null;   // a session from an earlier window
        var last = new UsageReport(report.Session, report.Weekly);
        if (saved?.Reports?.GetValueOrDefault(sessionId) == last)
        {
            var agrees = (fresh.Session is null || fresh.Session.UsedPercentage == saved.Session?.UsedPercentage)
                && (fresh.Weekly is null || fresh.Weekly.UsedPercentage == saved.Weekly?.UsedPercentage);
            return agrees && (now - saved.ObservedAt).TotalSeconds >= ConfirmInterval ? saved with { ObservedAt = now } : null;
        }
        var reports = (saved?.Reports ?? []).Where(r => r.Value.Session?.ResetsAt > now || r.Value.Weekly?.ResetsAt > now)
            .ToDictionary(r => r.Key, r => r.Value);
        reports[sessionId] = last;
        return new StatusLineUsage(UsageReading.Merge(fresh.Session, saved?.Session, now),
            UsageReading.Merge(fresh.Weekly, saved?.Weekly, now), now, reports);
    }

    /// <summary>The session a status line's input is from ("" when it doesn't say).</summary>
    public static string SessionId(ReadOnlySpan<byte> statusLineInput)
    {
        try
        {
            using var doc = JsonDocument.Parse(statusLineInput.ToArray());
            return doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("session_id", out var id)
                && id.ValueKind == JsonValueKind.String ? id.GetString()! : "";
        }
        catch (JsonException)
        {
            return "";
        }
    }

    /// <summary>usage.json, in the Mac app's format; null when it isn't a reading.</summary>
    public static StatusLineUsage? FromJson(ReadOnlySpan<byte> json)
    {
        try { return JsonSerializer.Deserialize(json, PinchJsonContext.Default.StatusLineUsage); }
        catch (JsonException) { return null; }
    }

    public string ToJson() => JsonSerializer.Serialize(this, PinchJsonContext.Default.StatusLineUsage);
}

[System.Text.Json.Serialization.JsonConverter(typeof(CamelEnum<UsageWindowKind>))]
public enum UsageWindowKind { Session, Weekly }

public static class UsageWindowKinds
{
    /// <summary>How long the window lasts: five hours, seven days.</summary>
    public static TimeSpan Duration(this UsageWindowKind kind) => kind == UsageWindowKind.Session ? TimeSpan.FromHours(5) : TimeSpan.FromDays(7);
}

/// <summary>
/// How a window's use compares with its pace (user request 2026-12-04, after Claude-Usage-Tracker): green below
/// 70% of the pace, yellow from 70%, red from the pace itself (the user's pick).
/// </summary>
public enum UsagePaceStatus { Comfortable, Near, Over }

/// <summary>
/// What a window allows by now: the share of it that has passed. Early in a window the numbers jump, so for its
/// first 15% the pace counts as 15%. Port of <c>UsagePace</c> in Usage.swift.
/// </summary>
/// <param name="Allowance">How much may be used by now, 0–100 (where the menu's marker sits).</param>
/// <param name="Elapsed">The share of the window that has passed, 0–1.</param>
public sealed record UsagePace(double Allowance, double Elapsed, UsagePaceStatus Status)
{
    public const double NearRatio = 0.70;
    public const double Earliest = 0.15;

    /// <summary>null once the window has reset.</summary>
    public static UsagePace? Of(UsageWindow window, UsageWindowKind kind, DateTimeOffset now)
    {
        var remaining = (window.ResetsAt - now).TotalSeconds;
        if (remaining <= 0) return null;
        var elapsed = Math.Min(Math.Max(1 - remaining / kind.Duration().TotalSeconds, 0), 1);
        var allowance = Math.Max(elapsed, Earliest) * 100;
        var ratio = window.UsedPercentage / allowance;
        var status = ratio >= 1 ? UsagePaceStatus.Over : ratio >= NearRatio ? UsagePaceStatus.Near : UsagePaceStatus.Comfortable;
        return new UsagePace(allowance, elapsed, status);
    }
}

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

/// <summary>When the number shows next to Clawd. <c>WhenWarning</c>: only while the shown window is yellow or red for its pace.</summary>
[System.Text.Json.Serialization.JsonConverter(typeof(CamelEnum<UsageMenuBarMode>))]
public enum UsageMenuBarMode { Always, WhenWarning, Off }

/// <summary>
/// Which figure shows next to Clawd (the Mac's Settings › Usage shown). <c>Auto</c> is the rule from before the choice:
/// the session, or the week when it is further along its pace.
/// </summary>
[System.Text.Json.Serialization.JsonConverter(typeof(CamelEnum<UsageMenuBarFigure>))]
public enum UsageMenuBarFigure { Session, Weekly, Auto, Both }

public static class UsageDisplay
{
    /// <summary>
    /// The figures to show for the user's choice, the session first. With <c>WhenWarning</c> only yellow or red figures
    /// show. A window with no reading, or past its reset, doesn't show; only <c>Auto</c> falls back to the other window.
    /// </summary>
    public static IReadOnlyList<(bool Weekly, int Percent, UsagePaceStatus Pace)> MenuBarItems(UsageReading? reading, UsageMenuBarMode mode,
        UsageMenuBarFigure figure, DateTimeOffset now)
    {
        if (figure == UsageMenuBarFigure.Auto) return MenuBar(reading, mode, now) is { } shown ? [shown] : [];
        if (mode == UsageMenuBarMode.Off || reading is null) return [];
        var current = reading.Current(now);
        UsageWindowKind[] kinds = figure switch
        {
            UsageMenuBarFigure.Session => [UsageWindowKind.Session],
            UsageMenuBarFigure.Weekly => [UsageWindowKind.Weekly],
            _ => [UsageWindowKind.Session, UsageWindowKind.Weekly],
        };
        var items = new List<(bool Weekly, int Percent, UsagePaceStatus Pace)>();
        foreach (var kind in kinds)
        {
            if (current.Window(kind) is not { } window || UsagePace.Of(window, kind, now) is not { } pace) continue;
            if (mode != UsageMenuBarMode.Always && pace.Status < UsagePaceStatus.Near) continue;
            items.Add((kind == UsageWindowKind.Weekly, (int)Math.Floor(window.UsedPercentage), pace.Status));
        }
        return items;
    }

    /// <summary>
    /// The session percentage, or the week's ("W 85%") when the week is further along its pace or the session window
    /// is missing, with the pace's color. null when there's nothing to show in this mode.
    /// </summary>
    public static (bool Weekly, int Percent, UsagePaceStatus Pace)? MenuBar(UsageReading? reading, UsageMenuBarMode mode, DateTimeOffset now)
    {
        if (mode == UsageMenuBarMode.Off || reading is null) return null;
        var current = reading.Current(now);
        (bool Weekly, double Pct, UsagePaceStatus Pace)? Entry(UsageWindow? window, UsageWindowKind kind) =>
            window is not null && UsagePace.Of(window, kind, now) is { } pace ? (kind == UsageWindowKind.Weekly, window.UsedPercentage, pace.Status) : null;
        var session = Entry(current.Session, UsageWindowKind.Session);
        var weekly = Entry(current.Weekly, UsageWindowKind.Weekly);
        var shown = session is { } a && weekly is { } b ? (b.Pace > a.Pace ? b : a) : session ?? weekly;
        if (shown is not { } pick || (mode != UsageMenuBarMode.Always && pick.Pace < UsagePaceStatus.Near)) return null;
        return (pick.Weekly, (int)Math.Floor(pick.Pct), pick.Pace);
    }
}

public static class UsageThresholds
{
    public static readonly IReadOnlyList<int> Defaults = [80, 100];

    /// <summary>Whole percentages from 1 to 100, each once, in order.</summary>
    public static int[] Normalized(IEnumerable<int> values) => values.Where(v => v is >= 1 and <= 100).Distinct().Order().ToArray();

    /// <summary>
    /// What the Settings window's threshold field holds (Mac <c>ThresholdEditor.parsed</c>): spaces around it and one
    /// trailing "%" are allowed; a whole number 1…100 in ASCII digits, else null.
    /// </summary>
    public static int? Parse(string? text)
    {
        var value = (text ?? "").Trim();
        if (value.EndsWith('%')) value = value[..^1].TrimEnd();
        if (value.Length is 0 or > 3 || !value.All(char.IsAsciiDigit)) return null;
        var number = int.Parse(value, System.Globalization.CultureInfo.InvariantCulture);
        return number is >= 1 and <= 100 ? number : null;
    }
}
