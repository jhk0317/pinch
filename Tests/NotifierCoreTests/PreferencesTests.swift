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
    #expect(p.quietWhileSharing && p.sharingQuietMode == .both)
    #expect(p.claudeSettingsPath == nil)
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
    p.claudeSettingsPath = "/Users/me/cfg/settings.json"
    p.snoozeMode = .soundAndJump
    p.snoozeUntil = Date(timeIntervalSince1970: 1234)
    #expect(try JSONDecoder().decode(AppPreferences.self, from: JSONEncoder().encode(p)) == p)
}

@Test func quietRulesCombineSnoozeAndSharing() {
    let now = Date(timeIntervalSince1970: 100)
    var p = AppPreferences()
    #expect(!p.mutesSound(at: now, sharing: false) && !p.stopsJump(at: now, sharing: false))
    #expect(p.mutesSound(at: now, sharing: true) && p.stopsJump(at: now, sharing: true))
    p.sharingQuietMode = .muteSound
    #expect(p.mutesSound(at: now, sharing: true) && !p.stopsJump(at: now, sharing: true))
    p.sharingQuietMode = .noJump
    #expect(!p.mutesSound(at: now, sharing: true) && p.stopsJump(at: now, sharing: true))
    p.quietWhileSharing = false
    #expect(!p.mutesSound(at: now, sharing: true) && !p.stopsJump(at: now, sharing: true))
    p.snoozeMode = .soundOnly
    p.snoozeUntil = Date(timeIntervalSince1970: 200)
    #expect(p.mutesSound(at: now, sharing: false) && !p.stopsJump(at: now, sharing: false))
    p.snoozeMode = .soundAndJump
    #expect(p.mutesSound(at: now, sharing: false) && p.stopsJump(at: now, sharing: false))
}
