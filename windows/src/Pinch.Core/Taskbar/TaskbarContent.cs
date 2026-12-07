namespace Pinch.Core;

/// <summary>One usage row of the detailed widget: <c>5h ▮▮▮▮▯▯▯▯▯▯ 42% · 1h 20m</c>.</summary>
public sealed record TaskbarRow(UsageWindowKind Kind, int Percent, int LitSegments, UsagePaceStatus Pace, DateTimeOffset ResetsAt);

/// <summary>What the widget shows beside Clawd: rows for "detailed", one number for "compact".</summary>
public sealed record TaskbarUsage(IReadOnlyList<TaskbarRow> Rows, (bool Weekly, int Percent, UsagePaceStatus Pace) Compact);

public static class TaskbarContent
{
    /// <summary>
    /// Null when the widget shows Clawd alone: usage off, nothing read yet, or "only when yellow or red" while
    /// everything is comfortable (the Mac menu bar's rule, <see cref="UsageDisplay.MenuBar"/>). Windows that
    /// reset since the reading have no row: their old number no longer means anything.
    /// </summary>
    public static TaskbarUsage? For(UsageReading? reading, UsageMenuBarMode mode, DateTimeOffset now)
    {
        if (reading is null || UsageDisplay.MenuBar(reading, mode, now) is not { } compact) return null;
        var current = reading.Current(now);
        var rows = new List<TaskbarRow>();
        foreach (var kind in new[] { UsageWindowKind.Session, UsageWindowKind.Weekly })
        {
            if (current.Window(kind) is not { } window) continue;
            var pace = UsagePace.Of(window, kind, now)?.Status ?? UsagePaceStatus.Comfortable;
            rows.Add(new TaskbarRow(kind, (int)Math.Floor(window.UsedPercentage), LitSegments(window.UsedPercentage), pace, window.ResetsAt));
        }
        return new TaskbarUsage(rows, compact);
    }

    /// <summary>Ten segments, one per 10%, rounded half up.</summary>
    public static int LitSegments(double percent) =>
        Math.Clamp((int)Math.Round(percent / 10, MidpointRounding.AwayFromZero), 0, WidgetLayout.Segments);
}
