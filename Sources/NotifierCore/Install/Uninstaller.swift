import Foundation

/// What "Uninstall Pinch…" does, as replaceable steps so the order and the failure rules are testable.
public struct UninstallSteps {
    /// Removes this copy's hooks from one settings file; returns the backup it wrote, if it changed the file.
    public var removeHooks: (URL) throws -> URL?
    public var disableLoginItem: () throws -> Void
    public var resetAutomation: () throws -> Void
    public var deletePreferences: () throws -> Void
    public var deleteData: () throws -> Void
    public var moveAppToTrash: () throws -> Void

    public init(removeHooks: @escaping (URL) throws -> URL?, disableLoginItem: @escaping () throws -> Void,
                resetAutomation: @escaping () throws -> Void, deletePreferences: @escaping () throws -> Void,
                deleteData: @escaping () throws -> Void, moveAppToTrash: @escaping () throws -> Void) {
        self.removeHooks = removeHooks
        self.disableLoginItem = disableLoginItem
        self.resetAutomation = resetAutomation
        self.deletePreferences = deletePreferences
        self.deleteData = deleteData
        self.moveAppToTrash = moveAppToTrash
    }
}

/// The steps after the hooks, in the order they run.
public enum UninstallStep: String, CaseIterable, Sendable {
    case loginItem, automation, preferences, data, app
}

public struct UninstallReport: Equatable, Sendable {
    public struct HookFailure: Equatable, Sendable {
        public var file: URL
        public var message: String

        public init(file: URL, message: String) {
            self.file = file
            self.message = message
        }
    }

    /// Backups of the settings files that changed.
    public var backups: [URL] = []
    /// Set when a settings file couldn't be cleaned; nothing else was removed then.
    public var hookFailure: HookFailure?
    /// Steps that failed and are left for the person to finish by hand.
    public var problems: [UninstallStep] = []

    public var finished: Bool { hookFailure == nil }
}

public enum Uninstaller {
    /// The settings file in use and the default one, once each: hooks may sit in the default file
    /// from before the person pointed Pinch at another one.
    public static func settingsFiles(chosen: URL, standard: URL) -> [URL] {
        let chosen = chosen.standardizedFileURL, standard = standard.standardizedFileURL
        return chosen.path == standard.path ? [standard] : [chosen, standard]
    }

    /// Hooks first: if any file can't be cleaned, stop before deleting the helper they point at.
    /// Every later step runs even when an earlier one fails.
    public static func run(settingsFiles: [URL], steps: UninstallSteps, describe: (Error) -> String) -> UninstallReport {
        var report = UninstallReport()
        for file in settingsFiles {
            do {
                if let backup = try steps.removeHooks(file) { report.backups.append(backup) }
            } catch {
                report.hookFailure = .init(file: file, message: describe(error))
                return report
            }
        }
        let actions: [(UninstallStep, () throws -> Void)] = [
            (.loginItem, steps.disableLoginItem), (.automation, steps.resetAutomation),
            (.preferences, steps.deletePreferences), (.data, steps.deleteData), (.app, steps.moveAppToTrash),
        ]
        for (step, action) in actions {
            do { try action() } catch { report.problems.append(step) }
        }
        return report
    }
}
