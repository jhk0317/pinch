namespace Pinch.Core.Tests;

// The mark at the left of a session row in the menu (Mac spec §5.5, 2026-12-07); mirrors SessionMarkerTests.swift.
public class SessionMarkerTests
{
    static bool Close(IReadOnlyList<double> a, IReadOnlyList<double> b) => a.Count == b.Count && a.Zip(b).All(p => Math.Abs(p.First - p.Second) < 1e-9);

    [Fact]
    public void MarkerForEachState()
    {
        Assert.Equal(SessionMarker.WaitingOnYou, SessionMarkers.For(SessionState.Done));
        Assert.Equal(SessionMarker.WaitingOnYou, SessionMarkers.For(SessionState.Waiting));
        Assert.Equal(SessionMarker.Working, SessionMarkers.For(SessionState.Working));
        Assert.Equal(SessionMarker.None, SessionMarkers.For(SessionState.Idle));
        Assert.Equal(SessionMarker.None, SessionMarkers.For(SessionState.BackgroundWait));
        Assert.Equal(SessionMarker.None, SessionMarkers.For(SessionState.Looping));
    }

    [Fact]
    public void DotsRestAtStart() => Assert.Equal([0.0, 0.0, 0.0], TypingDots.Lifts(0));

    [Fact]
    public void FirstDotPeaksFirst()
    {
        var lifts = TypingDots.Lifts(0.33);
        Assert.True(Math.Abs(lifts[0] - 3) < 1e-9);
        Assert.True(lifts[0] > lifts[1] && lifts[1] > lifts[2] && lifts[2] > 0);
    }

    [Fact]
    public void DotsPeakInTurn()
    {
        Assert.True(Math.Abs(TypingDots.Lifts(0.48)[1] - 3) < 1e-9);
        Assert.True(Math.Abs(TypingDots.Lifts(0.63)[2] - 3) < 1e-9);
    }

    [Fact]
    public void RepeatsEveryPeriod()
    {
        for (var i = -48; i <= 48; i++)
        {
            var t = i * 0.05;
            Assert.True(Close(TypingDots.Lifts(t), TypingDots.Lifts(t + 1.2)), $"t = {t}");
            Assert.True(Close(TypingDots.Lifts(t), TypingDots.Lifts(t + 3600)), $"t = {t}");
        }
    }

    [Fact]
    public void StaysWithinHeight()
    {
        for (var i = -500; i <= 500; i++)
        {
            var lifts = TypingDots.Lifts(i * 0.01);
            Assert.True(lifts.Count == 3 && lifts.All(l => l is >= 0 and <= 3), $"t = {i * 0.01}");
        }
    }

    [Fact]
    public void ReduceMotionKeepsDotsStill() => Assert.Equal([0.0, 0.0, 0.0], TypingDots.Lifts(0.33, reduceMotion: true));
}
