using System.Windows.Media;
using Microsoft.Win32;
using Pinch.Core;

namespace Pinch.App.Taskbar;

/// <summary>
/// The taskbar's light or dark look (<c>SystemUsesLightTheme</c>) and the colours that go on it: text, the pace
/// colours (green, yellow, red, Windows spec §5.1), unlit bar segments and the hover background.
/// </summary>
public sealed record TaskbarTheme(bool Light)
{
    public static TaskbarTheme Current()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return new TaskbarTheme(key?.GetValue("SystemUsesLightTheme") is int v && v == 1);
        }
        catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException)
        {
            return new TaskbarTheme(false);
        }
    }

    static Color Ink(bool light, double alpha) => light ? Color.FromArgb((byte)(alpha * 255), 0, 0, 0) : Color.FromArgb((byte)(alpha * 255), 255, 255, 255);
    static SolidColorBrush Brush(Color c)
    {
        var brush = new SolidColorBrush(c);
        brush.Freeze();
        return brush;
    }

    public Brush Text => Brush(Ink(Light, 0.92));
    public Brush Label => Brush(Ink(Light, 0.60));
    public Brush Reset => Brush(Ink(Light, 0.55));
    public Brush Unlit => Brush(Ink(Light, 0.18));
    public Brush Hover => Brush(Ink(Light, 0.07));

    public Brush Pace(UsagePaceStatus status) => Brush(status switch
    {
        UsagePaceStatus.Comfortable => Light ? Color.FromRgb(0x24, 0x8A, 0x3D) : Color.FromRgb(0x30, 0xD1, 0x58),
        UsagePaceStatus.Near => Light ? Color.FromRgb(0xCC, 0x94, 0x00) : Color.FromRgb(0xFF, 0xD6, 0x0A),
        _ => Light ? Color.FromRgb(0xD7, 0x00, 0x15) : Color.FromRgb(0xFF, 0x45, 0x3A),
    });
}
