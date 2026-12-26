import CryptoKit
import Foundation
import NotifierCore

/// Puts the hook helper in a stable place and adds/removes our entries in Claude Code's
/// settings.json (spec §6.4). `NOTIFIER_CLAUDE_SETTINGS` points it at another file for testing.
@MainActor
struct HookSetup {
    static let settingsOverrideKey = "NOTIFIER_CLAUDE_SETTINGS"

    static let codexHomeOverrideKey = "NOTIFIER_CODEX_HOME"

    var agent = Agent.claude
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

    /// Codex's hooks: `hooks.json` in `NOTIFIER_CODEX_HOME` (tests) > the user's choice (CODEX_HOME) > `~/.codex`.
    init(paths: AppPaths, codexHome: String?, environment: [String: String] = ProcessInfo.processInfo.environment) {
        agent = .codex
        self.paths = paths
        bundledHelper = Bundle.main.bundleURL.appendingPathComponent("Contents/Helpers/notifier-hook")
        let override = environment[Self.codexHomeOverrideKey].flatMap { $0.isEmpty ? nil : $0 }
        usesTestOverride = override != nil
        settingsURL = URL(fileURLWithPath: CodexConfig.home(custom: override ?? codexHome, userHome: FileManager.default.homeDirectoryForCurrentUser.path))
            .appendingPathComponent("hooks.json")
    }

    /// The tool looks installed: its folder is there, or its program is in one of the usual places.
    var toolFound: Bool {
        let files = FileManager.default
        if files.fileExists(atPath: settingsURL.deletingLastPathComponent().path) { return true }
        return (agent == .codex ? CodexFinder.places : ClaudeFinder.places).contains { files.isExecutableFile(atPath: $0) }
    }

    static var standardSettingsURL: URL {
        FileManager.default.homeDirectoryForCurrentUser.appendingPathComponent(".claude/settings.json")
    }

    /// Set when `NOTIFIER_CLAUDE_SETTINGS` points at a test file.
    let usesTestOverride: Bool

    var command: String { HookInstaller.command(for: paths.hookExecutable, agent: agent) }
    /// Finds this copy's entries only, so uninstalling a dev build leaves the real app's hooks alone.
    var helperMarker: String { HookInstaller.marker(for: paths.hookExecutable) }

    /// Settings files "Uninstall" cleans: the one in use and the default one. With the test override,
    /// only that file, so a dev copy never touches the real settings.
    var uninstallFiles: [URL] {
        if usesTestOverride { return [settingsURL] }
        let standard = agent == .codex ? HookSetup(paths: paths, codexHome: nil).settingsURL : Self.standardSettingsURL
        return Uninstaller.settingsFiles(chosen: settingsURL, standard: standard)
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
        return HookInstaller.isInstalled(in: data, command: command, agent: agent)
    }

    /// Returns the backup of the previous settings (nil when there was no file).
    @discardableResult
    func install() throws -> URL? {
        try refreshHelper()
        let file = SettingsFile(url: settingsURL)
        let updated = try HookInstaller.install(into: try file.read(), command: command, agent: agent)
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
        guard agent == .claude, let data = try SettingsFile(url: settingsURL).read(),   // Codex's form never changes
              HookInstaller.needsUpgrade(in: data, helper: paths.hookExecutable) else { return nil }
        return try install()
    }

    static func message(for error: Error) -> String { message(for: error, .claude) }

    static func message(for error: Error, _ agent: Agent) -> String {
        switch error {
        case InstallerError.invalidJSON: return L10n.t("error.invalidJSON", agent)
        case let InstallerError.unexpectedShape(key): return L10n.f(L10n.key("error.shape", agent), key)
        default: return L10n.f("error.generic", error.localizedDescription)
        }
    }
}
