import AppKit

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

    static func isRunning(_ bundleID: String) -> Bool {
        !NSRunningApplication.runningApplications(withBundleIdentifier: bundleID).isEmpty
    }

    static var frontmostBundleID: String? {
        NSWorkspace.shared.frontmostApplication?.bundleIdentifier
    }
}
