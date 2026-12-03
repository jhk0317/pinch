import Foundation
import NotifierCore

/// Pinch's status line in Claude Code's settings (spec §5.11): added only after the user agrees,
/// with the §6.4 backups, chaining and later restoring a status line the user already had. Lives
/// next to the hooks, in the same settings file.
@MainActor
struct StatusLineSetup {
    let paths: AppPaths
    let settingsURL: URL

    init(hooks: HookSetup) {
        paths = hooks.paths
        settingsURL = hooks.settingsURL
    }

    var command: String { StatusLineInstaller.command(for: paths.hookExecutable) }
    var marker: String { HookInstaller.marker(for: paths.hookExecutable) }
    var config: StatusLineConfig { StatusLineConfig.load(from: paths.statusLineConfig) ?? StatusLineConfig() }

    var isInstalled: Bool {
        guard let data = try? SettingsFile(url: settingsURL).read() else { return false }
        return StatusLineInstaller.isInstalled(in: data, command: command)
    }

    /// Returns the backup of the previous settings (nil when there was no file).
    @discardableResult
    func install(preferences: AppPreferences, hooks: HookSetup) throws -> URL? {
        try hooks.refreshHelper()
        let file = SettingsFile(url: settingsURL)
        let wasOurs = isInstalled
        let result = try StatusLineInstaller.install(into: try file.read(), command: command)
        // Reinstalling over our own keeps the status line saved the first time.
        let previous = wasOurs ? config.previous : result.previous
        try write(Self.config(for: preferences, previous: previous))   // before the helper can run
        return try file.write(result.settings, now: Date())
    }

    /// Takes Pinch's status line out (restoring the user's), and forgets the last reading.
    @discardableResult
    func uninstall() throws -> URL? {
        let backup = try Self.remove(from: settingsURL, marker: marker, previous: config.previous)
        try? FileManager.default.removeItem(at: paths.usageFile)
        try? FileManager.default.removeItem(at: paths.statusLineConfig)
        return backup
    }

    /// Removes Pinch's status line from one file; returns the backup, or nil when nothing changed.
    static func remove(from url: URL, marker: String, previous: String?) throws -> URL? {
        let file = SettingsFile(url: url)
        guard let data = try file.read() else { return nil }
        let updated = try StatusLineInstaller.uninstall(from: data, marker: marker, previous: previous)
        guard updated != data else { return nil }
        return try file.write(updated, now: Date())
    }

    /// Keeps the helper's copy of the settings it needs current (labels, thresholds, terminal line).
    func update(preferences: AppPreferences) {
        let wanted = Self.config(for: preferences, previous: config.previous)
        guard wanted != StatusLineConfig.load(from: paths.statusLineConfig) else { return }
        try? write(wanted)
    }

    static func config(for preferences: AppPreferences, previous: String?) -> StatusLineConfig {
        var config = StatusLineConfig(previous: previous)
        config.showInTerminal = preferences.usageInTerminal
        config.sessionLabel = L10n.t("usage.session")
        config.weeklyLabel = L10n.t("usage.weekly")
        config.sessionWarnAt = preferences.sessionThresholds.min()
        config.weeklyWarnAt = preferences.weeklyThresholds.min()
        return config
    }

    private func write(_ config: StatusLineConfig) throws {
        try FileManager.default.createDirectory(at: paths.root, withIntermediateDirectories: true)
        let encoder = JSONEncoder()
        encoder.outputFormatting = [.prettyPrinted, .sortedKeys]
        try encoder.encode(config).write(to: paths.statusLineConfig, options: .atomic)
    }
}
