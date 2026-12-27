using System.Diagnostics;
using System.IO;
using Pinch.Core;

namespace Pinch.App.Navigation;

/// <summary>
/// Takes the user to a session's window when they click it (the Mac's <c>SessionNavigator.reveal</c>; Windows spec
/// §5.3): its Windows Terminal tab when exactly one tab can be told apart, else the terminal window; the VS Code
/// window for its folder; its chat in the Claude desktop app; the terminal hosting a WSL session; the console window of a plain console; the nearest
/// ancestor app's window. Runs off the UI thread (UI Automation can be slow) one reveal at a time; every step is
/// logged. Bringing another app's window forward is allowed because the click or the shortcut was the last input.
/// </summary>
public sealed class SessionNavigator
{
    readonly object gate = new();

    public Task Reveal(Session session, IReadOnlyList<string> sessionNames)
    {
        var target = NavigationTarget.Resolve(session.Origin, session.Cwd);
        var id = session.Id;
        Log.Write($"reveal {id}: target {Describe(target)}, names {string.Join(", ", sessionNames.Select(n => $"\"{n}\""))}");
        return Task.Run(() =>
        {
            lock (gate)
            {
                var watch = Stopwatch.StartNew();
                string result;
                try { result = Go(target, id, session.Agent, session.Origin.ClaudePid, sessionNames); }
                catch (Exception e) { result = "failed: " + e.GetType().Name + ": " + e.Message; }
                Log.Write($"reveal {id}: {result} ({watch.Elapsed.TotalMilliseconds:0} ms)");
            }
        });
    }

    static string Go(NavigationTarget target, string sessionId, Agent agent, int? claudePid, IReadOnlyList<string> sessionNames) => target switch
    {
        NavigationTarget.WindowsTerminal => RevealTerminalTab(agent, sessionNames),
        NavigationTarget.Wsl { WtSession: not null } => RevealTerminalTab(agent, sessionNames),
        NavigationTarget.Wsl w => RevealWslConsole(w.Distro),
        NavigationTarget.VsCode v => RevealVsCode(v.Folder, claudePid),
        NavigationTarget.Desktop => RevealClaudeDesktop(sessionId, sessionNames),
        NavigationTarget.Console c => ProcessWindows.ConsoleWindowFor(c.ClaudePid) is { } console
            ? Raised(console, "console window")
            : ProcessWindows.AppWindowFor(c.ClaudePid) is { } host ? Raised(host, "no console window; ancestor window") : "no console or ancestor window",
        NavigationTarget.App a => ProcessWindows.AppWindowFor(a.ClaudePid) is { } app ? Raised(app, "ancestor window") : "no ancestor window",
        _ => "nothing to reveal",
    };

    /// <summary>The session's tab when exactly one Claude Code tab fits (<see cref="TerminalTabs.Pick"/>: its title is the name, or it is the only one), else the front Windows Terminal window. A Codex tab only by its exact title: an idle one doesn't say it is Codex's.</summary>
    static string RevealTerminalTab(Agent agent, IReadOnlyList<string> sessionNames)
    {
        var windows = WindowsTerminalTabs.Read();
        if (windows.Count == 0) return "no Windows Terminal window";
        var claudeTabs = ClaudeTabs(windows.SelectMany(w => w.Tabs));
        var picked = agent == Agent.Codex ? TerminalTabs.PickByName(windows.SelectMany(w => w.Tabs).ToList(), sessionNames) : TerminalTabs.Pick(claudeTabs, sessionNames);
        if (picked is null)
        {
            var front = windows[0];
            return $"{windows.Count} window(s), {claudeTabs.Count} Claude Code tab(s), none certain; "
                + (ProcessWindows.Bring(front.Handle) ? "raised" : "could not raise") + " the front Windows Terminal window";
        }
        var window = windows[picked.Window];
        var selected = WindowsTerminalTabs.Select(window.Elements[picked.Index]);
        var raised = ProcessWindows.Bring(window.Handle);
        return $"picked tab {picked.Index} \"{picked.Title}\" of window {picked.Window} ({claudeTabs.Count} Claude Code tab(s)); "
            + $"selected {selected.ToString().ToLowerInvariant()}, raised {raised.ToString().ToLowerInvariant()}";
    }

    /// <summary>
    /// Only Claude Code's own tab titles are matched: a plain tab whose title happens to hold the folder name (a
    /// shell showing its path) must never be taken for the session.
    /// </summary>
    public static List<TabInfo> ClaudeTabs(IEnumerable<TabInfo> tabs) => tabs.Where(t => TerminalTabs.IsClaudeTitle(t.Title)).ToList();

    /// <summary>A WSL session outside Windows Terminal: a console window of wsl.exe, or one titled with the distro.</summary>
    static string RevealWslConsole(string distro)
    {
        var table = ProcessWindows.Snapshot();
        var window = ProcessWindows.TopLevelWindows().FirstOrDefault(w => w.ClassName == ProcessWindows.ConsoleClass
            && (string.Equals(ProcessWindows.ProcessName(w.ProcessId, table), "wsl.exe", StringComparison.OrdinalIgnoreCase)
                || w.Title.Contains(distro, StringComparison.OrdinalIgnoreCase)));
        return window is null ? "no WSL console window" : Raised(window, "WSL console window");
    }

    /// <summary>
    /// The session's chat in the Claude desktop app. A window that shows it already is raised; else the front one is
    /// raised at once and a link opens the chat, which takes the app a moment. The link also starts the app or shows its
    /// window when there is none (quit, or closed to the notification area).
    /// </summary>
    static string RevealClaudeDesktop(string sessionId, IReadOnlyList<string> sessionNames)
    {
        var windows = ProcessWindows.ClaudeDesktopWindows();
        if (windows.FirstOrDefault(w => DesktopChats.Shows(w.Title, sessionNames, appNamesChats: true)) is { } shown)
            return Raised(shown, "Claude desktop window, with the chat on screen,");
        var raised = windows.FirstOrDefault() is { } front ? Raised(front, "Claude desktop window") : null;
        if (OpenDesktopChat(sessionId)) return $"{raised ?? "no Claude desktop window"}; opened the chat by its link";
        return raised ?? StartClaudeDesktop();
    }

    /// <summary>False when the id isn't one, or no app takes <c>claude:</c> links (Windows would then ask the person for one).</summary>
    static bool OpenDesktopChat(string sessionId)
    {
        if (DesktopChats.Link(sessionId) is not { } link) return false;
        try
        {
            using (var scheme = Microsoft.Win32.Registry.ClassesRoot.OpenSubKey("claude"))
                if (scheme?.GetValue("URL Protocol") is null) return false;
            Process.Start(new ProcessStartInfo(link) { UseShellExecute = true })?.Dispose();
            return true;
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or IOException
            or UnauthorizedAccessException or System.Security.SecurityException)
        {
            Log.Write("could not open the chat's link: " + e.Message);
            return false;
        }
    }

    static string StartClaudeDesktop()
    {
        const string family = "Claude_pzs8sxrjxfjjc";
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var installed = Path.Combine(local, "AnthropicClaude", "claude.exe");   // the older installer, not a Store-style package
        var start = Directory.Exists(Path.Combine(local, "Packages", family))
            ? new ProcessStartInfo("explorer.exe", $@"shell:AppsFolder\{family}!Claude") { UseShellExecute = false }
            : File.Exists(installed) ? new ProcessStartInfo(installed) { UseShellExecute = false } : null;
        if (start is null) return "no Claude desktop window, and the app wasn't found";
        try { Process.Start(start)?.Dispose(); }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { return "could not start the Claude desktop app: " + e.Message; }
        return "no Claude desktop window; started the app";
    }

    /// <summary>
    /// The VS Code window the session runs in (<see cref="ProcessWindows.VsCodeWindowFor"/>), else one whose title holds
    /// the folder's name; else opens the folder with VS Code when <c>code</c> is on PATH.
    /// </summary>
    static string RevealVsCode(string folder, int? claudePid)
    {
        var name = FolderName(folder);
        if (name.Length == 0) return "VS Code: no folder";
        var (code, _) = ProcessWindows.VsCodeWindowList(claudePid);
        var window = ProcessWindows.VsCodeWindowFor(folder, claudePid)
            ?? code.FirstOrDefault(w => w.Title.Contains(name, StringComparison.OrdinalIgnoreCase));
        if (window is not null) return Raised(window, $"VS Code window for \"{name}\"");
        if (!Directory.Exists(folder)) return $"no VS Code window for \"{name}\" and the folder is gone";
        return OpenInVsCode(folder, name, code.Count);
    }

    static string OpenInVsCode(string folder, string name, int codeWindows)
    {
        // code.cmd sits in <VS Code>\bin; starting Code.exe itself avoids passing the folder through cmd.exe.
        foreach (var found in ProcessWindows.OnPath("code"))
        {
            var exe = found.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase)
                ? Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(found)) ?? "", "Code.exe")
                : found;
            if (!exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || !File.Exists(exe)) continue;
            try
            {
                var start = new ProcessStartInfo(exe) { UseShellExecute = false };
                start.ArgumentList.Add(folder);
                Process.Start(start)?.Dispose();
                return $"no VS Code window for \"{name}\" among {codeWindows}; opened the folder with {Path.GetFileName(exe)}";
            }
            catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
            {
                return "could not start VS Code: " + e.Message;
            }
        }
        return $"no VS Code window for \"{name}\" among {codeWindows}, and code is not on PATH";
    }

    static string Raised(TopWindow window, string what) =>
        $"{what} (0x{window.Handle.ToInt64():X}, pid {window.ProcessId}) " + (ProcessWindows.Bring(window.Handle) ? "raised" : "could not raise");

    static string FolderName(string folder)
    {
        var trimmed = folder.TrimEnd('/', '\\');
        return trimmed[(trimmed.LastIndexOfAny(['/', '\\']) + 1)..];
    }

    /// <summary>For the log: the kind and its key (no paths beyond the folder's name).</summary>
    public static string Describe(NavigationTarget target) => target switch
    {
        NavigationTarget.WindowsTerminal w => $"Windows Terminal (WT_SESSION {w.WtSession})",
        NavigationTarget.Wsl w => $"WSL {w.Distro} ({(w.WtSession is null ? "no Windows Terminal" : "WT_SESSION " + w.WtSession)})",
        NavigationTarget.VsCode v => $"VS Code (\"{FolderName(v.Folder)}\")",
        NavigationTarget.Desktop => "Claude desktop app",
        NavigationTarget.Console c => $"console (claude pid {c.ClaudePid})",
        NavigationTarget.App a => $"app (claude pid {a.ClaudePid})",
        _ => "none",
    };
}
