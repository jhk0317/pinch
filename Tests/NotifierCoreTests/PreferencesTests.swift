import Foundation
import Testing
@testable import NotifierCore

@Test func emptyJSONDecodesToDefaults() throws {
    let p = try JSONDecoder().decode(AppPreferences.self, from: Data("{}".utf8))
    #expect(p == AppPreferences())
    #expect(p.alertMode == .stayUntilAcknowledged)
    #expect(p.rebounceInterval == 20 && p.waitingGrace == 5 && p.notifyOnceHold == 5)
    #expect(p.soundEnabled && p.volume == 0.8 && p.soundID == "babble" && p.soundID == SoundCatalog.defaultID)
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

// MARK: usage (spec §5.11)

@Test func usageSettingsDefaultForPeopleUpdatingFromOlderVersions() throws {
    let p = try JSONDecoder().decode(AppPreferences.self, from: Data(#"{"soundID":"pen"}"#.utf8))
    #expect(p.usageMenuBar == .always && p.usageInTerminal && p.usageLimitBack && !p.usageOfferDismissed && !p.usageUnderOwnLine)
    #expect(p.usageMenuBarFigure == .auto)
    #expect(p.sessionThresholds == [80, 100] && p.weeklyThresholds == [80, 100])
}

@Test func usageSettingsRoundTrip() throws {
    var p = AppPreferences()
    p.usageMenuBar = .whenWarning
    p.usageMenuBarFigure = .both
    p.usageInTerminal = false
    p.sessionThresholds = [50, 90]
    p.weeklyThresholds = []
    p.usageLimitBack = false
    p.usageOfferDismissed = true
    p.usageUnderOwnLine = true
    #expect(try JSONDecoder().decode(AppPreferences.self, from: JSONEncoder().encode(p)) == p)
}

@Test func usageRefreshDefaultsToEveryMinuteAndRoundTrips() throws {
    let old = try JSONDecoder().decode(AppPreferences.self, from: Data(#"{"soundID":"pen"}"#.utf8))
    #expect(old.usageRefreshInterval == 60)
    let off = try JSONDecoder().decode(AppPreferences.self, from: Data(#"{"usageRefreshInterval":0}"#.utf8))
    #expect(off.usageRefreshInterval == 0)
}

@Test func startNextSessionIsOnForEveryoneAndRoundTrips() throws {
    #expect(AppPreferences().startNextSession)
    let old = try JSONDecoder().decode(AppPreferences.self, from: Data(#"{"soundID":"pen"}"#.utf8))
    #expect(old.startNextSession)   // people updating from a version without it get it on
    let off = try JSONDecoder().decode(AppPreferences.self, from: Data(#"{"startNextSession":false}"#.utf8))
    #expect(!off.startNextSession)
    #expect(try JSONDecoder().decode(AppPreferences.self, from: JSONEncoder().encode(off)) == off)
}
