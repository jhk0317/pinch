using Pinch.Core;

namespace Pinch.App.Settings;

/// <summary>
/// Usage (the Mac's <c>UsageSettings</c>): for Claude Code Pinch's status line on or off (also after "Not Now" on the menu's
/// offer; a failure in red under it), the claude.ai page, starting the next session when one resets, and the terminal line or
/// a line under the user's own; for Codex its usage on or off and its page; then auto-refresh, where the numbers show and
/// which ones, the Windows taskbar style, and the thresholds for the characters' short jumps.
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

        // A section per tool, named when there are two.
        bool Both() => model.Prefs.Agents.Count > 1;
        var claude = form.AddSection(Strings.Name(Agent.Claude), visible: () => model.Uses(Agent.Claude), titled: Both);
        claude.Add(SettingsForm.Stack(
            form.Toggle(s.T("settings.usage.show"), () => model.UsageInstalled, SetUsage),
            form.Caption(() => usageMessage, () => colors.Error, selectable: true)));
        claude.Add(SettingsForm.Buttons(form.Button(() => s.T("menu.usageDetails"), () => model.OpenUsagePage(Agent.Claude))));
        claude.Add(SettingsForm.Stack(
            form.Toggle(s.T("settings.usage.startNextSession"), () => model.Prefs.StartNextSession, on => prefs.Update(p => p.StartNextSession = on),
                enabled: () => model.UsageInstalled),
            form.Caption(() => s.T("settings.usage.startNextSession.caption"), () => colors.Secondary)));
        claude.Add(form.Toggle(s.T("settings.usage.underOwnLine"), () => model.Prefs.UsageUnderOwnLine, on => prefs.Update(p => p.UsageUnderOwnLine = on)),
            () => chained);
        claude.Add(form.Toggle(s.T("settings.usage.terminal"), () => model.Prefs.UsageInTerminal, on => prefs.Update(p => p.UsageInTerminal = on)),
            () => !chained);

        var codex = form.AddSection(Strings.Name(Agent.Codex), visible: () => model.Uses(Agent.Codex), titled: Both);
        codex.Add(form.Toggle(s.T("settings.usage.show", Agent.Codex), () => model.Prefs.CodexUsage, on => prefs.Update(p => p.CodexUsage = on)));
        codex.Add(SettingsForm.Buttons(form.Button(() => s.T("menu.usageDetails", Agent.Codex), () => model.OpenUsagePage(Agent.Codex))));

        var display = form.AddSection(s.T("settings.usage.display"));
        display.Add(form.Picker(s.T("settings.usage.refresh"),
            [.. UsageRefreshPolicy.Intervals.Select(v => (v, s.T($"settings.usage.refresh.{(int)v}"))), (0.0, s.T("settings.usage.refresh.off"))],
            () => model.Prefs.UsageRefreshInterval, v => prefs.Update(p => p.UsageRefreshInterval = v)));
        System.Windows.Controls.Grid Beside(string label) => form.Picker(s.T(label),
            [(UsageMenuBarMode.Always, s.T("settings.usage.menuBar.always")), (UsageMenuBarMode.WhenWarning, s.T("settings.usage.menuBar.whenWarning")),
             (UsageMenuBarMode.Off, s.T("settings.usage.menuBar.off"))],
            () => model.Prefs.UsageMenuBar, mode => prefs.Update(p => p.UsageMenuBar = mode));
        // "Next to Clawd" only while he is the only one.
        display.Add(Beside("settings.usage.menuBar"), () => !model.Uses(Agent.Codex));
        display.Add(Beside("settings.usage.menuBar.any.windows"), () => model.Uses(Agent.Codex));
        display.Add(form.Picker(s.T("settings.usage.menuBarFigure"),
            [.. Enum.GetValues<UsageMenuBarFigure>().Select(f => (f, s.T("settings.usage.menuBarFigure." + f.ToString().ToLowerInvariant())))],
            () => model.Prefs.UsageMenuBarFigure, figure => prefs.Update(p => p.UsageMenuBarFigure = figure),
            enabled: () => model.Prefs.UsageMenuBar != UsageMenuBarMode.Off));
        display.Add(form.Picker(s.T("settings.taskbarStyle"),
            [(TaskbarStyle.Detailed, s.T("settings.taskbarStyle.detailed")), (TaskbarStyle.Compact, s.T("settings.taskbarStyle.compact")),
             (TaskbarStyle.TrayOnly, s.T("settings.taskbarStyle.trayOnly"))],
            () => prefs.Windows.TaskbarStyle, style => prefs.UpdateWindows(w => w.TaskbarStyle = style)));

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
