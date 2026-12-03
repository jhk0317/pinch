import Foundation

/// What Clawd does between bounces while it is out (spec §5.9).
public enum RestingMood: Equatable, Sendable {
    /// Finished sessions: blinks and looks around.
    case content
    /// A session waits for approval: "?" over the head, tapping its feet.
    case waiting
    /// Nobody has checked for a while: sits and dozes until the next bounce.
    case dozing
}

/// How Clawd leaves for the menu bar.
public enum Farewell: Equatable, Sendable {
    case leap
    /// Thank-you bow after being clicked.
    case bow
    /// Nothing left to do anywhere: a little dance and a heart.
    case dance
}

public enum Hat: String, Equatable, Sendable {
    case nightcap, santa
}

public enum Gaze: Equatable, Sendable {
    case left, right
}

/// The pure rules behind Clawd's moods (spec §5.9). Time, lines and the pointer are passed in.
public enum ClawdMood {
    /// How long the newest alert goes unchecked before Clawd dozes off.
    public static let dozeAfter: TimeInterval = 600

    public static func resting(lines: [AttentionLine], now: Date) -> RestingMood {
        guard let newest = lines.map(\.raisedAt).max() else { return .content }
        if now.timeIntervalSince(newest) >= dozeAfter { return .dozing }
        return lines.contains { $0.kind == .waiting } ? .waiting : .content
    }

    public static func farewell(reason: ReturnReason, clicked: Bool, anyoneWorking: Bool) -> Farewell {
        guard reason == .acknowledged else { return .leap }
        if !anyoneWorking { return .dance }
        return clicked ? .bow : .leap
    }

    /// A Santa hat all December; a nightcap from 23:00 to 04:59 the rest of the year.
    public static func hat(at date: Date, calendar: Calendar = .current) -> Hat? {
        let parts = calendar.dateComponents([.month, .hour], from: date)
        if parts.month == 12 { return .santa }
        if let hour = parts.hour, hour >= 23 || hour < 5 { return .nightcap }
        return nil
    }

    public static func gaze(pointerX: Double, spriteMidX: Double) -> Gaze {
        pointerX < spriteMidX ? .left : .right
    }
}

extension PresentationCommand {
    /// Brings something new to notice: a jump, a hop, or a sound. A bow or a dance in progress
    /// gives way to it, so its sound is not held back by the flourish. Bubble refreshes,
    /// reminders and returns wait their turn.
    public var isNewAlert: Bool {
        switch self {
        case .jumpOut, .sound, .notice: true
        case let .update(_, _, hop, sound): hop || sound != nil
        case .rebounce, .returnToMenuBar: false
        }
    }
}
