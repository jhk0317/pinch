import Foundation

/// What survives an app restart: known sessions and unacknowledged lines.
public struct Snapshot: Codable, Equatable, Sendable {
    public var store: SessionStore
    public var attention: AttentionCenter

    public init(store: SessionStore, attention: AttentionCenter) {
        self.store = store
        self.attention = attention
    }

    /// nil for a missing or unreadable file; the app then starts fresh.
    public static func load(from url: URL) -> Snapshot? {
        guard let data = try? Data(contentsOf: url) else { return nil }
        return try? JSONDecoder().decode(Snapshot.self, from: data)
    }

    public func save(to url: URL) throws {
        try JSONEncoder().encode(self).write(to: url, options: .atomic)
    }
}
