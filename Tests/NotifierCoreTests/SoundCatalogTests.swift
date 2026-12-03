import Foundation
import Testing
@testable import NotifierCore

private let soundsDir = URL(fileURLWithPath: #filePath)
    .deletingLastPathComponent().deletingLastPathComponent().deletingLastPathComponent()
    .appendingPathComponent("Resources/Sounds")

@Test func catalogOrderAndDefault() {
    #expect(SoundCatalog.all.map(\.id) == ["thock", "marble", "clicky", "typewriter", "chip", "babble", "kalimba", "drop", "knock", "pen"])
    #expect(SoundCatalog.all.map(\.nameKey) == SoundCatalog.all.map { "sound.\($0.id)" })
    #expect(SoundCatalog.defaultID == "babble")
}

@Test func everySoundHasDoneAndWaitVariants() {
    for option in SoundCatalog.all {
        let done = SoundCatalog.variants(id: option.id, kind: .done, in: soundsDir)
        let wait = SoundCatalog.variants(id: option.id, kind: .waiting, in: soundsDir)
        #expect(done.count == 4 && wait.count == 4, "\(option.id)")
        #expect(done.map(\.lastPathComponent) == ["done-1.caf", "done-2.caf", "done-3.caf", "done-4.caf"])
    }
}

@Test func unknownSoundHasNoVariants() {
    #expect(SoundCatalog.variants(id: "nope", kind: .done, in: soundsDir).isEmpty)
    #expect(SoundCatalog.option(for: "nope") == nil)
    #expect(SoundCatalog.option(for: "pen")?.id == "pen")
}
