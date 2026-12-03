import Foundation
import NotifierCore

/// Pinch's status line in Claude Code's settings (spec §5.11): added only after the user agrees,
/// with the §6.4 backups. A status line the user already had travels inside Pinch's command (see
/// `StatusLineInstaller`), so each settings file keeps its own and gets it back on removal.
@MainActor
struct StatusLineSetup {
    let paths: AppPaths
    let settingsURL: URL

    init(hooks: HookSetup) {
        paths = hooks.paths
        settingsURL = hooks.settingsURL
    }

    var marker: String { HookInstaller.marker(for: paths.hookExecutable) }

    var isInstalled: Bool {
        guard let data = try? SettingsFile(url: settingsURL).read() else { return false }
        return StatusLineInstaller.isInstalled(in: data, marker: marker)
    }

    /// Pinch's status line runs one the user had before it.
    var chainsAnother: Bool {
        guard let data = try? SettingsFile(url: settingsURL).read() else { return false }
        return StatusLineInstaller.previous(in: data) != nil
    }

    /// Returns the backup of the previous settings (nil when there was no file).
    @discardableResult
    func install(preferences: AppPreferences, hooks: HookSetup) throws -> URL? {
        try hooks.refreshHelper()
        update(preferences: preferences)   // the helper's settings exist before it first runs
        let file = SettingsFile(url: settingsURL)
        let updated = try StatusLineInstaller.install(into: try file.read(), helper: paths.hookExecutable)
        return try file.write(updated, now: Date())
    }

    /// Takes Pinch's status line out (putting the user's back), and forgets the last reading.
    @discardableResult
    func uninstall() throws -> URL? {
        let backup = try Self.remove(from: settingsURL, marker: marker)
        try? FileManager.default.removeItem(at: paths.usageFile)
        try? FileManager.default.removeItem(at: paths.statusLineConfig)
        return backup
    }

    /// Removes this copy's status line from one file; returns the backup, or nil when nothing changed.
    static func remove(from url: URL, marker: String) throws -> URL? {
        let file = SettingsFile(url: url)
        guard let data = try file.read() else { return nil }
        let updated = try StatusLineInstaller.uninstall(from: data, marker: marker)
        guard updated != data else { return nil }
        return try file.write(updated, now: Date())
    }

    /// Keeps the helper's copy of the settings it needs current (labels, thresholds, terminal line).
    func update(preferences: AppPreferences) {
        let wanted = Self.config(for: preferences)
        guard wanted != StatusLineConfig.load(from: paths.statusLineConfig) else { return }
        try? FileManager.default.createDirectory(at: paths.root, withIntermediateDirectories: true)
        let encoder = JSONEncoder()
        encoder.outputFormatting = [.prettyPrinted, .sortedKeys]
        try? encoder.encode(wanted).write(to: paths.statusLineConfig, options: .atomic)
    }

    static func config(for preferences: AppPreferences) -> StatusLineConfig {
        var config = StatusLineConfig()
        config.showInTerminal = preferences.usageInTerminal
        config.appendToPrevious = preferences.usageUnderOwnLine
        config.sessionLabel = L10n.t("usage.session")
        config.weeklyLabel = L10n.t("usage.weekly")
        config.sessionWarnAt = preferences.sessionThresholds.min()
        config.weeklyWarnAt = preferences.weeklyThresholds.min()
        return config
    }
}
