using System.Windows.Media;
using System.Windows.Media.Imaging;
using Pinch.Core;

namespace Pinch.App.Taskbar;

/// <summary>The skin's frames as 1-pixel-per-art-pixel bitmaps, made once and reused (drawn scaled with nearest neighbour).</summary>
public sealed class SpriteImages(Skin skin)
{
    readonly Dictionary<string, BitmapSource> body = new(StringComparer.Ordinal);
    readonly Dictionary<string, BitmapSource> stage = new(StringComparer.Ordinal);

    public Skin Skin { get; } = skin;

    /// <summary>A body frame (taskbar), else <c>idle</c>.</summary>
    public BitmapSource Body(string frame)
    {
        if (body.TryGetValue(frame, out var image)) return image;
        var name = Skin.Frames.ContainsKey(frame) ? frame : "idle";
        image = Make(Skin.Rgba(name), Skin.Width, Skin.Height);
        body[frame] = image;
        return image;
    }

    /// <summary>An on-screen frame (with room for "?", Zzz, hats and raised arms).</summary>
    public BitmapSource Stage(string frame)
    {
        if (stage.TryGetValue(frame, out var image)) return image;
        image = Make(Skin.StageRgba(frame), Skin.StageWidth, Skin.StageHeight);
        stage[frame] = image;
        return image;
    }

    static BitmapSource Make(byte[] rgba, int width, int height)
    {
        var bgra = new byte[rgba.Length];
        for (var i = 0; i < rgba.Length; i += 4)
        {
            bgra[i] = rgba[i + 2];
            bgra[i + 1] = rgba[i + 1];
            bgra[i + 2] = rgba[i];
            bgra[i + 3] = rgba[i + 3];
        }
        var bitmap = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, bgra, width * 4);
        bitmap.Freeze();
        return bitmap;
    }
}
