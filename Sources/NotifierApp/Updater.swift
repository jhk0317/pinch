import AppKit
import NotifierCore
import Sparkle

/// Keeps Pinch up to date with Sparkle (spec §5.10). Once a day it reads the appcast published with
/// each GitHub release. Updates are downloaded and verified in the background: the archive's and the
/// feed's EdDSA signatures, and the new app's code signature. They install while the user is away
/// (`QuietInstall`), when the user picks "Restart to Update", or when Pinch quits. The settings and
/// Sparkle's own alert let the user turn checking or installing off.
@MainActor
final class Updater: NSObject, SPUUpdaterDelegate, @preconcurrency SPUStandardUserDriverDelegate {
    /// Set right before Pinch relaunches itself for an update (`QuietInstall.isRelaunchAfterUpdate`).
    static let relaunchMarkKey = "updateRelaunchMarkedAt"
    /// Printed when Sparkle refuses to start, so scripts/smoke-launch.sh can fail the build.
    static let startFailure = "the updater could not start"

    private var controller: SPUStandardUpdaterController!
    /// Installs the downloaded update and relaunches Pinch; kept while the update waits. Sparkle lets
    /// it be called again if a relaunch didn't happen, so it is retried after a pause.
    private var installNow: (() -> Void)?
    private(set) var readyVersion: String?
    private var readySince: Date?
    private var lastInstallAttempt = Date.distantPast
    /// An update Sparkle wants to show but that would otherwise open behind other windows; the menu
    /// offers it until the user looks at it.
    private(set) var waitingUpdate: SUAppcastItem?
    /// Called when a check ends, so Settings can show the new "last checked" time and any choice
    /// made in Sparkle's alert.
    var onCycleFinished: (() -> Void)?

    /// Nil for a build without a feed (a dev or ad-hoc build; scripts/bundle.sh), and when Sparkle
    /// refuses to start (a broken feed URL or key), which is logged instead of alerting the user.
    static func makeIfConfigured() -> Updater? {
        guard Bundle.main.object(forInfoDictionaryKey: "SUFeedURL") != nil else { return nil }
        let updater = Updater()
        do {
            try updater.controller.updater.start()
            return updater
        } catch {
            debugLog.error("\(startFailure, privacy: .public): \(error.localizedDescription, privacy: .public)")
            FileHandle.standardError.write(Data("\(startFailure): \(error.localizedDescription)\n".utf8))
            return nil
        }
    }

    private override init() {
        super.init()
        controller = SPUStandardUpdaterController(startingUpdater: false, updaterDelegate: self, userDriverDelegate: self)
    }

    var updater: SPUUpdater { controller.updater }

    /// "Check for Updates…": a menu-bar app has to come forward for Sparkle's window to show in front.
    func checkForUpdates() {
        NSApp.bringPinchForward()
        controller.checkForUpdates(nil)
    }

    /// Called every tick. Installs a waiting update on its own only while the user lets updates
    /// install automatically.
    func installIfQuiet(userIdleSeconds: Double, hasPendingWork: Bool, blocked: Bool, now: Date = Date()) {
        guard installNow != nil, !blocked, updater.automaticallyDownloadsUpdates,
              QuietInstall.isQuiet(userIdleSeconds: userIdleSeconds, hasPendingWork: hasPendingWork,
                                   waitingFor: now.timeIntervalSince(readySince ?? now))
        else { return }
        install(now: now)
    }

    /// "Restart to Update".
    func installNowFromMenu() {
        install(now: Date())
    }

    private func install(now: Date) {
        guard let installNow, now.timeIntervalSince(lastInstallAttempt) >= 60 else { return }
        lastInstallAttempt = now
        debugLog.info("installing update \(self.readyVersion ?? "?", privacy: .public) and relaunching")
        UserDefaults.standard.set(now, forKey: Self.relaunchMarkKey)
        installNow()
    }

    /// Whether this launch is Pinch coming back from installing an update. Clears the mark.
    static func takeRelaunchMark(now: Date = Date()) -> Bool {
        let mark = UserDefaults.standard.object(forKey: relaunchMarkKey) as? Date
        UserDefaults.standard.removeObject(forKey: relaunchMarkKey)
        return QuietInstall.isRelaunchAfterUpdate(markedAt: mark, now: now)
    }

    // MARK: SPUUpdaterDelegate

    /// Taking over the install pauses Sparkle's checks until the update is installed; the patience
    /// in `QuietInstall` and the menu item keep that pause short.
    func updater(_ updater: SPUUpdater, willInstallUpdateOnQuit item: SUAppcastItem, immediateInstallationBlock immediateInstallHandler: @escaping () -> Void) -> Bool {
        debugLog.info("update \(item.displayVersionString, privacy: .public) is ready; waiting for a quiet moment or quit")
        if readyVersion != item.displayVersionString { readySince = Date() }
        readyVersion = item.displayVersionString
        installNow = immediateInstallHandler
        return true
    }

    func updater(_ updater: SPUUpdater, didFinishUpdateCycleFor updateCheck: SPUUpdateCheck, error: (any Error)?) {
        onCycleFinished?()
    }

    // MARK: SPUStandardUserDriverDelegate (gentle reminders for an app without a Dock icon). Not
    // marked for the main actor, but Sparkle's standard user driver calls it on the main thread.

    var supportsGentleScheduledUpdateReminders: Bool { true }

    func standardUserDriverWillHandleShowingUpdate(_ handleShowingUpdate: Bool, forUpdate update: SUAppcastItem, state: SPUUserUpdateState) {
        guard !state.userInitiated else { return }
        waitingUpdate = update
    }

    func standardUserDriverDidReceiveUserAttention(forUpdate update: SUAppcastItem) {
        waitingUpdate = nil
    }

    func standardUserDriverWillFinishUpdateSession() {
        waitingUpdate = nil
    }
}
