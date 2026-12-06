namespace Pinch.App.Settings;

/// <summary>Sound (inventory §1.4): on or off, the volume, and the ten sounds with previews.</summary>
public sealed class SoundTab : ISettingsTab
{
    public string TitleKey => "settings.sound";
    public string Glyph => "";
    public SettingsForm Form { get; }

    public SoundTab(AppModel model, SettingsColors colors)
    {
        var s = model.Strings;
        var form = Form = new SettingsForm(colors);
        var prefs = model.Preferences;
        var main = form.AddSection();
        main.Add(form.Toggle(s.T("settings.sound.enabled"), () => model.Prefs.SoundEnabled, on => prefs.Update(p => p.SoundEnabled = on)));
        main.Add(form.Slider(s.T("settings.volume"), 0, 1, () => model.Prefs.Volume, v => prefs.Update(p => p.Volume = v)));
        form.AddSection(s.T("settings.sound.choose")).Add(SoundPicker.Build(form, model));
    }

    public void Opened() { }
}
