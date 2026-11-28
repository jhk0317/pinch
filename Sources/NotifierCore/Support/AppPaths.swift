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
}
