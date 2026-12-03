import Foundation
import Testing
@testable import NotifierCore

// A downloaded update installs and relaunches Pinch when that can't interrupt anything (spec §5.10).

@Test func anUpdateInstallsOnceTheUserIsAwayAndClawdHasNothingToShow() {
    #expect(QuietInstall.isQuiet(userIdleSeconds: 600, hasPendingWork: false, waitingFor: 0))
}

@Test func anUpdateWaitsWhileTheUserIsAtTheKeyboard() {
    #expect(!QuietInstall.isQuiet(userIdleSeconds: 599, hasPendingWork: false, waitingFor: 0))
    #expect(!QuietInstall.isQuiet(userIdleSeconds: 0, hasPendingWork: false, waitingFor: 3 * 86_400))
}

@Test func anUpdateWaitsWhileAnAlertIsShownOrDue() {
    #expect(!QuietInstall.isQuiet(userIdleSeconds: 3600, hasPendingWork: true, waitingFor: 0))
    #expect(!QuietInstall.isQuiet(userIdleSeconds: 3600, hasPendingWork: true, waitingFor: 86_399))
}

@Test func afterADayAnUpdateStopsWaitingForAlertsButStillWaitsForTheUserToBeAway() {
    #expect(QuietInstall.isQuiet(userIdleSeconds: 1800, hasPendingWork: true, waitingFor: 86_400))
    #expect(!QuietInstall.isQuiet(userIdleSeconds: 1799, hasPendingWork: true, waitingFor: 86_400))
}

// Pinch marks its own relaunch for an update, so events that arrived meanwhile still alert.

@Test func aLaunchRightAfterAnUpdateRelaunchCountsAsOne() {
    let now = Date(timeIntervalSince1970: 1_000_000)
    #expect(QuietInstall.isRelaunchAfterUpdate(markedAt: now.addingTimeInterval(-5), now: now))
    #expect(QuietInstall.isRelaunchAfterUpdate(markedAt: now.addingTimeInterval(-119), now: now))
}

@Test func anOldOrMissingRelaunchMarkIsIgnored() {
    let now = Date(timeIntervalSince1970: 1_000_000)
    #expect(!QuietInstall.isRelaunchAfterUpdate(markedAt: nil, now: now))
    #expect(!QuietInstall.isRelaunchAfterUpdate(markedAt: now.addingTimeInterval(-120), now: now))
    #expect(!QuietInstall.isRelaunchAfterUpdate(markedAt: now.addingTimeInterval(60), now: now))
}
