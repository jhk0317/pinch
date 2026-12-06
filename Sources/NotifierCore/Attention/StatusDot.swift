/// The dot at the start of a bubble line (spec §5.3, 2026-12-07). Drawn, never a glyph: the user
/// asked for no symbols or emoji. Its color says what the line is about.
public enum StatusDot: Equatable, Sendable {
    /// Green: a session finished, or a usage limit reset.
    case good
    /// Orange: a session waits for approval.
    case waiting
    /// Red: a usage warning (and the menu's hook warning row, §5.5).
    case warning

    public init(_ kind: AlertKind) {
        switch kind {
        case .done: self = .good
        case .waiting: self = .waiting
        }
    }

    public init(notice good: Bool) {
        self = good ? .good : .warning
    }
}
