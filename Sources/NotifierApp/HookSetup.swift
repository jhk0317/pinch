import CryptoKit
import Foundation
import NotifierCore

/// Puts the hook helper in a stable place and adds/removes our entries in Claude Code's
/// settings.json (spec §6.4). `NOTIFIER_CLAUDE_SETTINGS` points it at another file for testing.
@MainActor
struct HookSetup {
    static let settingsOverrideKey = "NOTIFIER_CLAUDE_SETTINGS"

    let paths: AppPaths
    let bundledHelper: URL
    let settingsURL: URL

    /// Settings file: `NOTIFIER_CLAUDE_SETTINGS` (tests) > the user's choice (CLAUDE_CONFIG_DIR) > `~/.claude/settings.json`.
    init(paths: AppPaths, customSettingsPath: String? = nil, environment: [String: String] = ProcessInfo.processInfo.environment) {
        self.paths = paths
        bundledHelper = Bundle.main.bundleURL.appendingPathComponent("Contents/Helpers/notifier-hook")
        if let override = environment[Self.settingsOverrideKey], !override.isEmpty {
            settingsURL = URL(fileURLWithPath: override)
        } else if let custom = customSettingsPath, !custom.isEmpty {
            settingsURL = URL(fileURLWithPath: custom)
        } else {
            settingsURL = Self.standardSettingsURL
        }
        usesTestOverride = !(environment[Self.settingsOverrideKey] ?? "").isEmpty
    }

    static var standardSettingsURL: URL {
        FileManager.default.homeDirectoryForCurrentUser.appendingPathComponent(".claude/settings.json")
    }

    /// Set when `NOTIFIER_CLAUDE_SETTINGS` points at a test file.
    let usesTestOverride: Bool

    var command: String { HookInstaller.command(for: paths.hookExecutable) }
    /// Finds this copy's entries only, so uninstalling a dev build leaves the real app's hooks alone.
    var helperMarker: String { HookInstaller.marker(for: paths.hookExecutable) }

    /// Settings files "Uninstall" cleans: the one in use and the default one. With the test override,
    /// only that file, so a dev copy never touches the real settings.
    var uninstallFiles: [URL] {
        usesTestOverride ? [settingsURL] : Uninstaller.settingsFiles(chosen: settingsURL, standard: Self.standardSettingsURL)
    }

    /// Copies the bundled helper to `<root>/bin/notifier-hook` when it differs, so app updates
    /// reach the hooks and moving the app never breaks them.
    func refreshHelper() throws {
        let fm = FileManager.default
        guard fm.fileExists(atPath: bundledHelper.path) else { return }
        let bundled = try Data(contentsOf: bundledHelper)
        if let installed = try? Data(contentsOf: paths.hookExecutable),
           SHA256.hash(data: installed) == SHA256.hash(data: bundled) { return }
        try fm.createDirectory(at: paths.bin, withIntermediateDirectories: true)
        let temporary = paths.bin.appendingPathComponent(".notifier-hook.tmp-\(UUID().uuidString)")
        try bundled.write(to: temporary)
        try fm.setAttributes([.posixPermissions: 0o755], ofItemAtPath: temporary.path)
        removexattr(temporary.path, "com.apple.quarantine", 0)
        guard rename(temporary.path, paths.hookExecutable.path) == 0 else {
            try? fm.removeItem(at: temporary)
            throw CocoaError(.fileWriteUnknown)
        }
    }

    var isInstalled: Bool {
        guard let data = try? SettingsFile(url: settingsURL).read() else { return false }
        return HookInstaller.isInstalled(in: data, command: command)
    }

    /// Returns the backup of the previous settings (nil when there was no file).
    @discardableResult
    func install() throws -> URL? {
        try refreshHelper()
        let file = SettingsFile(url: settingsURL)
        let updated = try HookInstaller.install(into: try file.read(), command: command)
        return try file.write(updated, now: Date())
    }

    @discardableResult
    func uninstall() throws -> URL? {
        try Self.removeHooks(from: settingsURL, marker: helperMarker)
    }

    /// Removes the entries containing `marker`; returns the backup, or nil when nothing changed.
    static func removeHooks(from url: URL, marker: String) throws -> URL? {
        let file = SettingsFile(url: url)
        guard let data = try file.read() else { return nil }
        let updated = try HookInstaller.uninstall(from: data, marker: marker)
        guard updated != data else { return nil }
        return try file.write(updated, now: Date())
    }

    /// Rewrites this copy's hooks when they use an older command form (early builds ran the helper unguarded).
    /// Returns the backup when it changed the file.
    @discardableResult
    func upgradeIfNeeded() throws -> URL? {
        guard let data = try SettingsFile(url: settingsURL).read(),
              HookInstaller.needsUpgrade(in: data, helper: paths.hookExecutable) else { return nil }
        return try install()
    }

    static func message(for error: Error) -> String {
        switch error {
        case InstallerError.invalidJSON: return L10n.t("error.invalidJSON")
        case let InstallerError.unexpectedShape(key): return L10n.f("error.shape", key)
        default: return L10n.f("error.generic", error.localizedDescription)
        }
    }
}
