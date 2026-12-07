using System.Windows.Media;
using Microsoft.Win32;
using Pinch.App.Taskbar;
using Pinch.Core;

namespace Pinch.App.Menu;

/// <summary>
/// The menu's colours: the Windows 11 menu look in the Windows <i>app</i> theme (<c>AppsUseLightTheme</c>; the widget
/// follows the taskbar's), the pace colours of the widget (<see cref="TaskbarTheme.Pace"/>), and the fixed colours of
/// the drawn dots (Mac SessionMarkerImage, StatusDotImage).
/// </summary>
public sealed record MenuTheme(bool Light)
{
    public static MenuTheme Current()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return new MenuTheme(key?.GetValue("AppsUseLightTheme") is not int v || v == 1);
        }
        catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException)
        {
            return new MenuTheme(true);
        }
    }

    /// <summary>Clawd orange, the skin's body colour: the "waiting on you" dot.</summary>
    public static readonly SolidColorBrush ClawdOrange = Frozen(Color.FromRgb(0xD9, 0x77, 0x57));

    /// <summary>The bubble's and the hook warning row's dots (fixed sRGB, like the Mac).</summary>
    public static SolidColorBrush Dot(StatusDot dot) => dot switch
    {
        StatusDot.Good => GoodDot,
        StatusDot.Waiting => WaitingDot,
        _ => WarningDot,
    };

    static readonly SolidColorBrush GoodDot = Frozen(Color.FromRgb(0x16, 0xA3, 0x4A));
    static readonly SolidColorBrush WaitingDot = Frozen(Color.FromRgb(0xD9, 0x77, 0x06));
    static readonly SolidColorBrush WarningDot = Frozen(Color.FromRgb(0xE5, 0x48, 0x4D));

    Color Ink(double alpha) => Light ? Color.FromArgb((byte)(alpha * 255), 0, 0, 0) : Color.FromArgb((byte)(alpha * 255), 255, 255, 255);

    public Brush Background => Frozen(Light ? Color.FromRgb(0xF9, 0xF9, 0xF9) : Color.FromRgb(0x2C, 0x2C, 0x2C));
    public Brush Border => Frozen(Light ? Color.FromArgb(0x1F, 0, 0, 0) : Color.FromArgb(0x33, 0, 0, 0));
    public Brush Text => Frozen(Ink(Light ? 0.90 : 0.92));
    public Brush Secondary => Frozen(Ink(0.60));
    public Brush Disabled => Frozen(Ink(Light ? 0.45 : 0.42));
    public Brush Hover => Frozen(Ink(Light ? 0.06 : 0.08));
    public Brush Separator => Frozen(Ink(Light ? 0.10 : 0.09));
    /// <summary>The usage bar's track (Mac: <c>primary.opacity(0.13)</c>).</summary>
    public Brush Track => Frozen(Ink(0.13));
    /// <summary>The pace marker (Mac: <c>primary.opacity(0.7)</c>).</summary>
    public Brush Marker => Frozen(Ink(0.70));
    /// <summary>The orange "couldn't refresh" note (Mac: <c>systemOrange</c>).</summary>
    public Brush Problem => Frozen(Light ? Color.FromRgb(0xC2, 0x5E, 0x00) : Color.FromRgb(0xFF, 0x9F, 0x0A));
    public Brush Pace(UsagePaceStatus status) => new TaskbarTheme(Light).Pace(status);

    static SolidColorBrush Frozen(Color c)
    {
        var brush = new SolidColorBrush(c);
        brush.Freeze();
        return brush;
    }
}
