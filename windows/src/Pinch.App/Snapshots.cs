using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Pinch.App;

/// <summary>
/// Dev aid (<c>PINCH_SNAPSHOT=&lt;folder&gt;</c>): renders one of Pinch's own visuals to a PNG every two seconds,
/// so a change can be looked at without capturing the screen. Only Pinch's pixels, never the desktop.
/// </summary>
public static class Snapshots
{
    public static void Every(FrameworkElement element, string folder, string name, Dispatcher dispatcher, Func<bool>? onlyWhile = null)
    {
        Directory.CreateDirectory(folder);
        var count = 0;
        var timer = new DispatcherTimer(TimeSpan.FromSeconds(0.5), DispatcherPriority.Background, (_, _) =>
        {
            if (onlyWhile is not null && !onlyWhile()) return;
            // The widget: one file, refreshed. The overlay: a numbered series, to see the motion.
            var file = onlyWhile is null ? name + ".png" : $"{name}-{count++:000}.png";
            Save(element, Path.Combine(folder, file));
        }, dispatcher);
        timer.Start();
    }

    public static void Save(FrameworkElement element, string path)
    {
        if (element.ActualWidth < 1 || element.ActualHeight < 1) return;
        var dpi = VisualTreeHelper.GetDpi(element);
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(element.ActualWidth * dpi.DpiScaleX), (int)Math.Ceiling(element.ActualHeight * dpi.DpiScaleY),
            dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        // On a dark backdrop like the taskbar's, so light text shows in the picture.
        var backdrop = new DrawingVisual();
        using (var dc = backdrop.RenderOpen())
            dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x1C, 0x1C, 0x1E)), null, new Rect(0, 0, element.ActualWidth, element.ActualHeight));
        bitmap.Render(backdrop);
        bitmap.Render(element);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        try
        {
            using var stream = File.Create(path);
            encoder.Save(stream);
        }
        catch (IOException) { }
    }
}
