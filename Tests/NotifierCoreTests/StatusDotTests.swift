import Testing
@testable import NotifierCore

// The dot at the start of a bubble line (spec §5.3, 2026-12-07).

@Test func dotForEachAlertKind() {
    #expect(StatusDot(.done) == .good)
    #expect(StatusDot(.waiting) == .waiting)
}

@Test func dotForNotices() {
    #expect(StatusDot(notice: true) == .good)
    #expect(StatusDot(notice: false) == .warning)
}
