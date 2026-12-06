using System.Globalization;

namespace Pinch.Core;

/// <summary>One usage row of the menu: the bar, the pace marker and the words beside it. Port of <c>UsageMenuView.row</c>.</summary>
/// <param name="Fill">0 to 1, capped.</param>
/// <param name="PaceMarker">0 to 1, where the pace sits; null when there is no pace.</param>
/// <param name="Percent">"42%", or "—" when the window is missing or has reset.</param>
/// <param name="Reset">"1시간 20분 뒤", "월 오전 9:00", "초기화됨", or "" for a missing window.</param>
/// <param name="PaceHelp">"지금 페이스 40% · 2시간 지남"; null without a pace.</param>
public sealed record UsageMenuRow(UsageWindowKind Kind, string Label, double Fill, double? PaceMarker, UsagePaceStatus? Pace,
                                  string Percent, string Reset, string? PaceHelp);

public static class UsageMenuRows
{
    public const string Dash = "—";

    /// <summary>The session row, then the weekly row.</summary>
    public static IReadOnlyList<UsageMenuRow> For(UsageReading reading, DateTimeOffset now, Strings s, CultureInfo culture) =>
        [Row(UsageWindowKind.Session, reading.Session, now, s, culture), Row(UsageWindowKind.Weekly, reading.Weekly, now, s, culture)];

    static UsageMenuRow Row(UsageWindowKind kind, UsageWindow? window, DateTimeOffset now, Strings s, CultureInfo culture)
    {
        var label = s.T(kind == UsageWindowKind.Session ? "usage.session" : "usage.weekly");
        if (window is null) return new(kind, label, 0, null, null, Dash, "", null);
        if (window.ResetsAt <= now) return new(kind, label, 0, null, null, Dash, s.T("usage.wasReset"), null);
        var pace = UsagePace.Of(window, kind, now);
        var help = pace is null ? null
            : s.F("usage.pace.help", (int)Math.Round(pace.Allowance, MidpointRounding.AwayFromZero),
                  UsageText.Duration(TimeSpan.FromSeconds(pace.Elapsed * kind.Duration().TotalSeconds), s));
        return new(kind, label, Math.Clamp(window.UsedPercentage / 100, 0, 1), pace is null ? null : pace.Allowance / 100, pace?.Status,
                   ((int)Math.Floor(window.UsedPercentage)).ToString(CultureInfo.InvariantCulture) + "%",
                   UsageText.Reset(kind, window.ResetsAt, now, s, culture), help);
    }

    /// <summary>"3분 전 기준".</summary>
    public static string Footer(UsageReading reading, DateTimeOffset now, Strings s) =>
        s.F("usage.from", UsageText.Ago(reading.ObservedAt, now, s));
}
