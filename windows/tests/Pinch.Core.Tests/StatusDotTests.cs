namespace Pinch.Core.Tests;

// The dot at the start of a bubble line (Mac spec §5.3, 2026-12-07); mirrors StatusDotTests.swift.
public class StatusDotTests
{
    [Fact]
    public void DotForEachAlertKind()
    {
        Assert.Equal(StatusDot.Good, StatusDots.For(AlertKind.Done));
        Assert.Equal(StatusDot.Waiting, StatusDots.For(AlertKind.Waiting));
    }

    [Fact]
    public void DotForNotices()
    {
        Assert.Equal(StatusDot.Good, StatusDots.ForNotice(good: true));
        Assert.Equal(StatusDot.Warning, StatusDots.ForNotice(good: false));
    }
}
