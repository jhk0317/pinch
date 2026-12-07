using System.Globalization;

namespace Pinch.Core;

/// <summary>Words for usage: reset times and notices. Port of the Mac's UsageFormat.swift, in the user's regional format.</summary>
public static class UsageText
{
    /// <summary>"1h 20m", "2d 4h", "5m": the two largest of days, hours and minutes (at least a minute; zero units dropped).</summary>
    public static string Duration(TimeSpan span, Strings strings)
    {
        var minutes = Math.Max(1, (long)Math.Floor(span.TotalMinutes));
        long days = minutes / 1440, hours = minutes % 1440 / 60, mins = minutes % 60;
        if (days > 0) return hours > 0 ? strings.F("duration.dh", days, hours) : strings.F("duration.d", days);
        if (hours > 0) return mins > 0 ? strings.F("duration.hm", hours, mins) : strings.F("duration.h", hours);
        return strings.F("duration.m", mins);
    }

    /// <summary>
    /// "월 오전 9:00", "Mon 9:00 AM": the weekday and the culture's short time, for the weekly reset, on the user's clock
    /// (<paramref name="zone"/>, the computer's by default): Claude's reset times arrive in UTC.
    /// </summary>
    public static string Day(DateTimeOffset at, CultureInfo culture, TimeZoneInfo? zone = null)
    {
        var local = TimeZoneInfo.ConvertTime(at, zone ?? TimeZoneInfo.Local);
        return local.ToString("ddd", culture) + " " + local.ToString(culture.DateTimeFormat.ShortTimePattern, culture);
    }

    /// <summary>When a window resets: "in 1h 20m" for the session, "Mon 9:00 AM" for the week.</summary>
    public static string Reset(UsageWindowKind kind, DateTimeOffset at, DateTimeOffset now, Strings strings, CultureInfo culture, TimeZoneInfo? zone = null) =>
        kind == UsageWindowKind.Session ? strings.F("usage.resetsIn", Duration(at - now, strings)) : Day(at, culture, zone);

    /// <summary>"just now" under a minute, else the largest whole unit: "3 min ago", "2 hr ago", "3 days ago".</summary>
    public static string Ago(DateTimeOffset observed, DateTimeOffset now, Strings strings)
    {
        var span = now - observed;
        if (span.TotalMinutes < 1) return strings.T("elapsed.now");
        if (span.TotalHours < 1) return strings.F("ago.minutes", (long)span.TotalMinutes);
        if (span.TotalDays < 1) return strings.F("ago.hours", (long)span.TotalHours);
        return strings.F("ago.days", (long)span.TotalDays);
    }

    public static string Notice(UsageNotice notice, DateTimeOffset now, Strings strings, CultureInfo culture, TimeZoneInfo? zone = null)
    {
        var session = notice.Kind == UsageWindowKind.Session;
        switch (notice.Event)
        {
            case UsageEvent.Crossed(var threshold, var percent):
                var when = notice.ResetsAt is { } at ? (session ? Duration(at - now, strings) : Day(at, culture, zone)) : "?";
                if (threshold >= 100 || percent >= 100)
                    return strings.F(session ? "usage.notice.sessionLimit" : "usage.notice.weeklyLimit", when);
                return strings.F(session ? "usage.notice.session" : "usage.notice.weekly", percent, when);
            default:
                return strings.T(session ? "usage.notice.sessionBack" : "usage.notice.weeklyBack");
        }
    }
}
