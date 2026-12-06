using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Threading;
using Pinch.App.Native;
using Pinch.Core;

namespace Pinch.App.Menu;

/// <summary>
/// Shows the menu as a native Windows popup menu, the way tray icons do: bring a window of Pinch's own to the front,
/// then <c>TrackPopupMenuEx</c>. A WPF context menu opened from a click on the taskbar (the widget is a child of
/// Explorer's taskbar window) closed itself within a fifth of a second, because Windows' focus handoff after that
/// click looked to WPF like a click elsewhere; the native menu is built for exactly this case. It closes on Esc, a
/// pick, or a click outside it, and has keyboard navigation, submenus, check marks and right-aligned columns.
/// </summary>
public sealed partial class MenuHost : IDisposable
{
    const uint MF_STRING = 0x0, MF_GRAYED = 0x1, MF_CHECKED = 0x8, MF_POPUP = 0x10, MF_SEPARATOR = 0x800;
    const uint TPM_RIGHTBUTTON = 0x2, TPM_BOTTOMALIGN = 0x20, TPM_RETURNCMD = 0x100, TPM_NONOTIFY = 0x80;
    const uint WM_NULL = 0;

    readonly HwndSource owner;
    readonly Dispatcher dispatcher;
    bool showing;

    public MenuHost(Dispatcher dispatcher)
    {
        this.dispatcher = dispatcher;
        // A hidden window of our own: the menu's owner, brought to the front so the menu gets the keyboard and closes
        // properly when the user clicks elsewhere (Microsoft's documented pattern for notification-area menus).
        owner = new HwndSource(new HwndSourceParameters("Pinch menu") { Width = 0, Height = 0, WindowStyle = 0, ExtendedWindowStyle = (int)Win32.WS_EX_TOOLWINDOW });
    }

    /// <summary>Opens the menu above the widget (<paramref name="widget"/>, physical screen pixels) or at the pointer (tray icon).</summary>
    public void Open(Func<IReadOnlyList<MenuEntry>> build, RectD? widget)
    {
        if (showing) return;
        // After the click that asked for it has been fully handled by the taskbar.
        dispatcher.BeginInvoke(DispatcherPriority.Background, () => Show(build(), widget));
    }

    void Show(IReadOnlyList<MenuEntry> entries, RectD? widget)
    {
        if (showing) return;
        showing = true;
        var actions = new List<Action>();
        var menu = Build(entries, actions);
        try
        {
            int x, y;
            if (widget is { } w) (x, y) = ((int)w.Left, (int)w.Top);
            else
            {
                Win32.GetCursorPos(out var cursor);
                (x, y) = (cursor.X, cursor.Y);
            }
            Win32Focus.Bring(owner.Handle);
            var chosen = TrackPopupMenuEx(menu, TPM_RETURNCMD | TPM_RIGHTBUTTON | TPM_NONOTIFY | TPM_BOTTOMALIGN, x, y, owner.Handle, IntPtr.Zero);
            PostMessage(owner.Handle, WM_NULL, IntPtr.Zero, IntPtr.Zero);
            if (chosen > 0 && chosen <= actions.Count) dispatcher.BeginInvoke(actions[chosen - 1]);
        }
        finally
        {
            DestroyMenu(menu);
            showing = false;
        }
    }

    /// <summary>A native menu for the entries; command ids are 1-based indexes into <paramref name="actions"/>.</summary>
    static IntPtr Build(IReadOnlyList<MenuEntry> entries, List<Action> actions)
    {
        var menu = CreatePopupMenu();
        foreach (var entry in entries)
        {
            if (entry.IsSeparator)
            {
                AppendMenu(menu, MF_SEPARATOR, 0, null);
                continue;
            }
            // "&" marks a keyboard accelerator in a native menu; a session named "R&D" must show as written.
            var text = entry.Text.Replace("&", "&&");
            if (entry.Children is { } children)
            {
                AppendMenu(menu, MF_POPUP, (nuint)Build(children, actions), text);
                continue;
            }
            uint flags = MF_STRING;
            if (!entry.Enabled) flags |= MF_GRAYED;
            if (entry.Checked) flags |= MF_CHECKED;
            nuint id = 0;
            if (entry.Action is { } action)
            {
                actions.Add(action);
                id = (nuint)actions.Count;
            }
            AppendMenu(menu, flags, id, text);
        }
        return menu;
    }

    public void Dispose() => owner.Dispose();

    [LibraryImport("user32.dll")]
    private static partial IntPtr CreatePopupMenu();

    [LibraryImport("user32.dll", EntryPoint = "AppendMenuW", StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AppendMenu(IntPtr menu, uint flags, nuint id, string? text);

    [LibraryImport("user32.dll")]
    private static partial int TrackPopupMenuEx(IntPtr menu, uint flags, int x, int y, IntPtr window, IntPtr parameters);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DestroyMenu(IntPtr menu);

    [LibraryImport("user32.dll", EntryPoint = "PostMessageW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool PostMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);
}
