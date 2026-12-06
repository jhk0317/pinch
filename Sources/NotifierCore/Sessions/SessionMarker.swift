import Foundation

/// The mark at the left of a session's row in the menu (spec §5.5, 2026-12-07). Drawn, never a font
/// glyph or emoji: the user asked for no emoji, and glyphs of different widths put the names out of line.
public enum SessionMarker: Equatable, Sendable {
    /// Finished or waiting for approval: one Clawd-orange dot. The same sessions as the menu-bar badge.
    case waitingOnYou
    /// Three dots that hop in turn while the menu is open (`TypingDots`).
    case working
    /// Idle, background wait, looping: nothing; the gray text on the right says the state.
    case none

    public init(_ state: SessionState) {
        switch state {
        case .done, .waiting: self = .waitingOnYou
        case .working: self = .working
        case .idle, .backgroundWait, .looping: self = .none
        }
    }
}

/// Where the three "working" dots are at a moment: each hops `height` points in turn, like a typing
/// indicator (the user picked mockup A, "통통 튀기").
public enum TypingDots {
    public static let period: TimeInterval = 1.2
    /// How long each dot waits after the one on its left.
    public static let stagger: TimeInterval = 0.15
    /// The hop takes this share of a dot's cycle; it rests for the rest.
    public static let hopShare = 0.55
    public static let height = 3.0

    /// Lifts in points, left dot first. Any time works, even a negative one. With Reduce Motion the
    /// dots stay level.
    public static func lifts(at time: TimeInterval, reduceMotion: Bool = false) -> [Double] {
        (0..<3).map { index in
            guard !reduceMotion else { return 0 }
            let shifted = time - Double(index) * stagger
            let wrapped = shifted - (shifted / period).rounded(.down) * period
            let phase = min(max(wrapped / period, 0), 1)
            return phase < hopShare ? height * sin(.pi * phase / hopShare) : 0
        }
    }
}
