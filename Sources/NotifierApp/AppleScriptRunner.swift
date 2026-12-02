import AppKit
import NotifierCore

/// Runs AppleScript in-process. The first call to each app triggers macOS's Automation prompt
/// (NSAppleEventsUsageDescription); a refusal comes back as nil.
@MainActor
enum AppleScriptRunner {
    @discardableResult
    static func run(_ source: String) -> String? {
        var error: NSDictionary?
        let result = NSAppleScript(source: source)?.executeAndReturnError(&error)
        if let error {
            debugLog.info("applescript failed: \(error, privacy: .public)")
            return nil
        }
        return result?.stringValue
    }

    /// Every running copy of an app (there can be more than one: the same app installed twice).
    static func runningCopies(of bundleID: String) -> [RunningCopy] {
        NSRunningApplication.runningApplications(withBundleIdentifier: bundleID).compactMap { app in
            app.bundleURL.map { RunningCopy(pid: app.processIdentifier, path: $0.path) }
        }
    }
}
