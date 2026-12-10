using Pinch.Core;

namespace Pinch.App.Settings;

/// <summary>
/// Usage (inventory §1.3): Pinch's status line on or off (also after "Not Now" on the menu's offer; a failure in red
/// under it), the claude.ai page, auto-refresh, starting the next session when one resets, where the numbers show (next to Clawd and which ones, Mac 1.0.4; the Windows taskbar style, the
/// terminal line or a line under the user's own), and the thresholds for Clawd's short jumps.
/// </summary>
public sealed class UsageTab : ISettingsTab
{
    readonly AppModel model;
    string? usageMessage;
    /// <summary>Pinch's status line runs one the user had (then the terminal toggle means "under it").</summary>
    bool chained;

    public string TitleKey => "settings.usage";
    public string Glyph => "";
    public SettingsForm Form { get; }

    public UsageTab(AppModel model, SettingsColors colors)
    {
        this.model = model;
        var s = model.Strings;
        var form = Form = new SettingsForm(colors);
        var prefs = model.Preferences;

        var main = form.AddSection();
        main.Add(SettingsForm.Stack(
            form.Toggle(s.T("settings.usage.show"), () => model.UsageInstalled, SetUsage),
            form.Caption(() => usageMessage, () => colors.Error, selectable: true)));
        main.Add(SettingsForm.Buttons(form.Button(() => s.T("menu.usageDetails"), model.OpenUsagePage)));

        var refresh = form.AddSection();
        refresh.Add(form.Picker(s.T("settings.usage.refresh"),
            [.. UsageRefreshPolicy.Intervals.Select(v => (v, s.T($"settings.usage.refresh.{(int)v}"))), (0.0, s.T("settings.usage.refresh.off"))],
            () => model.Prefs.UsageRefreshInterval, v => prefs.Update(p => p.UsageRefreshInterval = v)));
        refresh.Add(SettingsForm.Stack(
            form.Toggle(s.T("settings.usage.startNextSession"), () => model.Prefs.StartNextSession, on => prefs.Update(p => p.StartNextSession = on),
                enabled: () => model.UsageInstalled),
            form.Caption(() => s.T("settings.usage.startNextSession.caption"), () => colors.Secondary)));

        var display = form.AddSection(s.T("settings.usage.display"));
        display.Add(form.Picker(s.T("settings.usage.menuBar"),
            [(UsageMenuBarMode.Always, s.T("settings.usage.menuBar.always")), (UsageMenuBarMode.WhenWarning, s.T("settings.usage.menuBar.whenWarning")),
             (UsageMenuBarMode.Off, s.T("settings.usage.menuBar.off"))],
            () => model.Prefs.UsageMenuBar, mode => prefs.Update(p => p.UsageMenuBar = mode)));
        display.Add(form.Picker(s.T("settings.usage.menuBarFigure"),
            [.. Enum.GetValues<UsageMenuBarFigure>().Select(f => (f, s.T("settings.usage.menuBarFigure." + f.ToString().ToLowerInvariant())))],
            () => model.Prefs.UsageMenuBarFigure, figure => prefs.Update(p => p.UsageMenuBarFigure = figure),
            enabled: () => model.Prefs.UsageMenuBar != UsageMenuBarMode.Off));
        display.Add(form.Picker(s.T("settings.taskbarStyle"),
            [(TaskbarStyle.Detailed, s.T("settings.taskbarStyle.detailed")), (TaskbarStyle.Compact, s.T("settings.taskbarStyle.compact")),
             (TaskbarStyle.TrayOnly, s.T("settings.taskbarStyle.trayOnly"))],
            () => prefs.Windows.TaskbarStyle, style => prefs.UpdateWindows(w => w.TaskbarStyle = style)));
        display.Add(form.Toggle(s.T("settings.usage.underOwnLine"), () => model.Prefs.UsageUnderOwnLine, on => prefs.Update(p => p.UsageUnderOwnLine = on)),
            () => chained);
        display.Add(form.Toggle(s.T("settings.usage.terminal"), () => model.Prefs.UsageInTerminal, on => prefs.Update(p => p.UsageInTerminal = on)),
            () => !chained);

        var alerts = form.AddSection(s.T("settings.usage.alerts"));
        alerts.Add(ThresholdEditor.Build(form, s, s.T("usage.session"), () => model.Prefs.SessionThresholds, v => prefs.Update(p => p.SessionThresholds = v)));
        alerts.Add(ThresholdEditor.Build(form, s, s.T("usage.weekly"), () => model.Prefs.WeeklyThresholds, v => prefs.Update(p => p.WeeklyThresholds = v)));
        alerts.Add(form.Toggle(s.T("settings.usage.limitBack"), () => model.Prefs.UsageLimitBack, on => prefs.Update(p => p.UsageLimitBack = on)));
    }

    public void Opened() => chained = model.UsageInstalled && model.StatusLine.ChainsAnother;

    /// <summary>Turns Pinch's status line on or off; a failure is shown under the toggle (Mac <c>setUsage</c>).</summary>
    void SetUsage(bool on)
    {
        usageMessage = on ? model.TurnOnUsage() : model.TurnOffUsage();
        Opened();
        Form.Refresh();
    }
}
