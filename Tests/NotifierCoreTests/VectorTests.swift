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
        case "fold":
            var usage = try V.reading(input["saved"]).map { StatusLineUsage(reading: $0) }
            return try (input["steps"] as? [[String: Any]] ?? []).map { step -> Any in
                guard let report = try V.reading(step["report"]), let from = step["from"] as? String else { throw VectorError.badInput("fold step") }
                guard let next = StatusLineUsage.folding(report, from: from, into: usage, now: try V.date(step["now"])) else { return NSNull() }
                usage = next
                return V.json(next.reading)
            }
        case "refresh":
            var policy = UsageRefreshPolicy()
            var results: [Any] = []
            for case let step as [String: Any] in input["steps"] as? [Any] ?? [] {
                var result: [String: Any] = [:]
                if let due = step["due"] as? [String: Any] {
                    result["due"] = policy.isDue(now: try V.date(due["now"]), newest: due["newest"] is NSNull || due["newest"] == nil ? nil : try V.date(due["newest"]),
                                                 interval: (due["interval"] as? NSNumber)?.doubleValue ?? 0, userIdle: (due["idle"] as? NSNumber)?.doubleValue ?? 0,
                                                 locked: due["locked"] as? Bool ?? false)
                } else if step["begin"] != nil {
                    result["began"] = policy.begin(now: try V.date(step["begin"]))
                } else if let outcome = UsageRefreshOutcome(rawValue: step["finish"] as? String ?? "") {
                    policy.finish(outcome, now: try V.date(step["now"]))
                } else {
                    throw VectorError.badInput("refresh step \(step.keys.sorted())")
                }
                result["running"] = policy.running
                result["failures"] = policy.failures
                result["stopped"] = policy.stopped
                results.append(result)
            }
            return results
        case "kickoff":
            var policy = SessionKickoffPolicy()
            var results: [Any] = []
            for case let step as [String: Any] in input["steps"] as? [Any] ?? [] {
                var result: [String: Any] = [:]
                if let due = step["due"] as? [String: Any] {
                    result["due"] = policy.isDue(now: try V.date(due["now"]), reading: try V.reading(due["reading"]),
                                                 enabled: due["enabled"] as? Bool ?? false)
                } else if step["begin"] != nil {
                    result["began"] = policy.begin(now: try V.date(step["begin"]))
                } else if let finish = step["finish"] as? String, ["sent", "failed"].contains(finish) {
                    policy.finish(sent: finish == "sent", now: try V.date(step["now"]))
                } else {
                    throw VectorError.badInput("kickoff step \(step.keys.sorted())")
                }
                result["running"] = policy.running
                result["failures"] = policy.failures
                results.append(result)
            }
            return results
        case "kickoffCommand":
            let existing = Set(input["existing"] as? [String] ?? [])
            return ["arguments": SessionKickoffCommand.arguments,
                    "environment": SessionKickoffCommand.environment(settingsPath: input["settingsPath"] as? String ?? "",
                                                                     home: input["home"] as? String ?? "", fileExists: existing.contains)]
        case "refreshOutcome":
            return UsageCommand.outcome(exitCode: Int32((input["exitCode"] as? NSNumber)?.intValue ?? 0), output: input["output"] as? String ?? "",
                                        saved: try V.reading(input["saved"]), startedAt: try V.date(input["startedAt"])).rawValue
        case "refreshEnvironment":
            let existing = Set(input["existing"] as? [String] ?? [])
            return UsageCommand.environment(settingsPath: input["settingsPath"] as? String ?? "", home: input["home"] as? String ?? "",
                                            fileExists: existing.contains)
        case "statePath":
            let existing = Set(input["existing"] as? [String] ?? [])
            return ClaudeConfig.statePath(settingsPath: input["settingsPath"] as? String ?? "", home: input["home"] as? String ?? "",
                                          fileExists: existing.contains)
        case "refreshInterval":
            return UsageRefreshPolicy.normalizedInterval((input["seconds"] as? NSNumber)?.doubleValue ?? 0)
        case "newest":
            return V.json(UsageReading.newest(try V.reading(input["a"]), try V.reading(input["b"])))
        case "claudeState":
            return V.json(UsageReading.parse(claudeState: Data((input["text"] as? String ?? "").utf8)))
        case "current":
            guard let reading = try V.reading(input["reading"]) else { throw VectorError.badInput("reading") }
            return V.json(reading.current(now: try V.date(input["now"])))
        case "level":
            let percent = (input["percent"] as? NSNumber)?.doubleValue ?? .nan
            return "\(UsageLevel.level(percent, thresholds: try V.ints(input["thresholds"])))"
        case "menuBar":
            guard let mode = UsageMenuBarMode(rawValue: input["mode"] as? String ?? "") else { throw VectorError.badInput("mode") }
            let shown = UsageDisplay.menuBar(try V.reading(input["reading"]), mode: mode, now: try V.date(input["now"]))
            return shown.map { ["weekly": $0.weekly, "percent": $0.percent, "pace": "\($0.pace)"] }
        case "menuBarItems":
            guard let mode = UsageMenuBarMode(rawValue: input["mode"] as? String ?? "") else { throw VectorError.badInput("mode") }
            guard let figure = UsageMenuBarFigure(rawValue: input["figure"] as? String ?? "") else { throw VectorError.badInput("figure") }
            return UsageDisplay.menuBarItems(try V.reading(input["reading"]), mode: mode, figure: figure, now: try V.date(input["now"]))
                .map { ["weekly": $0.weekly, "percent": $0.percent, "pace": "\($0.pace)"] }
        case "pace":
            guard let kind = UsageWindowKind(rawValue: input["kind"] as? String ?? "") else { throw VectorError.badInput("kind") }
            let window = try V.reading(["session": input["window"] ?? NSNull(), "weekly": NSNull(), "observedAt": 0])?.session
            guard let window else { throw VectorError.badInput("window") }
            // Rounded here, not in Pinch: the two languages print doubles differently.
            return UsagePace.of(window, kind: kind, now: try V.date(input["now"])).map {
                ["allowance": ($0.allowance * 1000).rounded() / 1000, "elapsed": ($0.elapsed * 1000).rounded() / 1000, "status": "\($0.status)"] as [String: Any]
            }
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

// MARK: sessions and attention: a store, an attention center and preferences driven step by step

private func effect(_ any: Any) throws -> StoreEffect {
    guard let object = any as? [String: Any] else { throw VectorError.badInput("effect") }
    if let id = object["retract"] as? String { return .retract(sessionID: id) }
    guard let raise = object["raise"] as? [String: Any], let id = raise["session"] as? String,
          let kind = AlertKind(rawValue: raise["kind"] as? String ?? "") else { throw VectorError.badInput("effect") }
    return .raise(sessionID: id, kind: kind, at: try V.date(raise["at"]))
}

private func json(_ effect: StoreEffect) -> Any {
    switch effect {
    case let .raise(id, kind, at): ["raise": ["session": id, "kind": kind.rawValue, "at": at.timeIntervalSince1970]]
    case let .retract(id): ["retract": id]
    }
}

private func json(_ session: Session, in store: SessionStore, prefs: AppPreferences) -> Any {
    ["id": session.id, "state": session.state.rawValue, "since": session.stateSince.timeIntervalSince1970,
     "lastEventAt": session.lastEventAt.timeIntervalSince1970, "cwd": session.cwd, "prompt": session.lastPrompt ?? NSNull(),
     "detail": session.waitingDetail ?? NSNull(), "activity": session.hasActivity,
     "name": store.displayName(for: session.id, maxLength: prefs.nameLength.characters),
     "transcript": session.transcriptPath ?? NSNull()]
}

private func line(_ any: Any) throws -> AttentionLine {
    guard let object = any as? [String: Any], let id = object["session"] as? String,
          let kind = AlertKind(rawValue: object["kind"] as? String ?? "") else { throw VectorError.badInput("line") }
    return AttentionLine(sessionID: id, kind: kind, raisedAt: try V.date(object["raisedAt"]))
}

@Test func attentionVectors() throws {
    try Vectors.check("attention.json") { input in
        switch input["fn"] as? String {
        case "scenario":
            var prefs = try V.decode(AppPreferences.self, input["prefs"])
            var store = SessionStore()
            var center = AttentionCenter()
            var results: [Any] = []
            for case let step as [String: Any] in input["steps"] as? [Any] ?? [] {
                let sharing = step["sharing"] as? Bool ?? false
                let looking = Set(step["looking"] as? [String] ?? [])
                let isLookingAt: (String) -> Bool = { looking.contains($0) }
                var effects: [StoreEffect] = [], commands: [PresentationCommand] = [], taken: Any = NSNull()
                func handle(_ now: Date, quiet: Bool = false) {
                    commands = center.handle(effects, prefs: prefs, now: now, quiet: quiet, sharing: sharing, isLookingAt: isLookingAt)
                }
                if let list = step["handle"] as? [Any] {
                    effects = try list.map(effect)
                    handle(try V.date(step["now"]), quiet: step["quiet"] as? Bool ?? false)
                    effects = []
                } else if let event = step["event"] {
                    let e = try V.decode(HookEvent.self, event)
                    effects = store.apply(e, waitingGrace: prefs.waitingGrace)
                    handle(Date(timeIntervalSince1970: e.ts))
                } else if step["tick"] != nil {
                    commands = center.tick(prefs: prefs, now: try V.date(step["tick"]), sharing: sharing, isLookingAt: isLookingAt)
                } else if let id = step["acknowledge"] as? String {
                    commands = center.acknowledge(sessionID: id, prefs: prefs, now: try V.date(step["now"]), sharing: sharing)
                } else if let id = step["storeAcknowledge"] as? String {
                    effects = store.acknowledge(id, now: try V.date(step["now"]))
                    handle(try V.date(step["now"]))
                } else if step["resume"] != nil {
                    commands = center.resume(prefs: prefs, now: try V.date(step["resume"]), sharing: sharing)
                } else if step["prune"] != nil {
                    let alive = Set(try V.ints(step["alive"] ?? [Int]()).map(Int32.init))
                    let now = try V.date(step["prune"])
                    effects = store.prune(now: now, isAlive: { alive.contains($0) },
                                          idleTimeout: (step["idleTimeout"] as? NSNumber)?.doubleValue ?? 86_400)
                    handle(now)
                } else if let id = step["interrupt"] as? String {
                    effects = store.markInterrupted(id, now: try V.date(step["now"]))
                    handle(try V.date(step["now"]))
                } else if let id = step["continued"] as? String {
                    effects = store.markContinued(id)
                    handle(try V.date(step["now"]))
                } else if step["settleBackground"] != nil {
                    let now = try V.date(step["settleBackground"])
                    let alive = try step["alive"].map { Set(try V.ints($0).map(Int32.init)) }
                    effects = store.settleBackgroundWaits(now: now, isAlive: { alive?.contains($0) ?? true })
                    handle(now, quiet: step["quiet"] as? Bool ?? false)
                } else if step["take"] != nil {
                    taken = center.takeAcknowledged()
                } else if step["restore"] != nil {
                    center = try JSONDecoder().decode(AttentionCenter.self, from: JSONEncoder().encode(center))
                } else if let next = step["prefs"] {
                    prefs = try V.decode(AppPreferences.self, next)
                } else {
                    throw VectorError.badInput("step \(step.keys.sorted())")
                }
                results.append([
                    "effects": effects.map(json), "commands": commands.map(V.json), "taken": taken,
                    "out": center.isOut, "badge": center.badgeCount, "overflow": center.overflow, "pending": center.hasPendingWork,
                    "lines": center.lines.map(V.json), "visible": center.visibleLines.map(\.sessionID),
                    "sessions": store.sessions.values.sorted { $0.id < $1.id }.map { json($0, in: store, prefs: prefs) },
                    "menu": store.orderedForMenu.map(\.id),
                ] as [String: Any])
            }
            return results
        case "names":
            // Events and titles in order; then every session's name at the prefs' length.
            let prefs = try V.decode(AppPreferences.self, input["prefs"])
            var store = SessionStore()
            for case let step as [String: Any] in input["steps"] as? [Any] ?? [] {
                if let event = step["event"] {
                    _ = store.apply(try V.decode(HookEvent.self, event), waitingGrace: prefs.waitingGrace)
                } else if let title = step["title"] as? String, let id = step["session"] as? String {
                    store.setTitle(title, for: id)
                } else if let aiTitle = step["aiTitle"] as? String, let id = step["session"] as? String {
                    store.setAITitle(aiTitle, for: id)
                } else {
                    throw VectorError.badInput("step \(step.keys.sorted())")
                }
            }
            return Dictionary(uniqueKeysWithValues: store.sessions.keys.map {
                ($0, store.displayName(for: $0, maxLength: prefs.nameLength.characters))
            })
        case "customTitle":
            return TranscriptProbe.customTitle(tail: input["tail"] as? String ?? "") ?? NSNull()
        case "aiTitle":
            return TranscriptProbe.aiTitle(tail: input["tail"] as? String ?? "") ?? NSNull()
        case "transcript":
            return TranscriptProbe.wasInterrupted(tail: input["tail"] as? String ?? "")
        case "continuedIn":
            return TranscriptProbe.continuedIn(tail: input["tail"] as? String ?? "") ?? NSNull()
        case let op:
            throw VectorError.unknownOp(op ?? "nil")
        }
    }
}

@Test func clawdMoodVectors() throws {
    try Vectors.check("clawd-mood.json") { input in
        switch input["fn"] as? String {
        case "resting":
            return "\(ClawdMood.resting(lines: try (input["lines"] as? [Any] ?? []).map(line), now: try V.date(input["now"])))"
        case "farewell":
            let reason: ReturnReason = switch input["reason"] as? String {
            case "acknowledged": .acknowledged
            case "heldBack": .heldBack
            default: .timedOut
            }
            return "\(ClawdMood.farewell(reason: reason, clicked: input["clicked"] as? Bool ?? false, anyoneWorking: input["anyoneWorking"] as? Bool ?? false))"
        case "hat":
            var calendar = Calendar(identifier: .gregorian)
            calendar.timeZone = TimeZone(secondsFromGMT: (input["utcOffset"] as? NSNumber)?.intValue ?? 0)!
            return ClawdMood.hat(at: try V.date(input["at"]), calendar: calendar)?.rawValue
        case "gaze":
            return "\(ClawdMood.gaze(pointerX: (input["pointerX"] as? NSNumber)?.doubleValue ?? 0, spriteMidX: (input["spriteMidX"] as? NSNumber)?.doubleValue ?? 0))"
        case "isNewAlert":
            let c = input["command"] as? [String: Any] ?? [:]
            let lines = try ((c.values.first as? [String: Any])?["lines"] as? [Any] ?? []).map(line)
            let command: PresentationCommand
            if let j = c["jumpOut"] as? [String: Any] {
                command = .jumpOut(lines: lines, overflow: 0, sound: AlertKind(rawValue: j["sound"] as? String ?? ""))
            } else if let u = c["update"] as? [String: Any] {
                command = .update(lines: lines, overflow: 0, hop: u["hop"] as? Bool ?? false, sound: AlertKind(rawValue: u["sound"] as? String ?? ""))
            } else if let r = c["rebounce"] as? [String: Any] {
                command = .rebounce(sound: AlertKind(rawValue: r["sound"] as? String ?? ""))
            } else if c["returnToMenuBar"] != nil {
                command = .returnToMenuBar(.acknowledged)
            } else if let kind = AlertKind(rawValue: c["sound"] as? String ?? "") {
                command = .sound(kind)
            } else {
                command = .notice([], sound: nil)
            }
            return command.isNewAlert
        case let op:
            throw VectorError.unknownOp(op ?? "nil")
        }
    }
}

// MARK: Clawd's motions, frame sequencing, skin and bubble text

private func motionJSON(_ m: FrameMotion) -> Any {
    ["steps": m.steps.map { [$0.frame, $0.duration] as [Any] }, "loops": m.loops] as [String: Any]
}

private func motion(_ any: Any?) throws -> FrameMotion {
    guard let o = any as? [String: Any], let steps = o["steps"] as? [[Any]] else { throw VectorError.badInput("motion") }
    let parsed: [MotionStep] = try steps.map { s in
        guard s.count == 2, let frame = s[0] as? String, let duration = (s[1] as? NSNumber)?.doubleValue else {
            throw VectorError.badInput("motion step")
        }
        return MotionStep(frame, duration)
    }
    return FrameMotion(steps: parsed, loops: o["loops"] as? Bool ?? false)
}

private func vectorSkin(_ input: [String: Any]) throws -> Skin {
    if let file = input["skinFile"] as? String {
        let repo = Vectors.directory.deletingLastPathComponent().deletingLastPathComponent()
        return try JSONDecoder().decode(Skin.self, from: Data(contentsOf: repo.appendingPathComponent(file)))
    }
    return try JSONDecoder().decode(Skin.self, from: JSONSerialization.data(withJSONObject: input["skin"] ?? [String: Any]()))
}

private func skinError(_ error: SkinError) -> String {
    switch error {
    case let .missingFrame(name): "missingFrame:\(name)"
    case let .badFrame(name): "badFrame:\(name)"
    case let .badColour(key): "badColour:\(key)"
    case .badSize: "badSize"
    }
}

/// Plays a `sequence` vector: a fake `wait` that records each delay and keeps the wake until a `wake` step.
@MainActor
private final class SequenceStage {
    var log: [Any] = []
    var pending: [(id: Int, wake: FrameSequencer.Wake)] = []
    private var nextID = 0

    lazy var sequencer = FrameSequencer(
        show: { [unowned self] in self.log.append(["show": $0]) },
        wait: { [unowned self] delay, wake in
            let id = self.nextID
            self.nextID += 1
            self.pending.append((id, wake))
            self.log.append(["wait": delay])
            return { [unowned self] in
                let before = self.pending.count
                self.pending.removeAll { $0.id == id }
                if self.pending.count != before { self.log.append(["cancel": true]) }
            }
        })

    func run(_ steps: [[String: Any]]) throws -> [Any] {
        for step in steps {
            if step["play"] != nil {
                let played = try motion(step["play"])
                guard step["completion"] as? Bool == true else {
                    sequencer.play(played)
                    continue
                }
                let then = try step["thenPlay"].map(motion)
                sequencer.play(played) { [unowned self] in
                    self.log.append(["completed": true])
                    if let then { self.sequencer.play(then) }
                }
            } else if step["wake"] != nil {
                guard !pending.isEmpty else { throw VectorError.badInput("wake with nothing pending") }
                pending.removeFirst().wake()
            } else if step["finish"] != nil {
                sequencer.finish()
            } else if step["stop"] != nil {
                sequencer.stop()
            } else if let frame = step["hold"] as? String {
                sequencer.hold(frame)
            } else if let dark = step["dark"] as? Bool {
                sequencer.isDark = dark
            } else if step["check"] != nil {
                log.append(["playing": sequencer.isPlaying, "pending": pending.count] as [String: Any])
            } else {
                throw VectorError.badInput("sequence step")
            }
        }
        return log
    }
}

@MainActor @Test func clawdVectors() throws {
    try Vectors.check("clawd.json") { input in
        switch input["fn"] as? String {
        case "motion":
            let m: FrameMotion
            switch input["name"] as? String {
            case "menuIdle": m = ClawdMotions.menuIdle
            case "typing": m = ClawdMotions.typing
            case "screenIdle": m = ClawdMotions.screenIdle
            case "wait": m = ClawdMotions.wait
            case "bow": m = ClawdMotions.bow
            case "doze": m = ClawdMotions.doze
            case "startled": m = ClawdMotions.startled
            case "dance": m = ClawdMotions.dance
            case "cheer":
                m = ClawdMotions.cheer(bounces: (input["bounces"] as? NSNumber)?.intValue ?? 0,
                                       duration: (input["duration"] as? NSNumber)?.doubleValue ?? 0)
            case "wave": m = ClawdMotions.wave(input["gaze"] as? String == "left" ? .left : .right)
            case "resting":
                let mood: RestingMood = switch input["mood"] as? String {
                case "waiting": .waiting
                case "dozing": .dozing
                default: .content
                }
                m = ClawdMotions.resting(mood)
            case let name: throw VectorError.badInput("motion \(name ?? "nil")")
            }
            return motionJSON(m)
        case "frameAt":
            return try motion(input["motion"]).frame(at: (input["elapsed"] as? NSNumber)?.doubleValue ?? 0)
        case "wearing":
            let available = Set(input["available"] as? [String] ?? [])
            let hat = (input["hat"] as? String).flatMap(Hat.init(rawValue:))
            return motionJSON(try motion(input["motion"]).wearing(hat) { available.contains($0) })
        case "sequence":
            return try SequenceStage().run(input["steps"] as? [[String: Any]] ?? [])
        case "validate":
            do {
                try vectorSkin(input).validate()
                return "ok"
            } catch let error as SkinError {
                return ["error": skinError(error)]
            }
        case "stageRows":
            return try vectorSkin(input).stageRows(input["frame"] as? String ?? "")
        case "pixel":
            let skin = try vectorSkin(input)
            let frame = input["frame"] as? String ?? ""
            let stage = input["stage"] as? Bool ?? false
            let bytes = try stage ? skin.rgba(stageFrame: frame) : skin.rgba(frame: frame)
            let width = stage ? skin.stageWidth : skin.width
            let x = (input["x"] as? NSNumber)?.intValue ?? 0, y = (input["y"] as? NSNumber)?.intValue ?? 0
            let start = (y * width + x) * 4
            return bytes[start ..< start + 4].map { Int($0) }
        case "hasStageFrame":
            return try vectorSkin(input).hasStageFrame(input["frame"] as? String ?? "")
        case "bubbleParts":
            let parts = BubbleText.parts(format: input["format"] as? String ?? "")
            return ["prefix": parts.prefix, "suffix": parts.suffix]
        case let op:
            throw VectorError.unknownOp(op ?? "nil")
        }
    }
}

// MARK: settings.json: hooks and the status line, compared as the exact text written

private func settingsText(_ body: () throws -> Data) -> Any {
    do {
        return String(decoding: try body(), as: UTF8.self)
    } catch let error as InstallerError {
        switch error {
        case .invalidJSON: return ["error": "invalidJSON"]
        case let .unexpectedShape(path): return ["error": "unexpectedShape:\(path)"]
        }
    } catch {
        return ["error": "\(error)"]
    }
}

@Test func installVectors() throws {
    try Vectors.check("install.json", run: installOp)
}

/// One install op. `settings` is text, null, or another op whose text result feeds in.
private func installOp(_ input: [String: Any]) throws -> Any? {
    do {
        let settings: Data?
        if let nested = input["settings"] as? [String: Any] {
            guard let text = try installOp(nested) as? String else { throw VectorError.badInput("nested settings did not give text") }
            settings = Data(text.utf8)
        } else {
            settings = (input["settings"] as? String).map { Data($0.utf8) }
        }
        let helper = (input["helper"] as? String).map { URL(fileURLWithPath: $0) }
        let command = input["command"] as? String ?? helper.map(HookInstaller.command(for:))
        let marker = input["marker"] as? String ?? helper.map(HookInstaller.marker(for:))
        switch input["fn"] as? String {
        case "roundTrip":
            guard let parsed = try? OrderedJSON.parse(settings ?? Data()) else { return ["error": "invalidJSON"] }
            return String(decoding: parsed.serialized(), as: UTF8.self)
        case "installHooks":
            return settingsText { try HookInstaller.install(into: settings, command: command ?? "") }
        case "uninstallHooks":
            return settingsText { try HookInstaller.uninstall(from: settings ?? Data(), marker: marker ?? HookInstaller.marker) }
        case "hooksInstalled":
            return HookInstaller.isInstalled(in: settings ?? Data(), command: command ?? "")
        case "needsUpgrade":
            guard let helper else { throw VectorError.badInput("helper") }
            return HookInstaller.needsUpgrade(in: settings ?? Data(), helper: helper)
        case "hookCommand":
            return command
        case "installStatusLine":
            guard let helper else { throw VectorError.badInput("helper") }
            return settingsText { try StatusLineInstaller.install(into: settings, helper: helper) }
        case "uninstallStatusLine":
            return settingsText { try StatusLineInstaller.uninstall(from: settings ?? Data(), marker: marker ?? "") }
        case "statusLineInstalled":
            return StatusLineInstaller.isInstalled(in: settings ?? Data(), marker: marker ?? "")
        case "previousStatusLine":
            return StatusLineInstaller.previous(in: settings ?? Data())
        case "previousCommand":
            return StatusLineInstaller.previousCommand(argument: input["argument"] as? String ?? "")
        case "statusLineCommand":
            guard let helper else { throw VectorError.badInput("helper") }
            return StatusLineInstaller.command(for: helper, previous: input["previous"] as? String)
        case "health":
            return "\(HealthCheck.evaluate(settings: settings, command: command ?? ""))"
        case let op:
            throw VectorError.unknownOp(op ?? "nil")
        }
    }
}

/// "Auto" is today's rule: every `menuBar` case gives the same figure through `menuBarItems`.
@Test func autoIsTheMenuBarRule() throws {
    let url = Vectors.directory.appendingPathComponent("usage.json")
    let root = try #require(try JSONSerialization.jsonObject(with: Data(contentsOf: url)) as? [String: Any])
    let cases = try #require(root["cases"] as? [[String: Any]]).compactMap { $0["input"] as? [String: Any] }
        .filter { $0["fn"] as? String == "menuBar" }
    #expect(cases.count >= 8)
    for input in cases {
        let mode = try #require(UsageMenuBarMode(rawValue: input["mode"] as? String ?? ""))
        let reading = try V.reading(input["reading"]), now = try V.date(input["now"])
        let old = UsageDisplay.menuBar(reading, mode: mode, now: now)
        let items = UsageDisplay.menuBarItems(reading, mode: mode, figure: .auto, now: now)
        #expect(items.count == (old == nil ? 0 : 1))
        #expect(items.first?.weekly == old?.weekly && items.first?.percent == old?.percent && items.first?.pace == old?.pace)
    }
}
