import Foundation

/// What survives an app restart: known sessions and unacknowledged lines.
public struct Snapshot: Codable, Equatable, Sendable {
    public var store: SessionStore
    public var attention: AttentionCenter
    /// When the last hook event of any kind arrived: proof that the hooks work.
    public var lastEventAt: Date?
    /// Which usage thresholds already alerted (spec §5.11). Absent in files from before 0.3.0.
    public var usage: UsageMonitor

    public init(store: SessionStore, attention: AttentionCenter, lastEventAt: Date? = nil, usage: UsageMonitor = UsageMonitor()) {
        self.store = store
        self.attention = attention
        self.lastEventAt = lastEventAt
        self.usage = usage
    }

    public init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        store = try c.decode(SessionStore.self, forKey: .store)
        attention = try c.decode(AttentionCenter.self, forKey: .attention)
        lastEventAt = try c.decodeIfPresent(Date.self, forKey: .lastEventAt)
        usage = try c.decodeIfPresent(UsageMonitor.self, forKey: .usage) ?? UsageMonitor()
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
