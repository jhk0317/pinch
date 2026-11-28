import Foundation

/// A directory of one-event-per-file JSON. Writers are hook processes; the single reader is the app.
/// File names sort in write order: `<ts ns, 20>-<pid, 10>-<seq, 6>.json`.
public struct EventSpool: Sendable {
    public let directory: URL

    public init(directory: URL) {
        self.directory = directory
    }

    public func write(_ event: HookEvent) throws {
        let name = Self.fileName(for: event)
        let data = try JSONEncoder().encode(event)
        let temporary = directory.appendingPathComponent(".tmp-" + name)
        let final = directory.appendingPathComponent(name)
        try data.write(to: temporary)
        guard rename(temporary.path, final.path) == 0 else {
            try? FileManager.default.removeItem(at: temporary)
            throw CocoaError(.fileWriteUnknown)
        }
    }

    /// Reads every complete event in order and deletes it. Undecodable files are deleted and skipped.
    public func drain() throws -> [HookEvent] {
        let names = try FileManager.default.contentsOfDirectory(atPath: directory.path)
            .filter { !$0.hasPrefix(".") && $0.hasSuffix(".json") }
            .sorted()
        var events: [HookEvent] = []
        let decoder = JSONDecoder()
        for name in names {
            let url = directory.appendingPathComponent(name)
            defer { try? FileManager.default.removeItem(at: url) }
            guard let data = try? Data(contentsOf: url),
                  let event = try? decoder.decode(HookEvent.self, from: data)
            else { continue }
            events.append(event)
        }
        return events
    }

    static func fileName(for event: HookEvent) -> String {
        let nanos = Int64((event.ts * 1_000_000_000).rounded())
        return String(format: "%020lld-%010d-%06d.json", nanos, getpid(), Sequence.shared.next())
    }

    /// Per-process counter so two events written in the same nanosecond keep their order.
    final class Sequence: @unchecked Sendable {
        static let shared = Sequence()
        private let lock = NSLock()
        private var value = Int.random(in: 0..<500_000)

        func next() -> Int {
            lock.lock()
            defer { lock.unlock() }
            value = (value + 1) % 1_000_000
            return value
        }
    }
}
