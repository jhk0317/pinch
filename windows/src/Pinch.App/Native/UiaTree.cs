using System.Windows.Automation;

namespace Pinch.App.Native;

/// <summary>
/// Reads what a window shows through UI Automation, for reads that go on for as long as Pinch runs. Windows keeps about
/// 1 KB for good each time an element is asked for (<c>FromHandle</c>, each step of a <c>TreeWalker</c>): walking the
/// taskbar every 30 s left some 700 MB in two weeks (docs/verification.md, "Memory on Windows"). So this keeps the
/// window's one element, and gets its whole tree in one call, as plain values without elements of their own.
/// Call it off the UI thread.
/// </summary>
public sealed class UiaTree
{
    readonly CacheRequest request = new()
    {
        TreeScope = TreeScope.Element | TreeScope.Descendants, TreeFilter = Automation.ControlViewCondition, AutomationElementMode = AutomationElementMode.None,
    };
    readonly object gate = new();
    (IntPtr Window, AutomationElement Element)? kept;

    public UiaTree(params AutomationProperty[] properties)
    {
        foreach (var property in properties) request.Add(property);
    }

    /// <summary>The window's tree as it is now: read <c>Cached</c> and <c>CachedChildren</c> only. Throws what UI Automation throws.</summary>
    public AutomationElement Read(IntPtr window)
    {
        lock (gate)
        {
            try { return ReadOnce(window); }
            catch (Exception e) when (e is ElementNotAvailableException or IndexOutOfRangeException)
            {
                // The window was rebuilt, or .NET misread an answer it got while another program was reading too (seen
                // 6 times in 540 reads with four readers, never with one); asked again at once, it always worked.
                kept = null;
                try { return ReadOnce(window); }
                catch (IndexOutOfRangeException again) { throw new InvalidOperationException("the tree could not be read", again); }
            }
        }
    }

    AutomationElement ReadOnce(IntPtr window)
    {
        if (kept?.Window != window) kept = (window, AutomationElement.FromHandle(window));
        return kept.Value.Element.GetUpdatedCache(request);
    }
}
