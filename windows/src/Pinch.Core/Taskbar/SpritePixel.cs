namespace Pinch.Core;

/// <summary>
/// Clawd is pixel art: each art pixel is drawn as a whole number of physical pixels at every display scale,
/// so it never blurs (Windows spec §5.1). The taskbar Clawd is 2 DIPs per art pixel (16×10 → 32×20), the
/// landed one 4 (64×40, the Mac's landed size).
/// </summary>
public static class SpritePixel
{
    public const double Taskbar = 2;
    public const double Landed = 4;

    public static int Physical(double dipPerArtPixel, double dpiScale) =>
        Math.Max(1, (int)Math.Round(dipPerArtPixel * dpiScale, MidpointRounding.AwayFromZero));
}
