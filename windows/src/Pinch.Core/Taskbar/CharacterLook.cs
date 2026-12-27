namespace Pinch.Core;

/// <summary>
/// How big a tool's character is, and where its art is (the Mac's <c>CharacterLook</c>). Codex's art has more, smaller
/// pixels than Clawd's, so it takes fewer DIPs per art pixel; each display scale rounds them to whole physical ones.
/// </summary>
/// <param name="LandedSize">On screen, as <see cref="TaskbarGeometry"/> lays it out.</param>
/// <param name="BadgeRoom">How far the count reaches past the taskbar character. Codex's head is as wide as its body: closer, the badge covered it.</param>
public sealed record CharacterLook(SizeD LandedSize, double LandedPixel, double TaskbarPixel, double BadgeRoom, string SkinFolder)
{
    static readonly CharacterLook Clawd = new(TaskbarGeometry.LandedSize, SpritePixel.Landed, SpritePixel.Taskbar, WidgetLayout.BadgeRoom, "clawd");
    static readonly CharacterLook Codex = new(TaskbarGeometry.CodexLandedSize, 2.5, 1.25, 15, "codex");

    public static CharacterLook Of(Agent agent) => agent == Agent.Codex ? Codex : Clawd;

    /// <summary>The taskbar character's size in DIPs, as drawn at this display scale.</summary>
    public SizeD Taskbar(int artWidth, int artHeight, double dpiScale) => Size(TaskbarPixel, artWidth, artHeight, dpiScale);

    /// <summary>The landed character's size in DIPs, as drawn at this display scale.</summary>
    public SizeD Landed(int artWidth, int artHeight, double dpiScale) => Size(LandedPixel, artWidth, artHeight, dpiScale);

    static SizeD Size(double pixel, int artWidth, int artHeight, double dpiScale)
    {
        var drawn = SpritePixel.Physical(pixel, dpiScale) / dpiScale;
        return new SizeD(artWidth * drawn, artHeight * drawn);
    }
}
