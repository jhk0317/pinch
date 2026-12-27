using System.Diagnostics;
using System.Windows.Automation;
using Pinch.App.Native;
using Pinch.Core;

namespace Pinch.App.Navigation;

/// <summary>One Windows Terminal window and its tabs (<see cref="TabInfo.Window"/> is <see cref="Index"/>).</summary>
public sealed record TerminalWindow(int Index, IntPtr Handle, IReadOnlyList<TabInfo> Tabs, IReadOnlyList<AutomationElement> Elements);

/// <summary>
/// The tabs of Windows Terminal's windows through UI Automation (Windows spec §8.1 item 6): one WindowsTerminal.exe
/// hosts every window, each window lists its tabs with their titles and which one is selected. WT_SESSION is not
/// shown there, so a tab is matched by its title (<see cref="TerminalTabs"/>). The walk is cross-process and can take
/// a while: call it off the UI thread.
/// </summary>
public static class WindowsTerminalTabs
{
    const int VisitCap = 400;
    const int DepthCap = 14;

    /// <summary>Windows Terminal's top-level windows, front first.</summary>
    public static List<TopWindow> Windows() =>
        ProcessWindows.TopLevelWindows().Where(w => w.ClassName == ProcessWindows.WindowsTerminalClass).ToList();

    /// <summary>Every Windows Terminal window with its tabs, front first.</summary>
    public static List<TerminalWindow> Read() =>
        Windows().Select((w, i) => ReadWindow(w.Handle, i)).ToList();

    static readonly UiaTree Tree = new(AutomationElement.ControlTypeProperty, AutomationElement.NameProperty, SelectionItemPattern.IsSelectedProperty);

    /// <summary>
    /// One window's tabs, only to look at them: every tick while an alert waits and a terminal is in front, so without
    /// the elements, which cost memory for good (<see cref="UiaTree"/>). An empty list when UI Automation can't read it.
    /// </summary>
    public static IReadOnlyList<TabInfo> ReadTabs(IntPtr handle)
    {
        var tabs = new List<TabInfo>();
        try
        {
            var queue = new Queue<AutomationElement>();
            queue.Enqueue(Tree.Read(handle));
            while (queue.TryDequeue(out var element))
            {
                if (element.Cached.ControlType == ControlType.TabItem)
                    tabs.Add(new TabInfo(0, tabs.Count, element.Cached.Name ?? "", element.GetCachedPropertyValue(SelectionItemPattern.IsSelectedProperty) is true));
                else
                    foreach (AutomationElement child in element.CachedChildren) queue.Enqueue(child);
            }
        }
        catch (Exception e) when (IsUnreadable(e)) { Log.Write("Windows Terminal tabs: UI Automation failed: " + e.GetType().Name + ": " + e.Message); }
        return tabs;
    }

    static bool IsUnreadable(Exception e) => e is ElementNotAvailableException or InvalidOperationException or System.Runtime.InteropServices.COMException or ArgumentException;

    /// <summary>One window's tabs with their elements, to select one of them (an empty list when UI Automation can't read it).</summary>
    public static TerminalWindow ReadWindow(IntPtr handle, int index)
    {
        var tabs = new List<TabInfo>();
        var elements = new List<AutomationElement>();
        try
        {
            var walker = TreeWalker.ControlViewWalker;
            var queue = new Queue<(AutomationElement Element, int Depth)>();
            queue.Enqueue((AutomationElement.FromHandle(handle), 0));
            var visited = 0;
            while (queue.Count > 0 && visited < VisitCap)
            {
                var (element, depth) = queue.Dequeue();
                visited++;
                ControlType type;
                try { type = element.Current.ControlType; }
                catch (ElementNotAvailableException) { continue; }
                if (type == ControlType.TabItem)
                {
                    tabs.Add(new TabInfo(index, tabs.Count, Name(element), IsSelected(element)));
                    elements.Add(element);
                    continue;
                }
                // The terminal's text and the window's buttons hold no tabs.
                if (type == ControlType.Document || type == ControlType.Edit || type == ControlType.Text || type == ControlType.Button || depth >= DepthCap)
                    continue;
                for (var child = walker.GetFirstChild(element); child is not null; child = walker.GetNextSibling(child))
                    queue.Enqueue((child, depth + 1));
            }
        }
        catch (Exception e) when (IsUnreadable(e))
        {
            Log.Write("Windows Terminal tabs: UI Automation failed: " + e.GetType().Name + ": " + e.Message);
        }
        return new TerminalWindow(index, handle, tabs, elements);
    }

    /// <summary>Selects a tab (UI Automation's SelectionItem pattern). False when it can't.</summary>
    public static bool Select(AutomationElement tab)
    {
        try
        {
            if (!tab.TryGetCurrentPattern(SelectionItemPattern.Pattern, out var pattern)) return false;
            ((SelectionItemPattern)pattern).Select();
            return true;
        }
        catch (Exception e) when (e is ElementNotAvailableException or InvalidOperationException or System.Runtime.InteropServices.COMException)
        {
            Log.Write("Windows Terminal tabs: select failed: " + e.Message);
            return false;
        }
    }

    static string Name(AutomationElement element)
    {
        try { return element.Current.Name ?? ""; }
        catch (ElementNotAvailableException) { return ""; }
    }

    static bool IsSelected(AutomationElement element)
    {
        try
        {
            return element.TryGetCurrentPattern(SelectionItemPattern.Pattern, out var pattern) && ((SelectionItemPattern)pattern).Current.IsSelected;
        }
        catch (Exception e) when (e is ElementNotAvailableException or InvalidOperationException or System.Runtime.InteropServices.COMException)
        {
            return false;
        }
    }

    /// <summary>Dev aid <c>Pinch.exe --wt-tabs</c>: every window's tab titles and selection, read only.</summary>
    public static string Describe()
    {
        var watch = Stopwatch.StartNew();
        var windows = Read();
        var lines = new List<string>();
        foreach (var w in windows)
        {
            lines.Add($"window {w.Index} (0x{w.Handle.ToInt64():X}): {w.Tabs.Count} tabs");
            foreach (var t in w.Tabs)
                lines.Add($"  {(t.Selected ? "*" : " ")} {t.Index}: {t.Title}{(TerminalTabs.IsClaudeTitle(t.Title) ? "   [Claude Code]" : "")}");
        }
        if (windows.Count == 0) lines.Add("no Windows Terminal window");
        foreach (var w in windows)
            if (!ReadTabs(w.Handle).Select(t => (t.Title, t.Selected)).SequenceEqual(w.Tabs.Select(t => (t.Title, t.Selected))))
                lines.Add($"window {w.Index}: the quick read differs");
        lines.Add($"read in {watch.Elapsed.TotalMilliseconds:0} ms");
        return string.Join(Environment.NewLine, lines);
    }
}
