using Pinch.App.Native;
using Pinch.Core;
using Forms = System.Windows.Forms;

namespace Pinch.App.Taskbar;

/// <summary>
/// The tray icon (Windows spec §5.1): a way into the menu when the widget can't be seen. Windows 11 keeps new
/// icons inside ︿ at first, which is fine. Drawn from the skin; worried while the hooks are broken. NotifyIcon
/// re-adds itself when Explorer restarts.
/// </summary>
public sealed class TrayIcon : IDisposable
{
    readonly Forms.NotifyIcon icon = new();
    readonly IReadOnlyDictionary<Agent, Skin> skins;
    IntPtr handle;
    (Agent, string)? shown;

    /// <summary>Screen point (physical pixels) where the menu should open.</summary>
    public event Action<System.Drawing.Point>? MenuRequested;

    public TrayIcon(IReadOnlyDictionary<Agent, Skin> skins)
    {
        this.skins = skins;
        icon.MouseUp += (_, e) =>
        {
            if (e.Button is Forms.MouseButtons.Left or Forms.MouseButtons.Right) MenuRequested?.Invoke(Forms.Cursor.Position);
        };
        SetFrame(Agent.Claude, "idle");
        icon.Visible = true;
    }

    /// <summary>The first character in the taskbar.</summary>
    public void SetFrame(Agent agent, string name)
    {
        var skin = skins[agent];
        if (shown == (agent, name) || !skin.Frames.ContainsKey(name)) return;
        shown = (agent, name);
        var rgba = skin.Rgba(name);
        const int size = 32;
        var pixel = Math.Max(1, size / skin.Width);
        using var bitmap = new System.Drawing.Bitmap(size, size, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        var top = (size - skin.Height * pixel) / 2;
        var left = (size - skin.Width * pixel) / 2;
        for (var y = 0; y < skin.Height; y++)
            for (var x = 0; x < skin.Width; x++)
            {
                var i = (y * skin.Width + x) * 4;
                var color = System.Drawing.Color.FromArgb(rgba[i + 3], rgba[i], rgba[i + 1], rgba[i + 2]);
                for (var dy = 0; dy < pixel; dy++)
                    for (var dx = 0; dx < pixel; dx++)
                        bitmap.SetPixel(left + x * pixel + dx, top + y * pixel + dy, color);
            }
        var next = bitmap.GetHicon();
        icon.Icon = System.Drawing.Icon.FromHandle(next);
        if (handle != IntPtr.Zero) Win32.DestroyIcon(handle);
        handle = next;
    }

    /// <summary>The hover text (Windows keeps up to 127 characters).</summary>
    public void SetTooltip(string text) => icon.Text = text.Length > 127 ? text[..126] + "…" : text;

    public void Dispose()
    {
        icon.Visible = false;
        icon.Dispose();
        if (handle != IntPtr.Zero) Win32.DestroyIcon(handle);
    }
}
