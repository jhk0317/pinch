import AppKit
import NotifierCore

@MainActor
final class AppDelegate: NSObject, NSApplicationDelegate {
    private var model: AppModel?
    private var lock: InstanceLock?

    func applicationDidFinishLaunching(_ notification: Notification) {
        let model = AppModel()
        guard let lock = InstanceLock.acquire(at: model.paths.root.appendingPathComponent(".lock")) else {
            let alert = NSAlert()
            alert.messageText = L10n.f("alert.alreadyRunning", model.appName)
            alert.runModal()
            NSApp.terminate(nil)
            return
        }
        self.lock = lock
        self.model = model
        model.start()
    }

    func applicationWillTerminate(_ notification: Notification) {
        model?.saveNow()
    }
}
