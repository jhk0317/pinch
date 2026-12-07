namespace Pinch.Core;

/// <summary>
/// When Pinch's own menu window closes (Windows menu plan, Task 4). It never closes because it lost mouse capture:
/// a WPF menu opened from a click on the taskbar widget (a child of Explorer's taskbar) lost capture and closed itself
/// within ~20 ms. It closes on Esc, a mouse button pressed outside Pinch's windows, or another app's window in front;
/// the last only after <see cref="FocusHandoff"/>, while the taskbar hands focus around after the click that opened it.
/// A pick closes it too (the window does that itself).
/// </summary>
public static class MenuClosePolicy
{
    public static readonly TimeSpan FocusHandoff = TimeSpan.FromMilliseconds(400);
    /// <summary>How often the menu window asks.</summary>
    public static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(50);

    public static bool ShouldClose(TimeSpan sinceOpen, bool buttonDownOutsidePinch, bool otherAppInFront, bool escape) =>
        escape || buttonDownOutsidePinch || (otherAppInFront && sinceOpen >= FocusHandoff);
}
