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
/// General (the Mac's <c>GeneralSettings</c>): open at login; the connected tools, each with its state and what to do
/// about it (its file and hooks open under "Manage…"); the shortcut; the taskbar's characters while there are two tools;
/// and with WSL the environments Claude Code's hooks are in: Windows and each distro (looked for when Settings opens) with
/// its own Install / Remove, or why it can't have Pinch's hooks.
/// </summary>
public sealed class GeneralTab : ISettingsTab, IDisposable
{
    /// <summary>What a tool's row remembers while Settings is open.</summary>
    sealed class Tool
    {
        /// <summary>Its hooks are in Windows' own file.</summary>
        public bool Installed;
        public bool Managing;
        public string? Message;
        /// <summary>The helper self-test line shows once Connect ran it from here.</summary>
        public bool SelfTestStarted;
    }

    readonly AppModel model;
    readonly Tool[] tools = [new(), new()];
    readonly System.Windows.Controls.StackPanel wslRows = new();
    string? wslMessage;
    bool loginEnabled;
    string? loginMessage;

    public string TitleKey => "settings.general";
    public string Glyph => "";
    public SettingsForm Form { get; }

    public GeneralTab(AppModel model, SettingsColors colors)
    {
        this.model = model;
        var s = model.Strings;
        var form = Form = new SettingsForm(colors);

        form.AddSection().Add(SettingsForm.Stack(
            form.Toggle(s.T("settings.login"), () => loginEnabled, SetLogin),
            form.Caption(() => loginMessage, () => colors.Secondary, selectable: true)));

        var connections = form.AddSection(s.T("settings.tools"));
        foreach (var agent in Enum.GetValues<Agent>()) connections.Add(ToolRow(form, agent));

        var environments = form.AddSection(s.T("settings.environments"), visible: () => model.WslAllowed && model.Wsl is { Count: > 0 });
        environments.Add(form.Row(s.T("settings.environments.windows"),
            Bound(form, () => tools[(int)Agent.Claude].Installed ? s.T("settings.environments.installed") : s.T("settings.hooks.missing"), colors)));
        environments.Add(wslRows, () => wslRows.Children.Count > 0);

        var shortcut = form.AddSection(s.T("settings.shortcut"));
        HotKeyChoice[] choices = [HotKeyChoice.ControlOptionSpace, HotKeyChoice.ControlOptionJ, HotKeyChoice.CommandShiftJ, HotKeyChoice.Off];
        shortcut.Add(SettingsForm.Stack(
            form.Picker(s.T("settings.shortcut.jump"), [.. choices.Select(c => (c, HotKeys.For(c)?.Label ?? s.T("settings.shortcut.off")))],
                () => model.Prefs.HotKey, choice => model.Preferences.Update(p => p.HotKey = choice)),
            form.Caption(() => model.HotKeyAvailable ? null : s.T("settings.shortcut.taken"), () => colors.Warning, warningSign: true)));

        var taskbar = form.AddSection(s.T("settings.menuBar.windows"), visible: () => model.Prefs.Agents.Count > 1);
        taskbar.Add(SettingsForm.Stack(
            form.Picker(s.T("settings.menuBar.layout.windows"),
                [(MenuBarLayout.SideBySide, s.T("settings.menuBar.layout.sideBySide")), (MenuBarLayout.Latest, s.T("settings.menuBar.layout.latest")),
                 (MenuBarLayout.ClaudeOnly, s.T("settings.menuBar.layout.claudeOnly")), (MenuBarLayout.CodexOnly, s.T("settings.menuBar.layout.codexOnly"))],
                () => model.Prefs.MenuBarLayout, layout => model.Preferences.Update(p => p.MenuBarLayout = layout)),
            form.Caption(() => model.Prefs.MenuBarLayout is MenuBarLayout.ClaudeOnly or MenuBarLayout.CodexOnly ? s.T("settings.menuBar.layout.only.caption") : null,
                () => colors.Secondary)));

        model.WslChanged += BuildWslRows;
        BuildWslRows();
    }

    public void Opened()
    {
        ReadInstalled();
        loginEnabled = model.LoginItem.IsEnabled;
        model.RefreshWsl();
    }

    public void Dispose() => model.WslChanged -= BuildWslRows;

    // MARK: a tool

    /// <summary>The tool's name and state with Connect or "Manage…", and under it what needs doing (the Mac's <c>ToolRow</c> and <c>ToolSheet</c>).</summary>
    System.Windows.Controls.StackPanel ToolRow(SettingsForm form, Agent agent)
    {
        var s = model.Strings;
        var colors = form.Colors;
        var tool = tools[(int)agent];
        var name = Strings.Name(agent);
        System.Windows.Controls.Button Named(string key, Action click, Func<bool>? enabled = null)
        {
            var button = form.Button(() => s.T(key), click, enabled);
            System.Windows.Automation.AutomationProperties.SetName(button, $"{name}: {s.T(key)}");
            return button;
        }

        var status = Bound(form, () => s.T(StatusKey(agent)), colors);
        status.VerticalAlignment = VerticalAlignment.Center;
        var connect = Visible(form, Named("codex.offer.connect", () => Connect(agent)), () => !Connected(agent) && !tool.Managing);
        var manage = Visible(form, Named("tool.manage", () => Manage(agent, true)), () => !tool.Managing && (Connected(agent) || model.Uses(agent)));
        connect.Margin = manage.Margin = new Thickness(8, 0, 0, 0);
        var right = new System.Windows.Controls.StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal, Children = { status, connect, manage } };

        var custom = () => (agent == Agent.Codex ? model.Prefs.CodexHome : model.Prefs.ClaudeSettingsPath) is not null;
        var details = SettingsForm.Stack(
            // The trust steps above already say it.
            form.Caption(() => model.Of(agent).Health == HookHealth.Untrusted ? null : HealthText(agent, DateTimeOffset.Now),
                () => model.Of(agent).Health == HookHealth.Ok ? colors.Secondary : colors.Warning),
            form.Caption(() => s.F("onboarding.step1.file", model.HooksPath(agent)), () => colors.Secondary, selectable: true),
            SettingsForm.Buttons(
                form.Button(() => s.T("settings.hooks.choose", agent), () => Choose(agent)),
                Visible(form, form.Button(() => s.T("settings.hooks.default", agent), () => UseDefault(agent)), custom)),
            SettingsForm.Buttons(
                form.Button(() => s.T(tool.Installed ? "tool.reconnect" : "codex.offer.connect"), () => Connect(agent)),
                form.Button(() => s.T("tool.disconnect"), () => Disconnect(agent), () => tool.Installed),
                form.Button(() => s.T("onboarding.done"), () => Manage(agent, false))));
        details.Margin = new Thickness(0, 8, 0, 0);

        var trust = agent == Agent.Codex ? TrustStepsView.Build(form, s) : new System.Windows.Controls.StackPanel();
        trust.Margin = new Thickness(0, 8, 0, 0);
        var problem = form.Caption(() => tool.Managing || !Connected(agent) || model.Of(agent).IsHealthy ? null : HealthText(agent, DateTimeOffset.Now), () => colors.Warning);
        return SettingsForm.Stack(form.Row(name, right),
            Visible(form, trust, () => agent == Agent.Codex && (tool.Installed || model.Uses(agent)) && model.Of(agent).Health == HookHealth.Untrusted),
            problem,
            Visible(form, details, () => tool.Managing),
            form.Caption(() => SelfTestText(agent), () => SelfTestBrush(agent)),
            form.Caption(() => tool.Message, () => colors.Secondary, selectable: true));
    }

    /// <summary>In Windows' own file, or (Claude Code) in a WSL distro's.</summary>
    bool Connected(Agent agent) => tools[(int)agent].Installed || (agent == Agent.Claude && model.HooksInWsl);

    string StatusKey(Agent agent) => !Connected(agent) ? "tool.notConnected" : model.Of(agent).Health switch
    {
        HookHealth.Ok => "tool.connected",
        HookHealth.Untrusted => "tool.oneStepLeft",
        _ => "tool.problem",
    };

    /// <summary>The Mac's HealthLine: the last signal, or an orange warning.</summary>
    string HealthText(Agent agent, DateTimeOffset now)
    {
        var s = model.Strings;
        var tool = model.Of(agent);
        if (MenuBuilder.HealthKey(tool.Health) is { } key) return "⚠ " + s.T(key, agent);
        return tool.LastEventAt is { } at ? s.F(Strings.Key("health.lastEvent", agent), MenuBuilder.Elapsed(at, now, s)) : s.T("health.noEventYet", agent);
    }

    string? SelfTestText(Agent agent) => !tools[(int)agent].SelfTestStarted ? null : HelperSelfTest.Text(model.Of(agent).SelfTest.State, model.Strings);
    System.Windows.Media.Brush SelfTestBrush(Agent agent) => Form.Colors.For(model.Of(agent).SelfTest.State);

    void Connect(Agent agent)
    {
        var tool = tools[(int)agent];
        tool.Message = model.InstallHooks(agent, out var installed);
        if (installed) tool.SelfTestStarted = true;
        RefreshHookState();
    }

    void Disconnect(Agent agent)
    {
        var tool = tools[(int)agent];
        tool.Message = model.RemoveHooks(agent);
        tool.SelfTestStarted = false;
        RefreshHookState();
        if (tool.Installed) return;   // a failure stays here to read
        tool.Managing = false;
        Form.Refresh();
    }

    void Manage(Agent agent, bool open)
    {
        var tool = tools[(int)agent];
        tool.Managing = open;
        if (!open) (tool.Message, tool.SelfTestStarted) = (null, false);
        Form.Refresh();
    }

    void Choose(Agent agent)
    {
        var owner = Window.GetWindow(Form.Root);
        if (agent == Agent.Codex)
        {
            if (PickCodexFolder(model, owner) is { } folder) model.UseCodexFolder(folder);
        }
        else if (PickSettingsFile(model, owner) is { } file) model.UseClaudeSettingsFile(file);
        RefreshHookState();
    }

    void UseDefault(Agent agent)
    {
        if (agent == Agent.Codex) model.UseCodexFolder(null);
        else model.UseClaudeSettingsFile(null);
        RefreshHookState();
    }

    void SetLogin(bool on)
    {
        // Like the Mac: a failure shows under the toggle, which shows the real state after.
        loginMessage = model.SetLaunchAtLogin(on);
        loginEnabled = model.LoginItem.IsEnabled;
        Form.Refresh();
    }

    void ReadInstalled()
    {
        foreach (var agent in Enum.GetValues<Agent>()) tools[(int)agent].Installed = model.HooksFor(agent).IsInstalled;
    }

    void RefreshHookState()
    {
        ReadInstalled();
        model.CheckHealth();
        Form.Refresh();
    }

    // MARK: WSL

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

    /// <summary>The "Codex folder…" dialog (Settings and the first-run window): the picked folder, or null.</summary>
    public static string? PickCodexFolder(AppModel model, Window? owner)
    {
        var dialog = new OpenFolderDialog { Title = model.Strings.T("settings.hooks.choose.message", Agent.Codex), ShowHiddenItems = true };
        if (Path.GetDirectoryName(model.CodexHooksPath) is { } current && Directory.Exists(current)) dialog.InitialDirectory = current;
        return dialog.ShowDialog(owner) == true ? dialog.FolderName : null;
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
