import Foundation

/// Whether Codex will run Pinch's hooks. It skips a hook until the person trusts it (`/hooks`).
public enum CodexTrust: String, Codable, Equatable, Sendable {
    case trusted, untrusted, disabled
    /// Codex didn't answer, or doesn't list the hooks.
    case unknown
}

/// Asks the person's own Codex, over its app server, how much of the plan is used and whether Pinch's hooks are
/// trusted. No model runs and Pinch reads no credentials. It takes about a second.
public enum CodexServer {
    public struct Reply: Equatable, Sendable {
        public var usage: UsageReading?
        public var trust: CodexTrust
        public init(usage: UsageReading?, trust: CodexTrust) {
            self.usage = usage
            self.trust = trust
        }
    }

    public static let timeout: TimeInterval = 15
    static let hooksID = 2, usageID = 3

    static func requests(version: String) -> String {
        let messages: [[String: Any]] = [
            ["id": 1, "method": "initialize", "params": ["clientInfo": ["name": "pinch", "version": version]]],
            ["method": "initialized"],
            ["id": hooksID, "method": "hooks/list", "params": ["cwds": ["/"]]],
            ["id": usageID, "method": "account/rateLimits/read"],
        ]
        return messages.compactMap { try? JSONSerialization.data(withJSONObject: $0, options: .sortedKeys) }
            .map { String(decoding: $0, as: UTF8.self) + "\n" }.joined()
    }

    /// The windows are told apart by their length: up to a day is the session, longer is the week.
    public static func parseUsage(_ message: [String: Any], now: Date) -> UsageReading? {
        guard let result = message["result"] as? [String: Any], let limits = result["rateLimits"] as? [String: Any] else { return nil }
        var session: UsageWindow?, weekly: UsageWindow?
        for key in ["primary", "secondary"] {
            guard let window = limits[key] as? [String: Any],
                  let used = (window["usedPercent"] as? NSNumber)?.doubleValue,
                  let minutes = (window["windowDurationMins"] as? NSNumber)?.doubleValue,
                  let resets = (window["resetsAt"] as? NSNumber)?.doubleValue else { continue }
            let parsed = UsageWindow(usedPercentage: min(max(used, 0), 1000), resetsAt: Date(timeIntervalSince1970: resets))
            if minutes <= 24 * 60 { session = session ?? parsed } else { weekly = weekly ?? parsed }
        }
        guard session != nil || weekly != nil else { return nil }
        return UsageReading(session: session, weekly: weekly, observedAt: now)
    }

    public static func parseTrust(_ message: [String: Any], command: String) -> CodexTrust {
        guard let result = message["result"] as? [String: Any], let data = result["data"] as? [[String: Any]] else { return .unknown }
        let ours = data.flatMap { $0["hooks"] as? [[String: Any]] ?? [] }.filter { $0["command"] as? String == command }
        guard !ours.isEmpty else { return .unknown }
        if ours.contains(where: { !["trusted", "managed"].contains($0["trustStatus"] as? String ?? "") }) { return .untrusted }
        return ours.contains { $0["enabled"] as? Bool == false } ? .disabled : .trusted
    }

    /// nil when Codex couldn't be run or didn't answer in time.
    public static func query(executable: String, path: String, codexHome: String?, command: String, version: String,
                             timeout: TimeInterval = CodexServer.timeout) async -> Reply? {
        await withCheckedContinuation { continuation in
            DispatchQueue.global(qos: .utility).async {
                continuation.resume(returning: run(executable: executable, path: path, codexHome: codexHome, command: command,
                                                   version: version, timeout: timeout))
            }
        }
    }

    private static func run(executable: String, path: String, codexHome: String?, command: String, version: String,
                            timeout: TimeInterval) -> Reply? {
        let process = Process(), input = Pipe(), output = Pipe()
        process.executableURL = URL(fileURLWithPath: executable)
        process.arguments = ["app-server"]
        var environment = ProcessInfo.processInfo.environment
        environment["PATH"] = path
        environment["CODEX_HOME"] = codexHome
        process.environment = environment
        process.currentDirectoryURL = URL(fileURLWithPath: "/")
        process.standardInput = input
        process.standardOutput = output
        process.standardError = FileHandle.nullDevice
        // A Codex that exits before reading must not take Pinch down with SIGPIPE.
        _ = fcntl(input.fileHandleForWriting.fileDescriptor, F_SETNOSIGPIPE, 1)
        guard (try? process.run()) != nil else { return nil }
        defer {
            try? input.fileHandleForWriting.close()
            process.terminate()
            let limit = Date().addingTimeInterval(1)
            while process.isRunning && Date() < limit { usleep(20_000) }
            if process.isRunning { kill(process.processIdentifier, SIGKILL) }
        }
        try? input.fileHandleForWriting.write(contentsOf: Data(requests(version: version).utf8))

        let descriptor = output.fileHandleForReading.fileDescriptor
        let deadline = Date().addingTimeInterval(timeout)
        var pending = Data(), chunk = [UInt8](repeating: 0, count: 65_536)
        var usage: UsageReading?, trust = CodexTrust.unknown, answered: Set<Int> = []
        while answered.count < 2 {
            let left = Int32(deadline.timeIntervalSinceNow * 1000)
            guard left > 0 else { break }
            var poller = pollfd(fd: descriptor, events: Int16(POLLIN), revents: 0)
            let ready = poll(&poller, 1, left)
            if ready < 0, errno == EINTR { continue }
            guard ready > 0 else { break }
            let count = read(descriptor, &chunk, chunk.count)
            guard count > 0 else { break }
            pending.append(chunk, count: count)
            while let end = pending.firstIndex(of: 0x0A) {
                let line = pending[pending.startIndex ..< end]
                pending = Data(pending[pending.index(after: end)...])
                guard let message = try? JSONSerialization.jsonObject(with: line) as? [String: Any],
                      message["method"] == nil, let id = (message["id"] as? NSNumber)?.intValue else { continue }
                if id == hooksID { trust = parseTrust(message, command: command) }
                if id == usageID { usage = parseUsage(message, now: Date()) }
                if id == hooksID || id == usageID { answered.insert(id) }
            }
        }
        return answered.isEmpty ? nil : Reply(usage: usage, trust: trust)
    }
}
