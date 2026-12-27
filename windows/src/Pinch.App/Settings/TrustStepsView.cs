using System.Windows;
using System.Windows.Controls;
using Pinch.Core;

namespace Pinch.App.Settings;

/// <summary>The step only the person can do, trusting Pinch's hooks in Codex, with a button that copies the command (Settings and the first run).</summary>
public static class TrustStepsView
{
    public static StackPanel Build(SettingsForm form, Strings s)
    {
        var copied = false;
        Button? copy = null;
        copy = form.Button(() => s.T(copied ? "codex.trust.copied" : "codex.trust.copy"), () =>
        {
            copied = CodexTrustSteps.Copy();
            form.Refresh();
        });
        return SettingsForm.Stack(
            form.Caption(() => s.T("codex.trust.title"), () => form.Colors.Warning, warningSign: true),
            new TextBlock { Text = CodexTrustSteps.Text(s), Foreground = form.Colors.Text, TextWrapping = TextWrapping.Wrap, LineHeight = 21 },
            SettingsForm.Buttons(copy));
    }
}
