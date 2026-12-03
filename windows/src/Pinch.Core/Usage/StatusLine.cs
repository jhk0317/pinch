using System.Text.Json;
using System.Text.Json.Serialization;

namespace Pinch.Core;

/// <summary>
/// What the app tells the helper's status line mode, in <c>&lt;root&gt;/statusline.json</c> (Mac spec §5.11):
/// the helper can't read the app's preferences, and the labels come in the user's language.
/// </summary>
public sealed class StatusLineConfig
{
    public bool ShowInTerminal { get; set; } = true;

    /// <summary>With someone else's status line chained: also print Pinch's line under theirs.</summary>
    public bool AppendToPrevious { get; set; }

    public string SessionLabel { get; set; } = "Session";
    public string WeeklyLabel { get; set; } = "Weekly";

    /// <summary>The lowest threshold of each window, where its number turns orange (null: never). Written as null, never left out.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
    public int? SessionWarnAt { get; set; } = 80;

    [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
    public int? WeeklyWarnAt { get; set; } = 80;

    public static StatusLineConfig FromJson(ReadOnlySpan<byte> json) =>
        JsonSerializer.Deserialize(json, PinchJsonContext.Default.StatusLineConfig) ?? new StatusLineConfig();

    public string ToJson() => JsonSerializer.Serialize(this, PinchJsonContext.Default.StatusLineConfig);

    public static StatusLineConfig? Load(string path)
    {
        try { return FromJson(File.ReadAllBytes(path)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }
}

public static class StatusLineText
{
    const string Dim = "\u001b[2m", Reset = "\u001b[0m", Orange = "\u001b[33m", Red = "\u001b[31m";

    /// <summary>"Session 42% · Weekly 18%" in dim text, each number past its threshold in color. null when no window is current.</summary>
    public static string? Render(UsageReading reading, StatusLineConfig config, DateTimeOffset now)
    {
        var current = reading.Current(now);
        var parts = new List<string>();
        foreach (var (label, window, warnAt) in new[] { (config.SessionLabel, current.Session, config.SessionWarnAt), (config.WeeklyLabel, current.Weekly, config.WeeklyWarnAt) })
        {
            if (window is null) continue;
            var percent = $"{(int)Math.Floor(window.UsedPercentage)}%";
            parts.Add(UsageLevels.Level(window.UsedPercentage, warnAt is { } w ? [w] : []) switch
            {
                UsageLevel.Normal => $"{Dim}{label} {percent}{Reset}",
                UsageLevel.Warning => $"{Dim}{label} {Reset}{Orange}{percent}{Reset}",
                _ => $"{Dim}{label} {Reset}{Red}{percent}{Reset}",
            });
        }
        return parts.Count == 0 ? null : string.Join($"{Dim} · {Reset}", parts);
    }

    /// <summary>The chained status line's output first; Pinch's line alone, or under it when asked to.</summary>
    public static string Compose(string? previous, string? ours, bool append)
    {
        // One line end dropped, "\n" or "\r\n" (a Windows status line prints the latter).
        var theirs = previous is null ? "" : previous.EndsWith("\r\n", StringComparison.Ordinal) ? previous[..^2]
            : previous.EndsWith('\n') ? previous[..^1] : previous;
        if (ours is null) return theirs;
        if (previous is null || theirs.Length == 0) return ours;
        return append ? theirs + "\n" + ours : theirs;
    }
}
