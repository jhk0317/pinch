import Foundation
import Testing
@testable import NotifierCore

// The shared vectors (see VectorSupport.swift and testdata/vectors/README.md), one test per file.

@Test func usageVectors() throws {
    try Vectors.check("usage.json") { input in
        switch input["fn"] as? String {
        case "parse":
            guard let raw = input["statusLine"] else { throw VectorError.badInput("statusLine") }
            return V.json(UsageReading.parse(statusLineInput: try V.data(raw), now: try V.date(input["now"])))
        case "merge":
            guard let fresh = try V.reading(input["fresh"]) else { throw VectorError.badInput("fresh") }
            return V.json(fresh.merged(into: try V.reading(input["saved"]), now: try V.date(input["now"])))
        case "current":
            guard let reading = try V.reading(input["reading"]) else { throw VectorError.badInput("reading") }
            return V.json(reading.current(now: try V.date(input["now"])))
        case "level":
            let percent = (input["percent"] as? NSNumber)?.doubleValue ?? .nan
            return "\(UsageLevel.level(percent, thresholds: try V.ints(input["thresholds"])))"
        case "menuBar":
            guard let mode = UsageMenuBarMode(rawValue: input["mode"] as? String ?? "") else { throw VectorError.badInput("mode") }
            let shown = UsageDisplay.menuBar(try V.reading(input["reading"]), sessionThresholds: try V.ints(input["session"]),
                                             weeklyThresholds: try V.ints(input["weekly"]), mode: mode, now: try V.date(input["now"]))
            return shown.map { ["weekly": $0.weekly, "percent": $0.percent, "level": "\($0.level)"] }
        case "normalized":
            return UsageThresholds.normalized(try V.ints(input["values"]))
        case let op:
            throw VectorError.unknownOp(op ?? "nil")
        }
    }
}

@Test func usageMonitorVectors() throws {
    try Vectors.check("usage-monitor.json") { input in
        switch input["fn"] as? String {
        case "scenario":
            let session = try V.ints(input["session"]), weekly = try V.ints(input["weekly"])
            var monitor = UsageMonitor()
            var results: [Any] = []
            for case let step as [String: Any] in input["steps"] as? [Any] ?? [] {
                if let observed = try V.reading(step["observe"]) {
                    results.append(monitor.observe(observed, session: session, weekly: weekly).map(V.json))
                } else if let tick = step["tick"] as? [String: Any] {
                    results.append(monitor.tick(now: try V.date(tick["now"]), limitBack: tick["limitBack"] as? Bool ?? false).map(V.json))
                } else {
                    throw VectorError.badInput("step")
                }
            }
            return results
        case "commands":
            let notices = try (input["notices"] as? [Any] ?? []).map(V.notice)
            let prefs = try V.decode(AppPreferences.self, input["prefs"])
            return UsageMonitor.commands(for: notices, prefs: prefs, now: try V.date(input["now"]),
                                         sharing: input["sharing"] as? Bool ?? false).map(V.json)
        case let op:
            throw VectorError.unknownOp(op ?? "nil")
        }
    }
}

@Test func statusLineVectors() throws {
    try Vectors.check("statusline.json") { input in
        switch input["fn"] as? String {
        case "render":
            guard let reading = try V.reading(input["reading"]) else { throw VectorError.badInput("reading") }
            let config = try V.decode(StatusLineConfig.self, input["config"])
            return StatusLineText.render(reading, config: config, now: try V.date(input["now"]))
        case "compose":
            return StatusLineText.compose(previous: input["previous"] as? String, ours: input["ours"] as? String,
                                          append: input["append"] as? Bool ?? false)
        case "config":
            return try V.object(V.decode(StatusLineConfig.self, input["json"]))
        case let op:
            throw VectorError.unknownOp(op ?? "nil")
        }
    }
}

@Test func hookPayloadVectors() throws {
    try Vectors.check("hook-payload.json") { input in
        switch input["fn"] as? String {
        case "make":
            guard let payload = input["payload"] else { throw VectorError.badInput("payload") }
            do {
                let event = try HookPayload.makeEvent(
                    payload: try V.data(payload), environment: input["env"] as? [String: String] ?? [:],
                    claudePID: (input["claudePID"] as? NSNumber).map { Int32(truncating: $0) },
                    tty: input["tty"] as? String, now: try V.date(input["now"]))
                return try V.object(event)
            } catch let error as HookPayloadError {
                switch error {
                case .notJSON: return ["error": "notJSON"]
                case let .missingField(field): return ["error": "missingField:\(field)"]
                }
            }
        case "decode":
            return try V.object(V.decode(HookEvent.self, input["json"]))
        case "interactive":
            return Interactivity.isInteractive(try V.decode(Origin.self, input["origin"]))
        case let op:
            throw VectorError.unknownOp(op ?? "nil")
        }
    }
}
