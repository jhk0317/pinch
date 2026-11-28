import Foundation

/// Reads and writes a settings file safely: follows symlinks (dotfiles setups), backs up the old
/// content next to the real file, writes atomically, and keeps the file's permissions.
public struct SettingsFile: Sendable {
    public let url: URL

    public init(url: URL) {
        self.url = url
    }

    var target: URL { url.resolvingSymlinksInPath() }

    public func read() throws -> Data? {
        let target = target
        guard FileManager.default.fileExists(atPath: target.path) else { return nil }
        return try Data(contentsOf: target)
    }

    /// Returns the backup of the previous content, or nil when there was no file.
    @discardableResult
    public func write(_ data: Data, now: Date) throws -> URL? {
        let fm = FileManager.default
        let target = target
        let directory = target.deletingLastPathComponent()
        var permissions = 0o644
        var backup: URL?
        if fm.fileExists(atPath: target.path) {
            permissions = (try fm.attributesOfItem(atPath: target.path)[.posixPermissions] as? Int) ?? permissions
            let url = uniqueBackupURL(for: target, now: now)
            try fm.copyItem(at: target, to: url)
            backup = url
        } else {
            try fm.createDirectory(at: directory, withIntermediateDirectories: true)
        }
        let temporary = directory.appendingPathComponent(".\(target.lastPathComponent).tmp-\(UUID().uuidString)")
        try data.write(to: temporary, options: .withoutOverwriting)
        try fm.setAttributes([.posixPermissions: permissions], ofItemAtPath: temporary.path)
        guard rename(temporary.path, target.path) == 0 else {
            try? fm.removeItem(at: temporary)
            throw CocoaError(.fileWriteUnknown)
        }
        return backup
    }

    private func uniqueBackupURL(for target: URL, now: Date) -> URL {
        let formatter = DateFormatter()
        formatter.locale = Locale(identifier: "en_US_POSIX")
        formatter.dateFormat = "yyyyMMdd-HHmmss"
        let base = "\(target.lastPathComponent).bak-\(formatter.string(from: now))"
        let directory = target.deletingLastPathComponent()
        var candidate = directory.appendingPathComponent(base)
        var counter = 2
        while FileManager.default.fileExists(atPath: candidate.path) {
            candidate = directory.appendingPathComponent("\(base)-\(counter)")
            counter += 1
        }
        return candidate
    }
}
