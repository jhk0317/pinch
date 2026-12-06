namespace Pinch.Core.Tests;

// When the Pinch-drawn menu closes (Windows menu plan, Task 4): never by losing mouse capture, which ended the
// WPF menu ~20 ms after a click on the taskbar widget.
public class MenuClosePolicyTests
{
    static readonly TimeSpan Late = TimeSpan.FromSeconds(2);

    [Fact]
    public void EscapeCloses() => Assert.True(MenuClosePolicy.ShouldClose(Late, buttonDownOutsidePinch: false, otherAppInFront: false, escape: true));

    [Fact]
    public void ButtonDownOutsidePinchCloses()
    {
        Assert.True(MenuClosePolicy.ShouldClose(Late, buttonDownOutsidePinch: true, otherAppInFront: false, escape: false));
        // Even right after opening: the click that opened it was on Pinch, so a press outside is a new one.
        Assert.True(MenuClosePolicy.ShouldClose(TimeSpan.FromMilliseconds(50), buttonDownOutsidePinch: true, otherAppInFront: false, escape: false));
    }

    [Fact]
    public void OtherAppInFrontWaitsOutTheTaskbarsFocusHandoff()
    {
        Assert.False(MenuClosePolicy.ShouldClose(TimeSpan.FromMilliseconds(200), buttonDownOutsidePinch: false, otherAppInFront: true, escape: false));
        Assert.True(MenuClosePolicy.ShouldClose(TimeSpan.FromMilliseconds(500), buttonDownOutsidePinch: false, otherAppInFront: true, escape: false));
    }

    [Fact]
    public void NothingStays()
    {
        Assert.False(MenuClosePolicy.ShouldClose(TimeSpan.Zero, buttonDownOutsidePinch: false, otherAppInFront: false, escape: false));
        Assert.False(MenuClosePolicy.ShouldClose(TimeSpan.FromHours(1), buttonDownOutsidePinch: false, otherAppInFront: false, escape: false));
    }
}
