using System.Reflection;
using System.Windows.Controls;

namespace Pinch.App.Settings;

/// <summary>
/// About (inventory §1.5, §9): the version, the About sentence, the coffee link, and Advanced (a test alert, the
/// character folder, "Uninstall Pinch…"). Updates come with Plan 5's updater and stay hidden until then.
/// </summary>
public sealed class AboutTab : ISettingsTab
{
    /// <summary>The same sentence as the exe's metadata and the Mac's Info.plist (never "Unofficial").</summary>
    public const string AboutSentence = "© 2026 Jinho Kim. MIT License. Not affiliated with Anthropic.";

    public string TitleKey => "settings.about";
    public string Glyph => "";
    public SettingsForm Form { get; }

    /// <summary>Config/app.env's VERSION, embedded at build (Pinch.App.csproj).</summary>
    public static string Version =>
        typeof(AboutTab).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "?";

    public AboutTab(AppModel model, SettingsColors colors)
    {
        var s = model.Strings;
        var form = Form = new SettingsForm(colors);
        var main = form.AddSection();
        main.Add(SettingsForm.Stack(
            new TextBlock { Text = s.F("settings.version", Version), Foreground = colors.Secondary },
            new TextBlock { Text = AboutSentence, Foreground = colors.Secondary, FontSize = 12, TextWrapping = System.Windows.TextWrapping.Wrap }));
        main.Add(SettingsForm.Buttons(form.Button(() => s.T("settings.support"), model.OpenSupportPage)));

        var advanced = form.AddSection(s.T("settings.advanced"));
        advanced.Add(SettingsForm.Buttons(form.Button(() => s.T("settings.test"), () => model.InjectTestAlert(s.T("onboarding.testSession")))));
        advanced.Add(SettingsForm.Buttons(form.Button(() => s.T("settings.skin"), model.OpenSkinFolder)));
        advanced.Add(SettingsForm.Buttons(form.Button(() => s.T("settings.uninstall"), model.ConfirmUninstall)));
    }

    public void Opened() { }
}
