using Pinch.Core.Tests.Vectors;

namespace Pinch.Core.Tests;

public class SkinTests
{
    static string RepoSkin => Path.Combine(VectorFile.Directory, "..", "..", "Resources", "Skins", "clawd", "skin.json");

    /// <summary>Every frame the Windows app asks for exists, so a missing one can't show up as a blank Clawd.</summary>
    [Fact]
    public void RealSkinLoadsAndHasEveryFrameTheAppUses()
    {
        var skin = Skin.Load(RepoSkin);
        Assert.Equal((16, 10), (skin.Width, skin.Height));
        foreach (var body in new[] { "idle", "blink", "lookLeft", "lookRight", "typeA", "typeB", "sleep", "worried" })
            Assert.Equal(skin.Width * skin.Height * 4, skin.Rgba(body).Length);

        var motions = new List<FrameMotion>
        {
            ClawdMotions.ScreenIdle, ClawdMotions.Wait, ClawdMotions.Bow, ClawdMotions.Doze, ClawdMotions.Startled,
            ClawdMotions.Dance, ClawdMotions.Cheer(4, 1.9), ClawdMotions.Wave(Gaze.Left), ClawdMotions.Wave(Gaze.Right),
        };
        foreach (var frame in motions.SelectMany(m => m.Steps).Select(s => s.Frame).Distinct())
            Assert.True(skin.HasStageFrame(frame), "missing stage frame " + frame);
        foreach (var frame in ClawdMotions.MenuIdle.Steps.Concat(ClawdMotions.Typing.Steps).Select(s => s.Frame).Distinct())
            Assert.Equal(skin.Width * skin.Height * 4, skin.Rgba(frame).Length);
    }

    [Fact]
    public void MissingBodyFrameThrows()
    {
        var skin = Skin.Load(RepoSkin);
        var e = Assert.Throws<SkinException>(() => skin.Rgba("nosuchframe"));
        Assert.Equal("missingFrame:nosuchframe", e.Code);
    }
}
