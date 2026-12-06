using System.IO;
using System.Windows;
using Microsoft.Win32;
using Pinch.App.Menu;
using Pinch.Core;

namespace Pinch.App.Settings;

/// <summary>One of the Settings window's tabs.</summary>
public interface ISettingsTab
{
    /// <summary>Localizable key of the tab's title (also the window's title while it is selected).</summary>
    string TitleKey { get; }
    /// <summary>Segoe Fluent Icons glyph (the Mac's SF Symbol).</summary>
    string Glyph { get; }
    SettingsForm Form { get; }
    /// <summary>Re-reads what lives in files (hooks installed, the login item, the status line) when Settings opens.</summary>
    void Opened();
}

/// <summary>
/// General (inventory §1.1): open at login, the shortcut, Claude Code's hooks (where, health, settings file, install /
/// remove with the helper self-test, the result line), and the environments Pinch is installed in: Windows, and each WSL
/// distro (looked for when Settings opens) with its own Install / Remove, or why it can't have Pinch's hooks.
/// </summary>
public sealed class GeneralTab : ISettingsTab, IDisposable
{
    readonly AppModel model;
    readonly System.Windows.Controls.StackPanel wslRows = new();
    string? wslMessage;
    bool hooksInstalled;
    bool loginEnabled;
    string? hookMessage;
    /// <summary>The helper self-test line shows once Install ran it from here.</summary>
    bool selfTestStarted;

    public string TitleKey => "settings.general";
    public string Glyph => "";
    public SettingsForm Form { get; }

    public GeneralTab(AppModel model, SettingsColors colors)
    {
        this.model = model;
        var s = model.Strings;
        var form = Form = new SettingsForm(colors);

        form.AddSection().Add(form.Toggle(s.T("settings.login"), () => loginEnabled, SetLogin));

        var shortcut = form.AddSection(s.T("settings.shortcut"));
        HotKeyChoice[] choices = [HotKeyChoice.ControlOptionSpace, HotKeyChoice.ControlOptionJ, HotKeyChoice.CommandShiftJ, HotKeyChoice.Off];
        shortcut.Add(SettingsForm.Stack(
            form.Picker(s.T("settings.shortcut.jump"), [.. choices.Select(c => (c, HotKeys.For(c)?.Label ?? s.T("settings.shortcut.off")))],
                () => model.Prefs.HotKey, choice => model.Preferences.Update(p => p.HotKey = choice)),
            form.Caption(() => model.HotKeyAvailable ? null : s.T("settings.shortcut.taken"), () => colors.Warning, warningSign: true)));

        var hooks = form.AddSection(s.T("settings.hooks"));
        hooks.Add(SettingsForm.Stack(
            form.Caption(() => hooksInstalled ? s.F("settings.hooks.installed", model.ClaudeSettingsPath) : s.T("settings.hooks.missing"),
                () => colors.Secondary, selectable: true),
            form.Caption(() => HealthText(DateTimeOffset.Now), () => model.Health == HookHealth.Ok ? colors.Secondary : colors.Warning)));
        hooks.Add(SettingsForm.Buttons(
            form.Button(() => s.T("settings.hooks.choose"), ChooseSettingsFile),
            Visible(form, form.Button(() => s.T("settings.hooks.default"), UseDefaultSettingsFile), () => model.Prefs.ClaudeSettingsPath is not null)));
        hooks.Add(SettingsForm.Stack(
            SettingsForm.Buttons(
                form.Button(() => s.T(hooksInstalled ? "settings.hooks.install" : "onboarding.install"), Install),
                form.Button(() => s.T("settings.hooks.remove"), Remove, () => hooksInstalled)),
            form.Caption(SelfTestText, SelfTestBrush),
            form.Caption(() => hookMessage, () => colors.Secondary, selectable: true)));

        var environments = form.AddSection(s.T("settings.environments"));
        environments.Add(form.Row(s.T("settings.environments.windows"),
            Bound(form, () => hooksInstalled ? s.T("settings.environments.installed") : s.T("settings.hooks.missing"), colors)));
        environments.Add(wslRows, () => model.WslAllowed && wslRows.Children.Count > 0);
        model.WslChanged += BuildWslRows;
        BuildWslRows();
    }

    public void Opened()
    {
        hooksInstalled = model.Hooks.IsInstalled;
        loginEnabled = model.LoginItem.IsEnabled;
        model.RefreshWsl();
    }

    public void Dispose() => model.WslChanged -= BuildWslRows;

    /// <summary>
    /// A row per distro: installed or not, and Install (with the usage status line when it is on for Windows) or Remove;
    /// a distro that can't run the hooks shows why instead of a button. Rebuilt whenever the WSL state changes.
    /// </summary>
    void BuildWslRows()
    {
        var s = model.Strings;
        var colors = Form.Colors;
        wslRows.Children.Clear();
        System.Windows.Controls.TextBlock Line(string text, System.Windows.Media.Brush brush) => new()
        {
            Text = text, Foreground = brush, FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0),
        };
        System.Windows.Controls.Button Act(string label, Action click)
        {
            var button = new System.Windows.Controls.Button { Content = label, Margin = new Thickness(10, 0, 0, 0), Padding = new Thickness(10, 2, 10, 2) };
            button.Click += (_, _) =>
            {
                click();
                BuildWslRows();
                RefreshHookState();
            };
            return button;
        }
        foreach (var e in model.Wsl ?? [])
        {
            var right = new System.Windows.Controls.StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal };
            right.Children.Add(new System.Windows.Controls.TextBlock
            {
                Text = e.HooksInstalled ? s.T("settings.environments.installed") : s.T("settings.hooks.missing"),
                Foreground = colors.Secondary, VerticalAlignment = VerticalAlignment.Center,
            });
            if (e.HooksInstalled || e.StatusLineInstalled) right.Children.Add(Act(s.T("settings.hooks.remove"), () => wslMessage = model.RemoveWsl(e)));
            else if (e.Installable) right.Children.Add(Act(s.T("onboarding.install"), () => wslMessage = model.InstallWsl(e, model.UsageInstalled, out _)));
            var row = Form.Row(s.F("settings.environments.wsl", e.Distro), right);
            row.Margin = new Thickness(0, wslRows.Children.Count == 0 ? 0 : 8, 0, 0);
            wslRows.Children.Add(row);
            if (e.ReasonKey is { } reason && !e.HooksInstalled) wslRows.Children.Add(Line("⚠ " + s.T(reason), colors.Warning));
        }
        if (model.WslChecking) wslRows.Children.Add(Line("⏳ " + s.T("settings.environments.wsl.checking"), colors.Secondary));
        if (wslMessage is not null)
        {
            var message = SettingsForm.SelectableText();
            message.Text = wslMessage;
            message.Foreground = colors.Secondary;
            message.FontSize = 12;
            message.Margin = new Thickness(0, 6, 0, 0);
            wslRows.Children.Add(message);
        }
        Form.Refresh();
    }

    /// <summary>The Mac's HealthLine: the last signal, or an orange warning.</summary>
    string HealthText(DateTimeOffset now)
    {
        var s = model.Strings;
        return model.Health switch
        {
            HookHealth.NotInstalled => "⚠ " + s.T("health.notInstalled"),
            HookHealth.Disabled => "⚠ " + s.T("health.disabled"),
            HookHealth.Unreadable => "⚠ " + s.T("health.unreadable"),
            _ => model.LastEventAt is { } at ? s.F("health.lastEvent", MenuBuilder.Elapsed(at, now, s)) : s.T("health.noEventYet"),
        };
    }

    string? SelfTestText() => !selfTestStarted ? null : model.HelperSelfTest.State switch
    {
        HelperSelfTestState.Running => "⏳ " + model.Strings.T("onboarding.selfTest.running"),
        HelperSelfTestState.Passed => "✓ " + model.Strings.T("onboarding.selfTest.passed"),
        HelperSelfTestState.Failed => "⚠ " + model.Strings.T("onboarding.selfTest.failed"),
        _ => null,
    };

    System.Windows.Media.Brush SelfTestBrush() => model.HelperSelfTest.State switch
    {
        HelperSelfTestState.Passed => Form.Colors.Success,
        HelperSelfTestState.Failed => Form.Colors.Warning,
        _ => Form.Colors.Secondary,
    };

    void SetLogin(bool on)
    {
        // Like the Mac: a failure shows in the hooks' result line; the toggle shows the real state after.
        if (model.SetLaunchAtLogin(on) is { } error) hookMessage = error;
        loginEnabled = model.LoginItem.IsEnabled;
        Form.Refresh();
    }

    void Install()
    {
        hookMessage = model.InstallHooks(out var installed);
        if (installed) selfTestStarted = true;
        RefreshHookState();
    }

    void Remove()
    {
        hookMessage = model.RemoveHooks();
        RefreshHookState();
    }

    void RefreshHookState()
    {
        hooksInstalled = model.Hooks.IsInstalled;
        model.CheckHealth();
        Form.Refresh();
    }

    /// <summary>"Settings file…": a settings file, or a folder (its settings.json is used). Hidden files show.</summary>
    void ChooseSettingsFile()
    {
        if (PickSettingsFile(model, Window.GetWindow(Form.Root)) is not { } file) return;
        model.UseClaudeSettingsFile(file);
        RefreshHookState();
    }

    /// <summary>The "Settings file…" dialog (Settings and the first-run window): the picked file, or null.</summary>
    public static string? PickSettingsFile(AppModel model, Window? owner)
    {
        var current = Path.GetDirectoryName(model.ClaudeSettingsPath);
        var dialog = new OpenFileDialog
        {
            Title = model.Strings.T("settings.hooks.choose.message"), ShowHiddenItems = true, CheckFileExists = false, CheckPathExists = true,
            FileName = "settings.json", Filter = "settings.json|*.json|*.*|*.*", ValidateNames = false,
        };
        if (current is not null && Directory.Exists(current)) dialog.InitialDirectory = current;
        if (dialog.ShowDialog(owner) != true) return null;
        var picked = dialog.FileName;
        return Directory.Exists(picked) ? Path.Combine(picked, "settings.json") : picked;
    }

    void UseDefaultSettingsFile()
    {
        model.UseClaudeSettingsFile(null);
        RefreshHookState();
    }

    static T Visible<T>(SettingsForm form, T element, Func<bool> visible) where T : UIElement
    {
        form.OnRefresh(() => SettingsForm.Show(element, visible()));
        return element;
    }

    static FrameworkElement Bound(SettingsForm form, Func<string> text, SettingsColors colors)
    {
        var block = new System.Windows.Controls.TextBlock { Foreground = colors.Secondary };
        form.OnRefresh(() =>
        {
            var value = text();
            if (block.Text != value) block.Text = value;
        });
        return block;
    }
}
