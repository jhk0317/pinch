namespace Pinch.Core.Tests;

public class TaskbarTests
{
    static readonly DateTimeOffset Now = DateTimeOffset.FromUnixTimeSeconds(1_796_570_000);

    [Theory]
    [InlineData(2.0, 1.00, 2)]
    [InlineData(2.0, 1.25, 3)]
    [InlineData(2.0, 1.50, 3)]
    [InlineData(2.0, 1.75, 4)]
    [InlineData(2.0, 2.00, 4)]
    [InlineData(4.0, 1.00, 4)]
    [InlineData(4.0, 1.25, 5)]
    [InlineData(4.0, 1.50, 6)]
    [InlineData(4.0, 1.75, 7)]
    [InlineData(4.0, 2.00, 8)]
    public void SpritePixelIsWholeAtEveryScale(double dipPerArtPixel, double scale, int expected) =>
        Assert.Equal(expected, SpritePixel.Physical(dipPerArtPixel, scale));

    [Fact]
    public void SpritePixelIsNeverZero() => Assert.Equal(1, SpritePixel.Physical(2, 0.1));

    [Fact]
    public void DetailedWidgetFitsTaskbarHeight()
    {
        Assert.True(WidgetLayout.DetailedHeight <= 40, $"two rows take {WidgetLayout.DetailedHeight}");
        Assert.True(WidgetLayout.ClawdSize.Height <= 40);
    }

    [Fact]
    public void ClawdSlotMakesRoomForTheBadgeOrTheBang()
    {
        Assert.Equal(32, WidgetLayout.ClawdSlotWidth(badge: false, bang: false));
        Assert.True(WidgetLayout.ClawdSlotWidth(badge: true, bang: false) > WidgetLayout.ClawdSlotWidth(badge: false, bang: true));
        Assert.True(WidgetLayout.ClawdSlotWidth(badge: false, bang: true) > 32);
    }

    [Fact]
    public void LayoutShrinksBeforeOverlappingApps()
    {
        var widths = new WidgetWidths(Detailed: 200, Compact: 80, ClawdOnly: 50);
        Assert.Equal(WidgetForm.Detailed, WidgetLayout.Choose(TaskbarStyle.Detailed, 200, widths));
        Assert.Equal(WidgetForm.Compact, WidgetLayout.Choose(TaskbarStyle.Detailed, 199, widths));
        Assert.Equal(WidgetForm.ClawdOnly, WidgetLayout.Choose(TaskbarStyle.Detailed, 79, widths));
        Assert.Equal(WidgetForm.Compact, WidgetLayout.Choose(TaskbarStyle.Compact, 500, widths));
        Assert.Equal(WidgetForm.ClawdOnly, WidgetLayout.Choose(TaskbarStyle.Compact, 79, widths));
        // Nothing is smaller than Clawd alone: it stays even when it doesn't fit.
        Assert.Equal(WidgetForm.ClawdOnly, WidgetLayout.Choose(TaskbarStyle.Detailed, 10, widths));
    }

    static UsageReading Reading(double? session, double? weekly, DateTimeOffset? sessionReset = null) => new(
        session is { } s ? new UsageWindow(s, sessionReset ?? Now.AddHours(1)) : null,
        weekly is { } w ? new UsageWindow(w, Now.AddDays(3)) : null,
        Now.AddMinutes(-1));

    [Fact]
    public void NoReadingShowsClawdOnly()
    {
        Assert.Null(TaskbarContent.For(null, UsageMenuBarMode.Always, Now));
        Assert.Null(TaskbarContent.For(Reading(42, 11), UsageMenuBarMode.Off, Now));
        // 5% of the session four hours before its reset is comfortable: hidden in "only when yellow or red".
        Assert.Null(TaskbarContent.For(Reading(5, 1), UsageMenuBarMode.WhenWarning, Now));
    }

    [Fact]
    public void BothWindowsGiveTwoRowsInOrder()
    {
        var content = TaskbarContent.For(Reading(42, 11), UsageMenuBarMode.Always, Now)!;
        Assert.Equal([UsageWindowKind.Session, UsageWindowKind.Weekly], content.Rows.Select(r => r.Kind));
        Assert.Equal([42, 11], content.Rows.Select(r => r.Percent));
        Assert.Equal(Now.AddHours(1), content.Rows[0].ResetsAt);
        Assert.Equal(UsageDisplay.MenuBar(Reading(42, 11), UsageMenuBarMode.Always, Now), content.Compact);
    }

    [Fact]
    public void ResetWindowRowIsDropped()
    {
        var content = TaskbarContent.For(Reading(90, 11, sessionReset: Now.AddMinutes(-5)), UsageMenuBarMode.Always, Now)!;
        Assert.Equal([UsageWindowKind.Weekly], content.Rows.Select(r => r.Kind));
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(4, 0)]
    [InlineData(5, 1)]
    [InlineData(42, 4)]
    [InlineData(99, 10)]
    [InlineData(100, 10)]
    [InlineData(130, 10)]
    public void LitSegments(double percent, int lit) => Assert.Equal(lit, TaskbarContent.LitSegments(percent));

    static readonly RectD Screen = new(0, 0, 1920, 1080);
    static readonly RectD Work = new(0, 0, 1920, 1032);

    [Fact]
    public void StartAndLandingSitAboveTaskbar()
    {
        var g = TaskbarGeometry.Compute(Screen, Work, new RectD(1500, 1046, 32, 20));
        var start = g.ToScreen(g.Start);
        var landing = g.ToScreen(g.Landing);
        Assert.Equal(new PointD(1516, 1066), start);
        Assert.Equal(new PointD(1476, 1008), landing);
        Assert.Equal(Screen.Bottom, g.Panel.Bottom);
        Assert.True(g.Panel.Contains(start) && g.Panel.Contains(landing));
    }

    [Fact]
    public void WithoutTheWidgetClawdStartsNearTheClock()
    {
        var g = TaskbarGeometry.Compute(Screen, Work, null);
        Assert.Equal(new PointD(1720, 1066), g.ToScreen(g.Start));
    }

    [Fact]
    public void BubbleSitsLeftOfClawdWithItsBottomAtClawdsFeet()
    {
        var g = TaskbarGeometry.Compute(Screen, Work, new RectD(1500, 1046, 32, 20));
        var size = new SizeD(200, 60);
        var origin = g.BubbleOrigin(size);
        Assert.Equal(g.SpriteRect.Left - 10 - 200, origin.X);
        Assert.Equal(g.SpriteRect.Bottom - 60, origin.Y);
    }

    [Fact]
    public void BubbleFlipsRightNearLeftEdge()
    {
        var g = TaskbarGeometry.Compute(Screen, Work, new RectD(100, 1046, 32, 20));
        var origin = g.BubbleOrigin(new SizeD(300, 60));
        Assert.Equal(g.SpriteRect.Right + 10, origin.X);
    }

    [Theory]
    [InlineData(1860)]
    [InlineData(1500)]
    [InlineData(100)]
    [InlineData(8)]
    public void TheWidestBubbleStaysInsideThePanel(double widgetX)
    {
        var g = TaskbarGeometry.Compute(Screen, Work, new RectD(widgetX, 1046, 32, 20));
        var size = new SizeD(TaskbarGeometry.MaxBubbleWidth, TaskbarGeometry.MaxBubbleHeight);
        var o = g.BubbleOrigin(size);
        Assert.True(o.X >= 0 && o.X + size.Width <= g.Panel.Width, $"x {o.X}..{o.X + size.Width} in 0..{g.Panel.Width}");
        Assert.True(o.Y >= 0 && o.Y + size.Height <= g.Panel.Height);
        Assert.Equal(420 + 22, TaskbarGeometry.MaxBubbleWidth);
    }

    [Fact]
    public void LeapRisesThenDrops()
    {
        var start = new PointD(500, 300);
        var landing = new PointD(460, 242);
        var leap = MotionPhases.Leap(start, landing);
        Assert.Equal([0, 0.55, 1], leap.KeyTimes);
        Assert.True(leap.Positions[1].Y < landing.Y && landing.Y < start.Y);
        Assert.Equal(landing, leap.FinalPosition);
        Assert.Equal(new SizeD(1.22, 0.78), leap.FinalScale);
        var back = MotionPhases.LeapBack(landing, start);
        Assert.True(back.Positions[1].Y < landing.Y);
        Assert.Equal(start, back.FinalPosition);
        Assert.Equal(new SizeD(MotionPhases.MenuScale, MotionPhases.MenuScale), back.FinalScale);
    }

    [Fact]
    public void BounceGoesUp()
    {
        var at = new PointD(460, 242);
        var bounce = MotionPhases.Bounce(at, MotionPhases.LandingBounce.Heights, MotionPhases.LandingBounce.Duration);
        Assert.Equal(1.9, bounce.Duration);
        Assert.Equal(9, bounce.KeyTimes.Length);
        Assert.Equal(new PointD(460, 242 - 32), bounce.Positions[1]);
        Assert.Equal(new SizeD(1.18, 0.8), bounce.Scales[0]);
        Assert.Equal(at, bounce.FinalPosition);
        Assert.Equal(8, bounce.Timing.Length);
    }

    [Fact]
    public void CrouchSquashesTheTaskbarSprite()
    {
        var crouch = MotionPhases.Crouch(new PointD(1, 2));
        Assert.Equal(0.15, crouch.Duration);
        Assert.Equal(new SizeD(0.5, 0.5), crouch.Scales[0]);
        Assert.Equal(new SizeD(0.625, 0.34), crouch.FinalScale);
    }
}
