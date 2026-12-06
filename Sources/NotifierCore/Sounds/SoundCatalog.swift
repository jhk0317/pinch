import Foundation

public struct SoundOption: Equatable, Sendable {
    public let id: String
    /// Localizable.strings key for the display name.
    public var nameKey: String { "sound.\(id)" }
}

/// The ten approved sounds (spec §5.6). Files live at `<Sounds>/<id>/{done,wait}-<n>.caf`,
/// rendered by tools/sounds; playback picks one variant at random.
public enum SoundCatalog {
    public static let all: [SoundOption] = [
        "babble", "thock", "marble", "clicky", "typewriter", "chip", "kalimba", "drop", "knock", "pen",
    ].map { SoundOption(id: $0) }
    public static let defaultID = "babble"
    static let fileExtension = "caf"

    public static func option(for id: String) -> SoundOption? {
        all.first { $0.id == id }
    }

    public static func variants(id: String, kind: AlertKind, in soundsDirectory: URL) -> [URL] {
        let prefix = (kind == .done ? "done" : "wait") + "-"
        let directory = soundsDirectory.appendingPathComponent(id, isDirectory: true)
        let names = (try? FileManager.default.contentsOfDirectory(atPath: directory.path)) ?? []
        return names
            .filter { $0.hasPrefix(prefix) && $0.hasSuffix("." + fileExtension) }
            .sorted()
            .map { directory.appendingPathComponent($0) }
    }
}
