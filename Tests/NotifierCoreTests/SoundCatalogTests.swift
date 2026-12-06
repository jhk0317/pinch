import AVFoundation
import Foundation
import Testing
@testable import NotifierCore

private let soundsDir = URL(fileURLWithPath: #filePath)
    .deletingLastPathComponent().deletingLastPathComponent().deletingLastPathComponent()
    .appendingPathComponent("Resources/Sounds")

@Test func catalogOrderAndDefault() {
    #expect(SoundCatalog.all.map(\.id) == ["babble", "thock", "marble", "clicky", "typewriter", "chip", "kalimba", "drop", "knock", "pen"])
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

/// 2026-12-07, user: the sounds were too quiet. tools/sounds/render.mjs gives each sound one gain so its
/// loudest moment is about macOS's Hero alert, with peaks at or below -1 dBFS.
@Test func everySoundIsLoudWithoutClipping() throws {
    for option in SoundCatalog.all {
        var peak: Float = 0
        for kind in [AlertKind.done, .waiting] {
            for url in SoundCatalog.variants(id: option.id, kind: kind, in: soundsDir) {
                let file = try AVAudioFile(forReading: url)
                let buffer = try #require(AVAudioPCMBuffer(pcmFormat: file.processingFormat, frameCapacity: AVAudioFrameCount(file.length)))
                try file.read(into: buffer)
                for channel in 0..<Int(buffer.format.channelCount) {
                    let samples = UnsafeBufferPointer(start: buffer.floatChannelData![channel], count: Int(buffer.frameLength))
                    peak = max(peak, samples.map(abs).max() ?? 0)
                }
            }
        }
        let peakDB = 20 * log10(peak)
        #expect(peakDB > -6 && peakDB <= -0.9, "\(option.id) peaks at \(peakDB) dBFS")
    }
}
