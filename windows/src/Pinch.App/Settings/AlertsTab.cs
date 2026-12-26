using Pinch.Core;

namespace Pinch.App.Settings;

/// <summary>
/// Alerts (inventory §1.2): stay or bounce once, the rebounce interval and its sound (stay mode only), the wait before an
/// approval alert, how much of a session's name the bubble shows (Mac 1.0.2), and screen-sharing quiet with what it holds back. The one Windows caption says what counts as sharing
/// (Windows spec §5.4).
/// </summary>
public sealed class AlertsTab : ISettingsTab
{
    public string TitleKey => "settings.alerts";
    public string Glyph => "";
    public SettingsForm Form { get; }

    public AlertsTab(AppModel model, SettingsColors colors)
    {
        var s = model.Strings;
        var form = Form = new SettingsForm(colors);
        var prefs = model.Preferences;
        bool Stay() => model.Prefs.AlertMode == AlertMode.StayUntilAcknowledged;
        (double, string)[] Seconds(params int[] values) => [.. values.Select(v => ((double)v, s.F("settings.seconds", v)))];

        var main = form.AddSection();
        main.Add(form.Picker(s.T("settings.mode"),
            [(AlertMode.StayUntilAcknowledged, s.T("settings.mode.stay")), (AlertMode.NotifyOnce, s.T("settings.mode.once"))],
            () => model.Prefs.AlertMode, mode => prefs.Update(p => p.AlertMode = mode)));
        main.Add(form.Picker(s.T("settings.rebounce"), Seconds(10, 20, 30, 60), () => model.Prefs.RebounceInterval,
            v => prefs.Update(p => p.RebounceInterval = v)), Stay);
        main.Add(form.Toggle(s.T("settings.rebounce.sound"), () => model.Prefs.SoundOnRebounce, on => prefs.Update(p => p.SoundOnRebounce = on),
            enabled: () => model.Prefs.SoundEnabled), Stay);
        main.Add(form.Picker(s.T("settings.grace"), Seconds(3, 5, 10), () => model.Prefs.WaitingGrace, v => prefs.Update(p => p.WaitingGrace = v)));
        main.Add(form.Picker(s.T("settings.nameLength"),
            [.. Enum.GetValues<NameLength>().Select(l => (l, s.T("settings.nameLength." + l.ToString().ToLowerInvariant())))],
            () => model.Prefs.NameLength, length => prefs.Update(p => p.NameLength = length)));

        var sharing = form.AddSection(s.T("settings.sharing"));
        sharing.Add(form.Toggle(s.T("settings.sharing.enabled"), () => model.Prefs.QuietWhileSharing, on => prefs.Update(p => p.QuietWhileSharing = on)));
        sharing.Add(form.Radios(s.T("settings.sharing.mode"),
            [(SharingQuietMode.Both, s.T("sharing.mode.both")), (SharingQuietMode.MuteSound, s.T("sharing.mode.muteSound")),
             (SharingQuietMode.NoJump, s.T("sharing.mode.noJump"))],
            () => model.Prefs.SharingQuietMode, mode => prefs.Update(p => p.SharingQuietMode = mode), enabled: () => model.Prefs.QuietWhileSharing));
        sharing.Add(form.Caption(() => s.T("settings.sharing.windowsNote"), () => colors.Secondary));
    }

    public void Opened() { }
}
