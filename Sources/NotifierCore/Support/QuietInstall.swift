import Foundation

/// When a downloaded update may install and relaunch Pinch on its own (spec §5.10): only while the
/// user is away and Clawd has nothing to show, so the relaunch interrupts nothing. Sparkle checks for
/// nothing new while an update waits, so after a day it stops waiting for alerts to be cleared and
/// only needs the user to be away a while longer. Otherwise the update installs when Pinch quits.
public enum QuietInstall {
    public static let awayThreshold: Double = 10 * 60
    /// How long an update waits for Clawd to have nothing to show.
    public static let patience: Double = 24 * 3600
    public static let longAwayThreshold: Double = 30 * 60
    /// A launch this soon after Pinch marked its relaunch for an update is that relaunch.
    public static let relaunchWindow: Double = 120

    public static func isQuiet(userIdleSeconds: Double, hasPendingWork: Bool, waitingFor: Double) -> Bool {
        if waitingFor >= patience { return userIdleSeconds >= longAwayThreshold }
        return userIdleSeconds >= awayThreshold && !hasPendingWork
    }

    /// Events that arrive while Pinch relaunches for an update alert as usual; after any other
    /// launch, what piled up while it was off is caught up without jumps.
    public static func isRelaunchAfterUpdate(markedAt: Date?, now: Date) -> Bool {
        guard let markedAt else { return false }
        let age = now.timeIntervalSince(markedAt)
        return age >= 0 && age < relaunchWindow
    }
}
