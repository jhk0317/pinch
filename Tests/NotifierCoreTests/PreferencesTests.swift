import Foundation
import Testing
@testable import NotifierCore

@Test func emptyJSONDecodesToDefaults() throws {
    let p = try JSONDecoder().decode(AppPreferences.self, from: Data("{}".utf8))
    #expect(p == AppPreferences())
    #expect(p.alertMode == .stayUntilAcknowledged)
    #expect(p.rebounceInterval == 20 && p.waitingGrace == 5 && p.notifyOnceHold == 5)
    #expect(p.soundEnabled && p.volume == 0.8 && p.soundID == "thock")
    #expect(!p.soundOnRebounce)
    #expect(!p.launchAtLogin && !p.onboardingDone)
    #expect(p.snoozeMode == nil && p.snoozeUntil == nil)
}

@Test func partialJSONKeepsOtherDefaults() throws {
    let p = try JSONDecoder().decode(AppPreferences.self, from: Data(#"{"soundID":"pen","alertMode":"notifyOnce"}"#.utf8))
    #expect(p.soundID == "pen" && p.alertMode == .notifyOnce && p.rebounceInterval == 20)
}

@Test func preferencesRoundTrip() throws {
    var p = AppPreferences()
    p.alertMode = .notifyOnce
    p.volume = 0.3
    p.soundOnRebounce = true
    p.snoozeMode = .soundAndJump
    p.snoozeUntil = Date(timeIntervalSince1970: 1234)
    #expect(try JSONDecoder().decode(AppPreferences.self, from: JSONEncoder().encode(p)) == p)
}
