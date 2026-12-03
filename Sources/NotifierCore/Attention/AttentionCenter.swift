import Foundation

/// One bubble line: an unacknowledged session that finished or waits for input.
public struct AttentionLine: Codable, Equatable, Sendable {
    public var sessionID: String
    public var kind: AlertKind
    public var raisedAt: Date

    public init(sessionID: String, kind: AlertKind, raisedAt: Date) {
        self.sessionID = sessionID
        self.kind = kind
        self.raisedAt = raisedAt
    }
}

/// What the overlay should do. `lines` are the visible ones; `overflow` is the `+N` count.
public enum PresentationCommand: Equatable, Sendable {
    case jumpOut(lines: [AttentionLine], overflow: Int, sound: AlertKind?)
    case update(lines: [AttentionLine], overflow: Int, hop: Bool, sound: AlertKind?)
    /// Bounce again while waiting; `sound` is set only when the user turned on sound-on-rebounce.
    case rebounce(sound: AlertKind?)
    case returnToMenuBar(ReturnReason)
    /// A new alert while jumping is held back (screen sharing in "don't jump" mode): sound only.
    case sound(AlertKind)
    /// Usage (spec §5.11): a short jump that leaves on its own; never a line to acknowledge. Notices
    /// from one reading (the session and the week crossing together) come as one, with one sound.
    case notice([UsageNotice], sound: AlertKind?)
}

/// Why Clawd goes back: the farewell differs (spec §5.9).
public enum ReturnReason: Equatable, Sendable {
    /// Every line was checked (clicked, or the session was looked at).
    case acknowledged
    /// Snooze or screen sharing stopped the jumping.
    case heldBack
    /// "Bounce once" mode: the short stay is over; the badge keeps the count.
    case timedOut
}

/// Decides when Clawd jumps, hops, rebounces and returns (spec §5.2–5.3, §5.5 snooze).
/// Pure: time and focus are passed in.
public struct AttentionCenter: Codable, Equatable, Sendable {
    public static let maxVisibleLines = 5

    public private(set) var lines: [AttentionLine] = []
    /// Raises whose time has not come yet (waiting grace). `raisedAt` is the due time.
    private(set) var scheduled: [AttentionLine] = []
    // Overlay state: never persisted, so a relaunch starts with Clawd in the menu bar.
    public private(set) var isOut = false
    private var lastHop: Date?
    private var lastJump: Date?
    private var wasJumpSuppressed = false
    /// Sessions the user checked since the last `takeAcknowledged()` (clicked, or looked at).
    private var acknowledged: [String] = []

    enum CodingKeys: String, CodingKey { case lines, scheduled }

    public init() {}

    public var visibleLines: [AttentionLine] { Array(lines.suffix(Self.maxVisibleLines)) }
    public var overflow: Int { max(0, lines.count - Self.maxVisibleLines) }
    public var newestLine: AttentionLine? { lines.last }
    public var badgeCount: Int { lines.count }
    /// Whether anything is shown or due, i.e. whether focus needs to be checked.
    public var hasPendingWork: Bool { !lines.isEmpty || !scheduled.isEmpty }

    /// Returns and clears the sessions acknowledged since the last call, so the store can mark them idle.
    public mutating func takeAcknowledged() -> [String] {
        defer { acknowledged = [] }
        return acknowledged
    }

    public mutating func handle(
        _ effects: [StoreEffect], prefs: AppPreferences, now: Date, quiet: Bool = false, sharing: Bool = false,
        isLookingAt: (String) -> Bool
    ) -> [PresentationCommand] {
        var added: [AttentionLine] = []
        var removed = false
        if prefs.stopsJump(at: now, sharing: sharing) { wasJumpSuppressed = true }
        for effect in effects {
            switch effect {
            case let .raise(id, kind, at):
                scheduled.removeAll { $0.sessionID == id }
                if lines.contains(where: { $0.sessionID == id && $0.kind == kind }) { continue }   // already alerting
                if at > now {
                    scheduled.append(AttentionLine(sessionID: id, kind: kind, raisedAt: at))
                } else if let line = admit(id, kind, at, isLookingAt) {
                    added.removeAll { $0.sessionID == id }
                    added.append(line)
                }
            case let .retract(id):
                scheduled.removeAll { $0.sessionID == id }
                if remove(id) {
                    removed = true
                    added.removeAll { $0.sessionID == id }
                }
            }
        }
        if quiet { return [] }
        return present(added: added, removed: removed, prefs: prefs, now: now, sharing: sharing)
    }

    public mutating func tick(prefs: AppPreferences, now: Date, sharing: Bool = false, isLookingAt: (String) -> Bool) -> [PresentationCommand] {
        var added: [AttentionLine] = []
        let due = scheduled.filter { $0.raisedAt <= now }
        scheduled.removeAll { $0.raisedAt <= now }
        for item in due {
            if let line = admit(item.sessionID, item.kind, item.raisedAt, isLookingAt) { added.append(line) }
        }
        let before = lines.count
        lines.removeAll { line in
            guard !added.contains(line), isLookingAt(line.sessionID) else { return false }
            acknowledged.append(line.sessionID)
            return true
        }
        var commands = present(added: added, removed: lines.count < before, prefs: prefs, now: now, sharing: sharing)

        let suppressed = prefs.stopsJump(at: now, sharing: sharing)
        if suppressed && isOut {
            isOut = false
            commands.append(.returnToMenuBar(.heldBack))
        }
        if wasJumpSuppressed && !suppressed && !lines.isEmpty && !isOut {
            let audible = prefs.soundEnabled && !prefs.mutesSound(at: now, sharing: sharing)
            commands.append(jumpOut(sound: audible ? lines.last?.kind : nil, now: now))
        }
        wasJumpSuppressed = suppressed

        if isOut && commands.isEmpty {
            switch prefs.alertMode {
            case .stayUntilAcknowledged:
                if let hop = lastHop, now.timeIntervalSince(hop) >= prefs.rebounceInterval {
                    lastHop = now
                    let replay = prefs.soundOnRebounce && prefs.soundEnabled && !prefs.mutesSound(at: now, sharing: sharing)
                    commands.append(.rebounce(sound: replay ? lines.last?.kind : nil))
                }
            case .notifyOnce:
                if let jump = lastJump, now.timeIntervalSince(jump) >= prefs.notifyOnceHold {
                    isOut = false
                    commands.append(.returnToMenuBar(.timedOut))
                }
            }
        }
        return commands
    }

    /// After Pinch relaunched for an update (spec §5.10): Clawd comes back out for the restored alerts
    /// the user hadn't checked. Silently, since they already sounded. While snoozed or sharing it waits,
    /// like any held-back alert, and jumps once that ends.
    public mutating func resume(prefs: AppPreferences, now: Date, sharing: Bool = false) -> [PresentationCommand] {
        guard !lines.isEmpty, !isOut else { return [] }
        if prefs.stopsJump(at: now, sharing: sharing) {
            wasJumpSuppressed = true
            return []
        }
        return [jumpOut(sound: nil, now: now)]
    }

    public mutating func acknowledge(sessionID: String, prefs: AppPreferences, now: Date, sharing: Bool = false) -> [PresentationCommand] {
        scheduled.removeAll { $0.sessionID == sessionID }
        acknowledged.append(sessionID)
        guard remove(sessionID) else { return [] }
        return present(added: [], removed: true, prefs: prefs, now: now, sharing: sharing)
    }

    // MARK: -

    /// Adds (or replaces) the line for a session unless the user is already looking at it.
    private mutating func admit(_ id: String, _ kind: AlertKind, _ at: Date, _ isLookingAt: (String) -> Bool) -> AttentionLine? {
        if lines.contains(where: { $0.sessionID == id && $0.kind == kind }) { return nil }
        guard !isLookingAt(id) else {
            acknowledged.append(id)
            return nil
        }
        lines.removeAll { $0.sessionID == id }
        let line = AttentionLine(sessionID: id, kind: kind, raisedAt: at)
        lines.append(line)
        return line
    }

    private mutating func remove(_ id: String) -> Bool {
        let before = lines.count
        lines.removeAll { $0.sessionID == id }
        return lines.count < before
    }

    private mutating func present(added: [AttentionLine], removed: Bool, prefs: AppPreferences, now: Date, sharing: Bool) -> [PresentationCommand] {
        if !added.isEmpty {
            let sound = (prefs.soundEnabled && !prefs.mutesSound(at: now, sharing: sharing)) ? added.last?.kind : nil
            if prefs.stopsJump(at: now, sharing: sharing) { return sound.map { [.sound($0)] } ?? [] }
            if isOut {
                lastHop = now
                lastJump = now
                return [.update(lines: visibleLines, overflow: overflow, hop: true, sound: sound)]
            }
            return [jumpOut(sound: sound, now: now)]
        }
        guard removed, isOut else { return [] }
        if lines.isEmpty {
            isOut = false
            return [.returnToMenuBar(.acknowledged)]
        }
        return [.update(lines: visibleLines, overflow: overflow, hop: false, sound: nil)]
    }

    private mutating func jumpOut(sound: AlertKind?, now: Date) -> PresentationCommand {
        isOut = true
        lastHop = now
        lastJump = now
        return .jumpOut(lines: visibleLines, overflow: overflow, sound: sound)
    }
}
