import Foundation

public enum AlertMode: String, Codable, Sendable {
    /// B-2: Clawd stays on screen and rebounces until every line is acknowledged (default).
    case stayUntilAcknowledged
    /// B-1: Clawd bounces, then returns `notifyOnceHold` after the jump started (~2.6 s of it is the
    /// leap and bounce); the badge keeps the count.
    case notifyOnce
}

public enum SnoozeMode: String, Codable, Sendable {
    case soundOnly
    case soundAndJump
}

/// User settings (spec §5.7). Every key is optional when decoding, so older or partial
/// stored values fall back to the defaults below.
public struct AppPreferences: Codable, Equatable, Sendable {
    public var alertMode: AlertMode = .stayUntilAcknowledged
    public var rebounceInterval: TimeInterval = 20
    public var waitingGrace: TimeInterval = 5
    public var notifyOnceHold: TimeInterval = 5
    public var soundEnabled = true
    /// Play the sound again on every rebounce while a session waits to be checked (off by default).
    public var soundOnRebounce = false
    public var volume = 0.8
    public var soundID = "thock"
    public var launchAtLogin = false
    public var onboardingDone = false
    public var snoozeMode: SnoozeMode?
    public var snoozeUntil: Date?

    public init() {}

    public init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        let d = AppPreferences()
        alertMode = try c.decodeIfPresent(AlertMode.self, forKey: .alertMode) ?? d.alertMode
        rebounceInterval = try c.decodeIfPresent(TimeInterval.self, forKey: .rebounceInterval) ?? d.rebounceInterval
        waitingGrace = try c.decodeIfPresent(TimeInterval.self, forKey: .waitingGrace) ?? d.waitingGrace
        notifyOnceHold = try c.decodeIfPresent(TimeInterval.self, forKey: .notifyOnceHold) ?? d.notifyOnceHold
        soundEnabled = try c.decodeIfPresent(Bool.self, forKey: .soundEnabled) ?? d.soundEnabled
        soundOnRebounce = try c.decodeIfPresent(Bool.self, forKey: .soundOnRebounce) ?? d.soundOnRebounce
        volume = try c.decodeIfPresent(Double.self, forKey: .volume) ?? d.volume
        soundID = try c.decodeIfPresent(String.self, forKey: .soundID) ?? d.soundID
        launchAtLogin = try c.decodeIfPresent(Bool.self, forKey: .launchAtLogin) ?? d.launchAtLogin
        onboardingDone = try c.decodeIfPresent(Bool.self, forKey: .onboardingDone) ?? d.onboardingDone
        snoozeMode = try c.decodeIfPresent(SnoozeMode.self, forKey: .snoozeMode)
        snoozeUntil = try c.decodeIfPresent(Date.self, forKey: .snoozeUntil)
    }

    public func isSnoozed(at now: Date) -> Bool {
        guard snoozeMode != nil, let until = snoozeUntil else { return false }
        return now < until
    }

    public func suppressesJump(at now: Date) -> Bool {
        isSnoozed(at: now) && snoozeMode == .soundAndJump
    }
}
