using System.Text;

namespace Pinch.Core;

/// <summary>The helper's settings file (<c>statusline.json</c>), kept current by the app. Port of <c>StatusLineSetup.config(for:)</c>.</summary>
public static class StatusLineConfigs
{
    public static StatusLineConfig For(AppPreferences prefs, Strings strings) => new()
    {
        ShowInTerminal = prefs.UsageInTerminal,
        AppendToPrevious = prefs.UsageUnderOwnLine,
        SessionLabel = strings.T("usage.session"),
        WeeklyLabel = strings.T("usage.weekly"),
        SessionWarnAt = prefs.SessionThresholds.Length == 0 ? null : prefs.SessionThresholds.Min(),
        WeeklyWarnAt = prefs.WeeklyThresholds.Length == 0 ? null : prefs.WeeklyThresholds.Min(),
    };

    /// <summary>Writes the file (atomically) unless it already holds exactly this.</summary>
    public static void Save(StatusLineConfig wanted, string path)
    {
        var json = wanted.ToJson();
        if (StatusLineConfig.Load(path) is { } current && current.ToJson() == json) return;
        AtomicFile.Write(path, new UTF8Encoding(false).GetBytes(json));
    }
}
