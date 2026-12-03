namespace Pinch.Core;

/// <summary>
/// When a downloaded update may install and relaunch Pinch on its own (Mac spec §5.10): only while the user
/// is away and Clawd has nothing to show; after a day it stops waiting for alerts to be cleared and only
/// needs the user to be away a while longer. Port of <c>QuietInstall.swift</c>.
/// </summary>
public static class QuietInstall
{
    public const double AwayThreshold = 10 * 60;
    public const double Patience = 24 * 3600;
    public const double LongAwayThreshold = 30 * 60;
    /// <summary>A launch this soon after Pinch marked its relaunch for an update is that relaunch.</summary>
    public const double RelaunchWindow = 120;

    public static bool IsQuiet(double userIdleSeconds, bool hasPendingWork, double waitingFor) =>
        waitingFor >= Patience ? userIdleSeconds >= LongAwayThreshold : userIdleSeconds >= AwayThreshold && !hasPendingWork;

    public static bool IsRelaunchAfterUpdate(DateTimeOffset? markedAt, DateTimeOffset now)
    {
        if (markedAt is not { } mark) return false;
        var age = (now - mark).TotalSeconds;
        return age >= 0 && age < RelaunchWindow;
    }
}
