using System.Windows.Threading;
using Pinch.App.Native;
using Pinch.Core;

namespace Pinch.App.Menu;

/// <summary>
/// Opens the menu (<see cref="MenuWindow"/>) shortly after the click that asked for it, once the taskbar has handled
/// that click, and closes it when the same widget is clicked again.
/// </summary>
public sealed class MenuHost(Dispatcher dispatcher) : IDisposable
{
    /// <summary>After the click: the taskbar's own handling of it is over, so the menu can come to the front.</summary>
    static readonly TimeSpan OpenDelay = TimeSpan.FromMilliseconds(120);
    /// <summary>A press on the tray icon closes the menu (it's outside Pinch); its release must not open it again.</summary>
    static readonly TimeSpan Reopen = TimeSpan.FromMilliseconds(300);

    MenuWindow? open;
    DispatcherTimer? pending;
    DateTime closedAt = DateTime.MinValue;

    /// <summary>Opens the menu above the widget (<paramref name="widget"/>, physical screen pixels) or at the pointer (tray icon); closes it if it's open.</summary>
    public void Open(Func<IReadOnlyList<MenuEntry>> build, RectD? widget)
    {
        if (open is not null)
        {
            open.CloseAll();
            return;
        }
        if (pending is not null || DateTime.UtcNow - closedAt < Reopen) return;
        pending = new DispatcherTimer(OpenDelay, DispatcherPriority.Background, (_, _) =>
        {
            pending?.Stop();
            pending = null;
            Show(build(), widget);
        }, dispatcher);
        pending.Start();
    }

    void Show(IReadOnlyList<MenuEntry> entries, RectD? widget)
    {
        RectD anchor;
        if (widget is { } w) anchor = w;
        else
        {
            Win32.GetCursorPos(out var cursor);
            anchor = new RectD(cursor.X, cursor.Y, 0, 0);
        }
        var window = new MenuWindow(entries, anchor, MenuTheme.Current());
        window.MenuClosed += () =>
        {
            open = null;
            closedAt = DateTime.UtcNow;
        };
        open = window;
        window.Open(focus: true);
    }

    public void Dispose()
    {
        pending?.Stop();
        open?.CloseAll();
    }
}
