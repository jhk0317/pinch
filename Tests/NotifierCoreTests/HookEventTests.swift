import Foundation
import Testing
@testable import NotifierCore

private func sampleEvent() -> HookEvent {
    HookEvent(ts: 10, event: "Stop", sessionID: "s-2", cwd: "/a/b", origin: Origin(entrypoint: "cli"))
}

@Test func decodesStopFixture() throws {
    let e = try JSONDecoder().decode(HookEvent.self, from: fixture("event-stop-v1.json"))
    #expect(e.v == 1 && e.event == "Stop" && e.sessionID == "s-1" && e.backgroundTaskCount == 0)
    #expect(e.origin.itermSessionID == "w0t1p0:6F1C2D3E-0000-4000-8000-ABCDEFABCDEF")
    #expect(e.origin.claudePID == 4242 && e.origin.attended == true)
}

@Test func encodesExactKeys() throws {
    let json = try JSONSerialization.jsonObject(with: JSONEncoder().encode(sampleEvent())) as! [String: Any]
    #expect(Set(json.keys).isSuperset(of: ["v", "ts", "event", "session_id", "origin"]))
    #expect(json["sessionID"] == nil)
    let origin = json["origin"] as! [String: Any]
    #expect(origin["entrypoint"] as? String == "cli")
}

@Test func roundTrips() throws {
    let data = try JSONEncoder().encode(sampleEvent())
    #expect(try JSONDecoder().decode(HookEvent.self, from: data) == sampleEvent())
}

@Test(arguments: [
    (Origin(entrypoint: nil), true),
    (Origin(entrypoint: "cli"), true),
    (Origin(entrypoint: "claude-vscode"), true),
    (Origin(entrypoint: "sdk-ts"), false),
    (Origin(entrypoint: "sdk-cli"), false),
    // Background-hosted interactive sessions and bg spares report attended=0 (docs/verification.md).
    (Origin(entrypoint: "cli", attended: false), true),
    (Origin(entrypoint: "claude-desktop"), true),
    (Origin(entrypoint: "sdk-py", attended: true), false),
])
func interactivity(origin: Origin, expected: Bool) {
    #expect(Interactivity.isInteractive(origin) == expected)
}

@Test func pathsFromHelperLocation() {
    let p = AppPaths(helperExecutable: URL(fileURLWithPath: "/tmp/r oot/bin/notifier-hook"))
    #expect(p.root.path == "/tmp/r oot")
    #expect(p.events.path == "/tmp/r oot/events")
    #expect(p.hookExecutable.path == "/tmp/r oot/bin/notifier-hook")
    #expect(p.stateFile.lastPathComponent == "state.json")
}

@Test func rootOverride() {
    #expect(AppPaths.default(appName: "Pinch", environment: ["NOTIFIER_ROOT": "/tmp/x"]).root.path == "/tmp/x")
}

@Test func defaultRootIsApplicationSupport() {
    let p = AppPaths.default(appName: "Pinch", environment: [:])
    #expect(p.root.path.hasSuffix("/Library/Application Support/Pinch"))
}
