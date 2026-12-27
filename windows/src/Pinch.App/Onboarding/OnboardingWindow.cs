using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Pinch.App.Native;
using Pinch.App.Settings;
using Pinch.Core;

namespace Pinch.App.Onboarding;

/// <summary>
/// One place Pinch can install its hooks (and Claude Code's usage status line) in: a tool on Windows, or Claude Code in a WSL
/// distro (unavailable ones shown, with the reason, and not chosen).
/// </summary>
public sealed class InstallTarget(Agent agent, string name, Func<string> settingsPath, Func<(bool Installed, string? Message)> install)
{
    public Agent Agent { get; } = agent;
    public string Name { get; } = name;
    /// <summary>The button that picks another file or folder, and what it does (none for WSL).</summary>
    public Action? Choose { get; init; }
    /// <summary>The events its hooks listen to, on their own line (none for WSL: Claude Code's are the same).</summary>
    public IReadOnlyList<string>? Events { get; init; }
    /// <summary>What installing said (the backup, or the error), and whether it went in.</summary>
    public (bool Installed, string? Message)? Result { get; set; }
    /// <summary>The settings file it would change (shown as "File: …").</summary>
    public Func<string> SettingsPath { get; } = settingsPath;
    /// <summary>A line under the file, e.g. "Found CLAUDE_CONFIG_DIR, so I'll use: …".</summary>
    public Func<string?> Note { get; init; } = () => null;
    public bool Available { get; init; } = true;
    /// <summary>Why it can't be installed (shown instead of the file when not available).</summary>
    public string? Reason { get; init; }
    public bool Chosen { get; set; } = true;
    /// <summary>Installs the hooks there: whether they went in, and the line to show (the backup, or the error).</summary>
    public Func<(bool Installed, string? Message)> Install { get; } = install;
}

/// <summary>
/// The first run (Mac <c>OnboardingView</c>, inventory §2; Windows spec §5.6): 1 connect the tools with consent (which
/// ones, which file, a backup first; Claude Code's usage too, on by default), 2 pick a sound, 3 what to hold back while the screen is
/// shared, 4 wait for a real signal from each tool, a test alert and "Open at login", Done. Shown at every launch until
/// Done; Esc or the close box only hide it until the next launch (<c>OnboardingDone</c> stays false; the Mac's ⌘W).
/// One window, 540 wide, as tall as its step; Enter presses the step's main button.
/// </summary>
public sealed class OnboardingWindow : Window
{
    public const double ContentWidth = 540;
    const double Padding24 = 24;
    public static readonly TimeSpan SignalHintAfter = TimeSpan.FromSeconds(120);
    static OnboardingWindow? open;

    readonly AppModel model;
    readonly SettingsColors colors;
    readonly Border root;
    readonly ContentControl stepHost = new() { Focusable = false };
    readonly (SettingsForm Form, FrameworkElement View)[] steps;
    readonly List<InstallTarget> targets = [];
    readonly StackPanel targetRows = new();
    readonly List<Action> targetRefreshers = [];
    bool refreshingRows;
    readonly DispatcherTimer timer;
    readonly TextBlock title;

    int step = 1;
    bool installed;
    bool alsoUsage = true;
    bool openAtLogin = true;
    /// <summary>The tools that can be heard, as step 4 came up.</summary>
    IReadOnlyList<Agent> connected = [];
    string? usageMessage;
    DateTimeOffset waitingSince;

    /// <summary>Opens the first-run window on <paramref name="step"/> (1…4), or raises the open one on that step.</summary>
    public static OnboardingWindow Open(AppModel model, int step = 1)
    {
        if (open is null)
        {
            open = new OnboardingWindow(model);
            open.Closed += (_, _) => open = null;
        }
        open.Go(step, startClock: true);
        open.ShowAndRaise();
        return open;
    }

    /// <summary>The open window, if any.</summary>
    public static OnboardingWindow? Current => open;

#pragma warning disable WPF0001 // ThemeMode (Fluent controls in the Windows app theme) is marked experimental.
    public OnboardingWindow(AppModel model)
    {
        this.model = model;
        colors = SettingsColors.Current();
        ThemeMode = ThemeMode.System;
#pragma warning restore WPF0001
        Title = AppPaths.AppName;
        Background = colors.Window;
        Foreground = colors.Text;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.WidthAndHeight;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        ShowInTaskbar = true;
        UseLayoutRounding = true;

        // The tools found here, or both when neither is.
        var found = Enum.GetValues<Agent>().Where(model.ToolFound).ToList();
        foreach (var agent in Enum.GetValues<Agent>()) targets.Add(WindowsTarget(agent, chosen: found.Count == 0 || found.Contains(agent)));
        steps = [InstallStep(), SoundStep(), SharingStep(), TryItStep()];

        var page = new StackPanel();
        title = new TextBlock
        {
            FontSize = 20, FontWeight = FontWeights.SemiBold, Foreground = colors.Text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 14),
        };
        page.Children.Add(title);
        page.Children.Add(stepHost);
        root = new Border { Width = ContentWidth, Padding = new Thickness(Padding24), Background = colors.Window, Child = page };
        Content = new ScrollViewer
        {
            Content = root, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            MaxHeight = Math.Max(300, SystemParameters.WorkArea.Height - 60), Focusable = false, Background = colors.Window,
        };
        Show(1);

        // The signal line moves with the clock (the Mac's 1 s TimelineView); the self-test line with the model.
        timer = new DispatcherTimer(TimeSpan.FromSeconds(1), DispatcherPriority.Background, (_, _) => Refresh(), Dispatcher);
        timer.Start();
        model.StateChanged += Refresh;
        // The WSL distros are looked for now (seconds; their rows come in when they answer).
        model.WslChanged += OnWslChanged;
        if (model.Wsl is not null) OnWslChanged();
        model.RefreshWsl();
        Closed += (_, _) =>
        {
            timer.Stop();
            model.StateChanged -= Refresh;
            model.WslChanged -= OnWslChanged;
            if (!model.Prefs.OnboardingDone) Log.Write("onboarding closed before Done; it comes back at the next launch");
        };
        SizeChanged += (_, _) => KeepOnScreen();
        // Esc closes it like the close box (after a control that took its own Esc, e.g. an open drop-down; as Settings).
        KeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape || e.Handled) return;
            e.Handled = true;
            Close();
        };
    }

    public int Step => step;
    /// <summary>The window's content (header and the current step), for the self-test and the snapshots.</summary>
    public FrameworkElement View => root;

    /// <summary>Goes to <paramref name="target"/> (1…4). Arriving on step 4 from elsewhere starts the signal wait's clock.</summary>
    public void Go(int target, bool startClock = false)
    {
        if (target is < 1 or > 4) return;
        if (target == 4 && (step != 4 || startClock))
        {
            if (startClock || waitingSince == default) waitingSince = DateTimeOffset.Now;
            connected = [.. Enum.GetValues<Agent>().Where(a => model.HooksFor(a).IsInstalled || (a == Agent.Claude && model.HooksInWsl))];
        }
        Show(target);
    }

    void Show(int target)
    {
        step = target;
        stepHost.Content = steps[target - 1].View;
        Refresh();
    }

    void Refresh()
    {
        title.Text = model.Strings.T("onboarding.title", model.Prefs.Agents);
        steps[step - 1].Form.Refresh();
    }

    void ShowAndRaise()
    {
        Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
        Win32Focus.Bring(new WindowInteropHelper(this).Handle);
    }

    void KeepOnScreen()
    {
        if (!IsLoaded) return;
        var area = SystemParameters.WorkArea;
        if (Top + ActualHeight > area.Bottom) Top = Math.Max(area.Top, area.Bottom - ActualHeight);
    }

    // MARK: 1. hooks

    InstallTarget WindowsTarget(Agent agent, bool chosen)
    {
        // Mac detectClaudeConfig: a custom CLAUDE_CONFIG_DIR (Pinch's or the user environment) is named. Windows'
        // locator follows it by itself, so nothing is saved as the chosen file.
        string? ConfigDirNote()
        {
            if (agent == Agent.Codex) return null;
            var path = model.ClaudeSettingsPath;
            var standard = ClaudeConfig.SettingsPath(null, model.Home);
            var custom = model.Prefs.ClaudeSettingsPath is null && !model.UsesTestSettings
                && !string.Equals(Path.GetFullPath(path), Path.GetFullPath(standard), StringComparison.OrdinalIgnoreCase);
            return custom ? model.Strings.F("onboarding.configDir", path) : null;
        }
        return new InstallTarget(agent, Strings.Name(agent), () => model.HooksPath(agent), () =>
        {
            var message = model.InstallHooks(agent, out var done);
            return (done, message);
        })
        {
            Note = ConfigDirNote, Chosen = chosen, Choose = () => ChooseFile(agent),
            Events = agent == Agent.Codex ? HookInstaller.CodexEvents : HookInstaller.Events,
        };
    }

    IEnumerable<InstallTarget> Chosen => targets.Where(t => t.Chosen && t.Available);

    (SettingsForm, FrameworkElement) InstallStep()
    {
        var s = model.Strings;
        var form = new SettingsForm(colors);
        var panel = new StackPanel();
        panel.Children.Add(BodyText(form, () => s.T("onboarding.step1.body", model.Prefs.Agents)));

        // What to connect: a row per tool, and one per WSL distro (Claude Code there) once they have been looked for.
        panel.Children.Add(Spaced(targetRows, 8));
        BuildTargetRows(form);
        form.OnRefresh(() =>
        {
            foreach (var refresh in targetRefreshers) refresh();
        });
        panel.Children.Add(Spaced(form.Caption(() => model.WslChecking ? "⏳ " + s.T("settings.environments.wsl.checking") : null, () => colors.Secondary), 4));
        panel.Children.Add(Spaced(form.Caption(() => Chosen.Any() || installed ? null : s.T("onboarding.environments.none"),
            () => colors.Warning, warningSign: true), 6));
        panel.Children.Add(Spaced(form.Caption(() => usageMessage, () => colors.Error, selectable: true), 6));

        var usage = new CheckBox { Content = s.T("onboarding.usage"), Margin = new Thickness(0, 10, 0, 0) };
        usage.Checked += (_, _) => alsoUsage = true;
        usage.Unchecked += (_, _) => alsoUsage = false;
        form.OnRefresh(() =>
        {
            if (usage.IsChecked != alsoUsage) usage.IsChecked = alsoUsage;
            SettingsForm.Show(usage, !installed && Chosen.Any(t => t.Agent == Agent.Claude));
        });
        panel.Children.Add(usage);
        panel.Children.Add(Spaced(form.Caption(() => installed ? HelperSelfTest.Text(SelfTest, s) : null, () => colors.For(SelfTest)), 10));

        var skip = form.Button(() => s.T("onboarding.skip"), () => Go(2));
        var main = form.Button(() => s.T(installed ? "onboarding.next" : "codex.offer.connect"), () =>
        {
            if (installed) Go(2);
            else Install();
        }, () => installed || Chosen.Any());
        Primary(main);
        panel.Children.Add(ButtonRow([], [skip, main]));
        return (form, panel);
    }

    /// <summary>One helper serves both tools, so one check speaks for it.</summary>
    HelperSelfTestState SelfTest => model.Of(targets.Any(t => t.Agent == Agent.Claude && t.Result is { Installed: true }) ? Agent.Claude : Agent.Codex).SelfTest.State;

    /// <summary>The rows (checkbox; while chosen the file, another one, the events, what installing said; or the reason), rebuilt when the WSL distros come in.</summary>
    void BuildTargetRows(SettingsForm form)
    {
        var s = model.Strings;
        targetRows.Children.Clear();
        targetRefreshers.Clear();
        foreach (var target in targets)
        {
            var box = new CheckBox { Content = target.Name, Margin = new Thickness(0, 4, 0, 0), IsEnabled = target.Available };
            box.Checked += (_, _) => { if (!refreshingRows) { target.Chosen = true; form.Refresh(); } };
            box.Unchecked += (_, _) => { if (!refreshingRows) { target.Chosen = false; form.Refresh(); } };
            targetRows.Children.Add(box);
            var details = new StackPanel { Margin = new Thickness(28, 0, 0, 0) };
            var file = SettingsForm.SelectableText();
            file.FontFamily = new FontFamily("Cascadia Mono, Consolas");
            file.Foreground = colors.Text;
            if (target.Available) details.Children.Add(file);
            var note = Paragraph("", colors.Secondary, 12);
            details.Children.Add(note);
            Button? choose = null;
            if (target.Choose is { } pick)
            {
                choose = new Button { Content = s.T("settings.hooks.choose", target.Agent), Padding = new Thickness(10, 2, 10, 2), Margin = new Thickness(0, 4, 0, 2), FontSize = 12, HorizontalAlignment = HorizontalAlignment.Left };
                choose.Click += (_, _) => pick();
                details.Children.Add(choose);
            }
            if (target.Events is { } events) details.Children.Add(Paragraph(s.F("onboarding.step1.events", string.Join(", ", events)), colors.Secondary, 12));
            var result = SettingsForm.SelectableText();
            details.Children.Add(Spaced(result, 2));
            if (!target.Available && target.Reason is { } reason) details.Children.Add(Paragraph("⚠ " + reason, colors.Warning, 12));
            targetRows.Children.Add(details);
            targetRefreshers.Add(() =>
            {
                refreshingRows = true;
                try
                {
                    var on = target.Chosen && target.Available;
                    if (box.IsChecked != on) box.IsChecked = on;
                    var enabled = target.Available && !installed;
                    if (box.IsEnabled != enabled) box.IsEnabled = enabled;
                }
                finally { refreshingRows = false; }
                var text = s.F("onboarding.step1.file", target.SettingsPath());
                if (file.Text != text) file.Text = text;
                var line = target.Note();
                if (note.Text != (line ?? "")) note.Text = line ?? "";
                SettingsForm.Show(note, line is not null);
                if (choose is not null && choose.IsEnabled == installed) choose.IsEnabled = !installed;
                var said = target.Result?.Message;
                if (result.Text != (said ?? "")) result.Text = said ?? "";
                result.Foreground = target.Result is { Installed: false } ? colors.Error : colors.Secondary;
                SettingsForm.Show(result, said is not null);
                SettingsForm.Show(details, target.Chosen || !target.Available);
            });
        }
    }

    /// <summary>
    /// The WSL distros came in (or changed): a row each, under Claude Code's. An installable one is chosen unless the user
    /// unticked it already; one that can't run the hooks shows why and can't be chosen.
    /// </summary>
    void OnWslChanged()
    {
        var s = model.Strings;
        var before = targets.Skip(1).SkipLast(1).ToDictionary(t => t.Name);
        targets.RemoveRange(1, before.Count);
        var at = 1;
        foreach (var e in model.Wsl ?? [])
        {
            var name = $"{Strings.Name(Agent.Claude)} · {s.F("settings.environments.wsl", e.Distro)}";
            var distro = e;
            targets.Insert(at++, new InstallTarget(Agent.Claude, name, () => distro.SettingsUncPath, () =>
            {
                var current = model.Wsl?.FirstOrDefault(x => x.Distro == distro.Distro) ?? distro;
                var message = model.InstallWsl(current, alsoUsage, out var done);
                return (done, message);
            })
            {
                Available = e.Installable,
                Reason = e.ReasonKey is { } key ? s.T(key) : null,
                Chosen = e.Installable && (before.GetValueOrDefault(name)?.Chosen ?? true),
                Result = before.GetValueOrDefault(name)?.Result,
            });
        }
        BuildTargetRows(steps[0].Form);
        Refresh();
    }

    void Install()
    {
        var chosen = Chosen.ToList();
        model.Preferences.Update(p => p.Agents = [.. chosen.Select(t => t.Agent).Distinct().Order()]);
        // Every one, even after a failure: each says what went wrong under its own name.
        var results = new Dictionary<string, (bool Installed, string? Message)>();
        foreach (var target in chosen)
        {
            results[target.Name] = target.Install();
            // Installing in a distro reads it again, which makes new rows.
            foreach (var t in targets) t.Result = results.TryGetValue(t.Name, out var said) ? said : null;
        }
        installed = results.Values.All(r => r.Installed);
        // Windows' status line goes in with Windows' hooks (each WSL distro got its own with its hooks).
        if (alsoUsage && results.TryGetValue(Strings.Name(Agent.Claude), out var windows) && windows.Installed) usageMessage = model.TurnOnUsage();
        Log.Write($"onboarding install: {string.Join(", ", results.Select(r => $"{r.Key} {(r.Value.Installed ? "in" : "failed")}"))}; usage {(alsoUsage ? (usageMessage is null ? "asked" : "failed") : "not asked")}");
        model.CheckHealth();
        Refresh();
    }

    void ChooseFile(Agent agent)
    {
        if (agent == Agent.Codex)
        {
            if (GeneralTab.PickCodexFolder(model, this) is { } folder) model.UseCodexFolder(folder);
        }
        else if (GeneralTab.PickSettingsFile(model, this) is { } file) model.UseClaudeSettingsFile(file);
        Refresh();
    }

    // MARK: 2. sound

    (SettingsForm, FrameworkElement) SoundStep()
    {
        var s = model.Strings;
        var form = new SettingsForm(colors);
        var panel = new StackPanel();
        panel.Children.Add(Heading(s.T("onboarding.step2.title")));
        panel.Children.Add(Spaced(Paragraph(s.T("onboarding.step2.body"), colors.Secondary), 4));
        panel.Children.Add(Spaced(SoundPicker.Build(form, model), 8));
        var next = form.Button(() => s.T("onboarding.next"), () => Go(3));
        Primary(next);
        panel.Children.Add(ButtonRow([], [next]));
        return (form, panel);
    }

    // MARK: 3. screen sharing

    (SettingsForm, FrameworkElement) SharingStep()
    {
        var s = model.Strings;
        var form = new SettingsForm(colors);
        var panel = new StackPanel();
        panel.Children.Add(Heading(s.T("sharing.title")));
        panel.Children.Add(Spaced(Paragraph(s.T("sharing.body"), colors.Secondary), 4));
        panel.Children.Add(Spaced(form.Radios(s.T("settings.sharing.mode"),
            [(SharingQuietMode.Both, s.T("sharing.mode.both")), (SharingQuietMode.MuteSound, s.T("sharing.mode.muteSound")),
             (SharingQuietMode.NoJump, s.T("sharing.mode.noJump"))],
            () => model.Prefs.SharingQuietMode, mode => model.Preferences.Update(p => p.SharingQuietMode = mode)), 10));
        // What Windows can tell (Windows spec §5.4): a meeting app's sharing alone isn't seen.
        panel.Children.Add(Spaced(Paragraph(s.T("settings.sharing.windowsNote"), colors.Secondary, 12), 10));
        var next = form.Button(() => s.T("onboarding.next"), () => Go(4, startClock: true));
        Primary(next);
        panel.Children.Add(ButtonRow([], [next]));
        return (form, panel);
    }

    // MARK: 4. a real signal

    (SettingsForm, FrameworkElement) TryItStep()
    {
        var s = model.Strings;
        var form = new SettingsForm(colors);
        var panel = new StackPanel();
        panel.Children.Add(Heading(s.T("onboarding.step3.title")));
        foreach (var agent in Enum.GetValues<Agent>())
        {
            var part = new StackPanel { Margin = new Thickness(0, 6, 0, 0) };
            if (agent == Agent.Codex)
            {
                var trust = Spaced(TrustStepsView.Build(form, s), 6);
                form.OnRefresh(() => SettingsForm.Show(trust, model.Of(agent).LastInteractiveEventAt is null));
                part.Children.Add(trust);
            }
            part.Children.Add(Spaced(Paragraph(s.T("onboarding.signal.ask", agent), colors.Text), 6));
            part.Children.Add(Spaced(form.Caption(() => SignalText(agent, DateTimeOffset.Now), () => SignalBrush(agent, DateTimeOffset.Now)), 8));
            form.OnRefresh(() => SettingsForm.Show(part, connected.Contains(agent)));
            panel.Children.Add(part);
        }
        panel.Children.Add(Spaced(form.Caption(() => connected.Count > 0 ? null : s.T("onboarding.notConnected", model.Prefs.Agents), () => colors.Warning, warningSign: true), 8));
        panel.Children.Add(new Separator { Margin = new Thickness(0, 12, 0, 12), Background = colors.Separator });
        panel.Children.Add(Paragraph(s.T("onboarding.step3.body.windows"), colors.Secondary, 13));
        if (IsWindows11) panel.Children.Add(Spaced(Paragraph(s.T("onboarding.trayHint.windows"), colors.Secondary, 13), 6));

        var login = new CheckBox { Content = s.T("settings.login"), Margin = new Thickness(0, 12, 0, 0) };
        login.Checked += (_, _) => openAtLogin = true;
        login.Unchecked += (_, _) => openAtLogin = false;
        form.OnRefresh(() =>
        {
            if (login.IsChecked != openAtLogin) login.IsChecked = openAtLogin;
        });
        panel.Children.Add(login);

        var test = form.Button(() => s.T("onboarding.test"), () => model.InjectTestAlert(s.T("onboarding.testSession")));
        var done = form.Button(() => s.T("onboarding.done"), Done);
        Primary(done);
        panel.Children.Add(ButtonRow([test], [done]));
        return (form, panel);
    }

    bool Heard(Agent agent) => model.Of(agent).LastInteractiveEventAt is { } last && last >= waitingSince;

    string SignalText(Agent agent, DateTimeOffset now)
    {
        var s = model.Strings;
        if (Heard(agent)) return "✓ " + s.T("onboarding.signal.received", agent);
        return now - waitingSince < SignalHintAfter ? "⏳ " + s.T("onboarding.signal.waiting", agent) : "⚠ " + s.T("onboarding.signal.hint", agent);
    }

    Brush SignalBrush(Agent agent, DateTimeOffset now) =>
        Heard(agent) ? colors.Success : now - waitingSince < SignalHintAfter ? colors.Secondary : colors.Warning;

    /// <summary>Windows 11 (build 22000 and later), where the tray hides new icons behind the overflow.</summary>
    public static bool IsWindows11 => Environment.OSVersion.Version.Build >= 22000;

    void Done()
    {
        // Applied only if it differs (Mac). A development copy's login item is the "Pinch (dev)" value (LoginItem.For).
        if (openAtLogin != model.LoginItem.IsEnabled && model.SetLaunchAtLogin(openAtLogin) is { } error) Log.Write("onboarding: " + error);
        model.Preferences.Update(p => p.OnboardingDone = true);
        Log.Write($"onboarding done (open at login {openAtLogin}, {model.LoginItem.ValueName})");
        model.CheckHealth();
        Close();
    }

    // MARK: parts

    TextBlock Heading(string text) => new() { Text = text, FontWeight = FontWeights.SemiBold, FontSize = 15, Foreground = colors.Text, TextWrapping = TextWrapping.Wrap };

    /// <summary>A paragraph whose words follow the tools in use.</summary>
    TextBlock BodyText(SettingsForm form, Func<string> text)
    {
        var block = Paragraph("", colors.Text);
        form.OnRefresh(() =>
        {
            var words = text();
            if (block.Text != words) block.Text = words;
        });
        return block;
    }

    static TextBlock Paragraph(string text, Brush brush, double size = 14) =>
        new() { Text = text, Foreground = brush, TextWrapping = TextWrapping.Wrap, FontSize = size };

    static T Spaced<T>(T element, double top) where T : FrameworkElement
    {
        element.Margin = new Thickness(element.Margin.Left, top, element.Margin.Right, element.Margin.Bottom);
        return element;
    }

    /// <summary>The step's main button: Enter presses it, and it has the accent colour (Fluent's accent style).</summary>
    static void Primary(Button button)
    {
        button.IsDefault = true;
        button.SetResourceReference(StyleProperty, "AccentButtonStyle");
    }

    /// <summary>Buttons on the left, and the step's own (the last is the default) on the right.</summary>
    static Grid ButtonRow(IReadOnlyList<Button> left, IReadOnlyList<Button> right)
    {
        var grid = new Grid { Margin = new Thickness(0, 18, 0, 0) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var start = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var button in left) start.Children.Add(button);
        var end = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var button in right) end.Children.Add(button);
        if (right.Count > 0) right[^1].Margin = new Thickness(0);
        Grid.SetColumn(end, 1);
        grid.Children.Add(start);
        grid.Children.Add(end);
        return grid;
    }

    /// <summary>
    /// Dev aid (<c>PINCH_SNAPSHOT</c>): each step rendered to <c>onboarding-&lt;n&gt;.png</c> (Pinch's own pixels only),
    /// then back to the step it was on (the signal wait's clock keeps running).
    /// </summary>
    public void SnapshotSteps(string folder)
    {
        Directory.CreateDirectory(folder);
        var back = step;
        var next = 1;
        var shot = new DispatcherTimer(DispatcherPriority.Background, Dispatcher) { Interval = TimeSpan.FromMilliseconds(600) };
        shot.Tick += (_, _) =>
        {
            if (next > 1) Snapshots.Save(root, Path.Combine(folder, $"onboarding-{next - 1}.png"));
            if (next > 4)
            {
                shot.Stop();
                Go(back);
                return;
            }
            Go(next++);
        };
        shot.Start();
    }
}
