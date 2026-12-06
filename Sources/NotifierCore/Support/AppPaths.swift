import Foundation

/// Layout of the data root shared by the app and the hook helper:
/// `<root>/events/` (spool), `<root>/bin/notifier-hook`, `<root>/state.json`.
public struct AppPaths: Equatable, Sendable {
    public static let rootOverrideKey = "NOTIFIER_ROOT"

    public let root: URL

    public init(root: URL) {
        self.root = root
    }

    /// The helper lives at `<root>/bin/notifier-hook`, so it can find the spool without any config.
    public init(helperExecutable: URL) {
        self.root = helperExecutable.deletingLastPathComponent().deletingLastPathComponent()
    }

    /// The data folder a hook helper writes to. A helper installed in a data folder (`<root>/bin/`)
    /// always writes there: `NOTIFIER_ROOT` can leak into a long-lived terminal (a dev test once
    /// opened iTerm with it) and must not send a real session's events elsewhere. The override only
    /// steers a helper run from outside a data folder, such as a build folder in tests.
    public static func forHelper(executable: URL, environment: [String: String]) -> AppPaths {
        let installed = executable.deletingLastPathComponent().lastPathComponent == "bin"
        if !installed, let override = environment[rootOverrideKey], !override.isEmpty {
            return AppPaths(root: URL(fileURLWithPath: override, isDirectory: true))
        }
        return AppPaths(helperExecutable: executable)
    }

    public static func `default`(appName: String, environment: [String: String]) -> AppPaths {
        if let override = environment[rootOverrideKey], !override.isEmpty {
            return AppPaths(root: URL(fileURLWithPath: override, isDirectory: true))
        }
        let support = FileManager.default.urls(for: .applicationSupportDirectory, in: .userDomainMask)[0]
        return AppPaths(root: support.appendingPathComponent(appName, isDirectory: true))
    }

    public var events: URL { root.appendingPathComponent("events", isDirectory: true) }
    public var bin: URL { root.appendingPathComponent("bin", isDirectory: true) }
    public var hookExecutable: URL { bin.appendingPathComponent("notifier-hook") }
    public var stateFile: URL { root.appendingPathComponent("state.json") }
    /// Held while the app runs, so a second copy refuses to start.
    public var lockFile: URL { root.appendingPathComponent(".lock") }
    /// The latest usage the status line saw (spec §5.11), written by the helper.
    public var usageFile: URL { root.appendingPathComponent("usage.json") }
    /// What the app tells the helper's status line mode, including the status line it replaced.
    public var statusLineConfig: URL { root.appendingPathComponent("statusline.json") }

    /// Deletes what Pinch writes under `root`, then `root` itself only if nothing else is left in it.
    /// It never removes anything else, whatever `root` points at (NOTIFIER_ROOT, an odd app name).
    public func removeOwnedItems() throws {
        let fm = FileManager.default
        for item in [bin, events, stateFile, lockFile, usageFile, statusLineConfig] where fm.fileExists(atPath: item.path) {
            try fm.removeItem(at: item)
        }
        if let left = try? fm.contentsOfDirectory(atPath: root.path), left.isEmpty {
            try fm.removeItem(at: root)
        }
    }
}
