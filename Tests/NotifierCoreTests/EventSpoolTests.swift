import Foundation
import Testing
@testable import NotifierCore

private func tempDir() -> URL {
    let url = FileManager.default.temporaryDirectory.appendingPathComponent("spool-\(UUID().uuidString)")
    try! FileManager.default.createDirectory(at: url, withIntermediateDirectories: true)
    return url
}

private func event(_ id: String, ts: Double = 100) -> HookEvent {
    HookEvent(ts: ts, event: "Stop", sessionID: id)
}

@Test func drainsInWriteOrderAndEmpties() throws {
    let dir = tempDir()
    let spool = EventSpool(directory: dir)
    for id in ["a", "b", "c"] { try spool.write(event(id)) }
    #expect(try spool.drain().map(\.sessionID) == ["a", "b", "c"])
    #expect(try FileManager.default.contentsOfDirectory(atPath: dir.path).isEmpty)
    #expect(try spool.drain().isEmpty)
}

@Test func ordersByTimestampNumerically() throws {
    let spool = EventSpool(directory: tempDir())
    try spool.write(event("late", ts: 10.0))
    try spool.write(event("early", ts: 9.0))
    #expect(try spool.drain().map(\.sessionID) == ["early", "late"])
}

@Test func skipsTempAndDeletesGarbage() throws {
    let dir = tempDir()
    try Data("{}".utf8).write(to: dir.appendingPathComponent(".tmp-00000000000000000001-0000000001-000001.json"))
    try Data("not json".utf8).write(to: dir.appendingPathComponent("00000000000000000002-0000000001-000002.json"))
    let spool = EventSpool(directory: dir)
    try spool.write(event("ok"))
    #expect(try spool.drain().map(\.sessionID) == ["ok"])
    #expect(try FileManager.default.contentsOfDirectory(atPath: dir.path) == [".tmp-00000000000000000001-0000000001-000001.json"])
}

@Test func fileNamesAreFixedWidth() throws {
    let dir = tempDir()
    try EventSpool(directory: dir).write(event("a", ts: 9.5))
    let name = try FileManager.default.contentsOfDirectory(atPath: dir.path)[0]
    #expect(name.count == 20 + 1 + 10 + 1 + 6 + 5)
    #expect(name.hasPrefix("00000000009500000000-"))
}

@Test func fullSpoolRefusesNewEvents() throws {
    // Final review: if the app is deleted with hooks still installed, the spool must not grow forever.
    let dir = tempDir()
    let spool = EventSpool(directory: dir, capacity: 3)
    for id in ["a", "b", "c"] { try spool.write(event(id)) }
    #expect(throws: EventSpool.SpoolError.full) { try spool.write(event("d")) }
    #expect(try FileManager.default.contentsOfDirectory(atPath: dir.path).count == 3)
    #expect(EventSpool(directory: dir).capacity == 2000)
}
