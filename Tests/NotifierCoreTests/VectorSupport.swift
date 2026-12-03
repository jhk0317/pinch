import Foundation
import Testing
@testable import NotifierCore

/// Shared test vectors (Windows spec §6.5): `testdata/vectors/*.json` hold inputs and expected results
/// that this suite and the C# suite (windows/tests) both check, so the two ports can't drift apart.
/// Swift is the reference: `PINCH_UPDATE_VECTORS=1 swift test --filter Vector` rewrites `expected`.
enum Vectors {
    static let directory = URL(fileURLWithPath: #filePath)
        .deletingLastPathComponent().deletingLastPathComponent().deletingLastPathComponent()
        .appendingPathComponent("testdata/vectors")

    static var updating: Bool { ProcessInfo.processInfo.environment["PINCH_UPDATE_VECTORS"] == "1" }

    /// Runs every Mac case of `file` through `run` and compares (or, updating, records) the result.
    /// A case whose input names another platform belongs to the C# suite alone.
    static func check(_ file: String, run: ([String: Any]) throws -> Any?) throws {
        let url = directory.appendingPathComponent(file)
        guard var root = try JSONSerialization.jsonObject(with: Data(contentsOf: url)) as? [String: Any],
              var cases = root["cases"] as? [[String: Any]] else {
            Issue.record("\(file): not a vector file")
            return
        }
        #expect(!cases.isEmpty, "\(file) has no cases")
        var names = Set<String>()
        for index in cases.indices {
            let name = cases[index]["name"] as? String ?? "#\(index)"
            #expect(names.insert(name).inserted, "\(file): duplicate case name \(name)")
            guard let input = cases[index]["input"] as? [String: Any] else {
                Issue.record("\(file) › \(name): no input")
                continue
            }
            if let platform = input["platform"] as? String, platform != "mac" { continue }
            let actual: Any
            do {
                actual = try run(input) ?? NSNull()
            } catch let error as VectorError {
                Issue.record("\(file) › \(name): \(error)")
                continue
            }
            if updating {
                cases[index]["expected"] = JSONValue.composed(actual)
            } else if !JSONValue.equal(actual, cases[index]["expected"] ?? NSNull()) {
                Issue.record("\(file) › \(name)\n  expected \(JSONValue.text(cases[index]["expected"] ?? NSNull()))\n  got      \(JSONValue.text(actual))")
            }
        }
        if updating {
            root["cases"] = cases
            let data = try JSONSerialization.data(withJSONObject: root, options: [.prettyPrinted, .sortedKeys, .withoutEscapingSlashes])
            try (data + Data("\n".utf8)).write(to: url)
        }
    }
}

enum VectorError: Error, CustomStringConvertible {
    case unknownOp(String)
    case badInput(String)

    var description: String {
        switch self {
        case let .unknownOp(op): "unknown op \(op)"
        case let .badInput(what): "bad input: \(what)"
        }
    }
}

/// Structural JSON comparison: numbers within a microsecond (or 1e-9 relative), booleans are not
/// numbers, strings compared in NFC, key order ignored.
enum JSONValue {
    static func equal(_ a: Any, _ b: Any) -> Bool {
        switch (a, b) {
        case (is NSNull, is NSNull):
            return true
        case let (x as NSNumber, y as NSNumber):
            let xb = CFGetTypeID(x) == CFBooleanGetTypeID(), yb = CFGetTypeID(y) == CFBooleanGetTypeID()
            if xb || yb { return xb && yb && x.boolValue == y.boolValue }
            // A microsecond: Swift's Date keeps seconds since 2001, so a Unix time like 4.01 comes back as
            // 4.0099999905 there, while C# ticks keep it exact. No rule in Pinch cares below that.
            return abs(x.doubleValue - y.doubleValue) <= max(1e-6, 1e-9 * abs(x.doubleValue))
        case let (x as String, y as String):
            // macOS hands back some names decomposed (URL path components); Windows composed. Same text.
            return x.precomposedStringWithCanonicalMapping == y.precomposedStringWithCanonicalMapping
        case let (x as [Any], y as [Any]):
            return x.count == y.count && zip(x, y).allSatisfy { equal($0, $1) }
        case let (x as [String: Any], y as [String: Any]):
            return Set(x.keys) == Set(y.keys) && x.allSatisfy { key, value in equal(value, y[key]!) }
        default:
            return false
        }
    }

    /// Strings in canonical composed form (NFC), so the files hold one spelling of each text.
    static func composed(_ value: Any) -> Any {
        switch value {
        case let s as String: s.precomposedStringWithCanonicalMapping
        case let a as [Any]: a.map(composed)
        case let o as [String: Any]: o.mapValues(composed)
        default: value
        }
    }

    static func text(_ value: Any) -> String {
        guard JSONSerialization.isValidJSONObject([value]),
              let data = try? JSONSerialization.data(withJSONObject: [value], options: [.sortedKeys, .withoutEscapingSlashes])
        else { return "\(value)" }
        return String(decoding: data.dropFirst().dropLast(), as: UTF8.self)
    }
}

/// Conversions between vector JSON and NotifierCore values. Times in vectors are Unix seconds.
enum V {
    static func date(_ any: Any?) throws -> Date {
        guard let n = any as? NSNumber else { throw VectorError.badInput("time") }
        return Date(timeIntervalSince1970: n.doubleValue)
    }

    static func time(_ date: Date?) -> Any { date.map { $0.timeIntervalSince1970 as Any } ?? NSNull() }

    static func ints(_ any: Any?) throws -> [Int] {
        guard let list = any as? [NSNumber] else { throw VectorError.badInput("int list") }
        return list.map(\.intValue)
    }

    static func data(_ any: Any) throws -> Data {
        if let text = any as? String { return Data(text.utf8) }
        return try JSONSerialization.data(withJSONObject: any, options: [.withoutEscapingSlashes])
    }

    static func decode<T: Decodable>(_ type: T.Type, _ any: Any?) throws -> T {
        try JSONDecoder().decode(type, from: data(any ?? [String: Any]()))
    }

    static func object<T: Encodable>(_ value: T) throws -> Any {
        try JSONSerialization.jsonObject(with: JSONEncoder().encode(value), options: [.fragmentsAllowed])
    }

    // MARK: usage

    static func window(_ any: Any?) throws -> UsageWindow? {
        guard let object = any as? [String: Any] else { return nil }
        guard let percent = object["usedPercentage"] as? NSNumber else { throw VectorError.badInput("usedPercentage") }
        return UsageWindow(usedPercentage: percent.doubleValue, resetsAt: try date(object["resetsAt"]))
    }

    static func reading(_ any: Any?) throws -> UsageReading? {
        guard let object = any as? [String: Any] else { return nil }
        return UsageReading(session: try window(object["session"]), weekly: try window(object["weekly"]),
                            observedAt: try date(object["observedAt"]))
    }

    static func json(_ window: UsageWindow?) -> Any {
        guard let window else { return NSNull() }
        return ["usedPercentage": window.usedPercentage, "resetsAt": window.resetsAt.timeIntervalSince1970]
    }

    static func json(_ reading: UsageReading?) -> Any {
        guard let reading else { return NSNull() }
        return ["session": json(reading.session), "weekly": json(reading.weekly), "observedAt": reading.observedAt.timeIntervalSince1970]
    }

    static func notice(_ any: Any) throws -> UsageNotice {
        guard let object = any as? [String: Any], let kind = UsageWindowKind(rawValue: object["kind"] as? String ?? "") else {
            throw VectorError.badInput("notice")
        }
        let event: UsageNotice.Event
        if let crossed = (object["event"] as? [String: Any])?["crossed"] as? [String: Any] {
            event = .crossed(threshold: (crossed["threshold"] as? NSNumber)?.intValue ?? 0, percent: (crossed["percent"] as? NSNumber)?.intValue ?? 0)
        } else if object["event"] as? String == "limitBack" {
            event = .limitBack
        } else {
            throw VectorError.badInput("notice event")
        }
        return UsageNotice(kind: kind, event: event, resetsAt: object["resetsAt"] is NSNull ? nil : try date(object["resetsAt"]))
    }

    static func json(_ notice: UsageNotice) -> Any {
        let event: Any = switch notice.event {
        case let .crossed(threshold, percent): ["crossed": ["threshold": threshold, "percent": percent]]
        case .limitBack: "limitBack"
        }
        return ["kind": notice.kind.rawValue, "event": event, "resetsAt": time(notice.resetsAt)]
    }

    // MARK: presentation commands (the shape Task 5's attention vectors share)

    static func json(_ line: AttentionLine) -> Any {
        ["session": line.sessionID, "kind": line.kind.rawValue, "raisedAt": line.raisedAt.timeIntervalSince1970]
    }

    static func json(_ kind: AlertKind?) -> Any { kind?.rawValue ?? NSNull() }

    static func json(_ command: PresentationCommand) -> Any {
        switch command {
        case let .jumpOut(lines, overflow, sound):
            ["jumpOut": ["lines": lines.map(json), "overflow": overflow, "sound": json(sound)]]
        case let .update(lines, overflow, hop, sound):
            ["update": ["lines": lines.map(json), "overflow": overflow, "hop": hop, "sound": json(sound)]]
        case let .rebounce(sound):
            ["rebounce": ["sound": json(sound)]]
        case let .returnToMenuBar(reason):
            ["returnToMenuBar": "\(reason)"]
        case let .sound(kind):
            ["sound": kind.rawValue]
        case let .notice(notices, sound):
            ["notice": ["notices": notices.map(json), "sound": json(sound)]]
        }
    }
}

