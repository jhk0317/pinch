# Menu-bar Clawd Session Notifier Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Build a macOS menu-bar app that tracks Claude Code sessions through user-level hooks. When a session finishes or needs approval, Clawd jumps down from the menu bar with a sound and a bubble naming the session, and clicking takes the user to that exact terminal tab.

**Architecture:** A SwiftPM package with three targets.
- `NotifierCore` is pure logic and holds all the tested code: event schema, session state machine, attention policy, the settings.json installer, the skin and the sound catalog.
- `notifier-hook` is a tiny helper. Claude Code runs it asynchronously, and it drops one slim JSON event file into a spool directory.
- `NotifierApp` is the AppKit/SwiftUI app. It drains the spool, feeds Core, and renders the status item, the menu, the jump-out overlay, the sounds, the navigation, the settings and the onboarding.

`scripts/bundle.sh` assembles and signs the `.app`.

**Tech Stack:**
- Swift 6 with swift-tools-version 6.0, macOS 14+.
- Swift Testing (`import Testing`, `swift test`).
- AppKit (NSStatusItem, NSMenu, NSPanel, Core Animation), SwiftUI for the settings and onboarding windows.
- AVFoundation, NSAppleScript, ServiceManagement (SMAppService).
- Node 22 + `node-web-audio-api@2.3.0` for offline sound rendering. This is dev-only, and the rendered WAVs are committed.

**Spec:** `docs/superpowers/specs/2026-11-29-menubar-clawd-design.md` (Korean). The mockups and the WebAudio synth source live in `docs/superpowers/specs/2026-11-29-menubar-clawd-mockups/`.

## Global Constraints

- macOS deployment target: 14.0. Not sandboxed. Hardened runtime with `com.apple.security.automation.apple-events`.
- Product name is a placeholder, `Pinch`, with bundle id `dev.example.pinch`, version `0.1.0`. Both are defined once in `Config/app.env`. No product name, bundle id or repo name may contain "Claude" or "Clawd" (spec §5.8).
- Module names stay neutral: `NotifierCore`, `notifier-hook`, `NotifierApp`.
- Data root: `~/Library/Application Support/<APP_NAME>/`, containing `events/`, `bin/notifier-hook` and `state.json`. Both binaries accept a `NOTIFIER_ROOT` env override, used for tests and dev.
- Hooks are installed into `~/.claude/settings.json` for exactly these events: `SessionStart, UserPromptSubmit, PreToolUse, PostToolUse, PostToolUseFailure, PermissionRequest, Notification, Stop, SessionEnd`.
  - Every entry is `{"type":"command","command":"\"<root>/bin/notifier-hook\"","async":true,"timeout":10}`.
  - `matcher: "*"` goes on `PreToolUse, PostToolUse, PostToolUseFailure, PermissionRequest, Notification`. Other events get no matcher.
- The hook helper must always exit 0, write ≤ 4 KB per event and finish in < 50 ms.
- Defaults (spec §5, §9):
  - alert mode `stayUntilAcknowledged` (B-2), rebounce 20 s with no sound, waiting grace 5 s, B-1 on-screen hold 3.5 s
  - sound on, volume 0.8, sound id `thock`
  - bubble max visible lines 5, then a `+N` row
- The overlay never becomes key or main, never activates the app, is visible over full-screen apps on all Spaces, and lets clicks pass through everywhere except Clawd and the bubble.
- "Looking at it" is decided only for iTerm2 and Terminal.app. Anything ambiguous alerts.
- UI copy is ko and en (`Resources/{ko,en}.lproj/Localizable.strings`). Bubble copy has no "click to jump" hint.
- README must say: "Unofficial; not affiliated with Anthropic. Clawd is a trademark of Anthropic, PBC." All character art lives only in `Resources/Skins/clawd/`.

## Review Focus

1. **`~/.claude/settings.json` in an unusual shape.** It may be a symlink into a dotfiles repo, have no `hooks` key, or already hold the user's hooks on the same events (this machine has a gstack `Stop` hook). Expected: we write through to the link target, keep every existing entry and the key order, back up first, and uninstall restores the original content. Tests: Task 6.
2. **Spaces and non-ASCII in paths.** Examples are `Application Support` and `~/Desktop/내 프로젝트`. Expected: the hook command is quoted, the display name is correct, and AppleScript strings are escaped. `open` runs with an argument array and no shell. Tests: Tasks 4, 6, 10.
3. **Huge or chatty payloads.** A multi-MB `tool_response` must still produce an event of ≤ 4 KB. A burst of 500 `PreToolUse` after a `Stop` must yield a single retract and no new alert. Tests: Tasks 3, 4.
4. **Restart with a backlog, or a dead session.** Expected: no storm of jumps after a launch or reboot (quiet catch-up). A session whose claude process died without `SessionEnd` disappears. Tests: Tasks 4, 5.
5. **Already watching the session, or approval granted within the grace window.** Expected: no alert. If focus can't be determined, alert. Tests: Tasks 5, 10.

---

## File Structure

```
Package.swift
Config/app.env                         APP_NAME, BUNDLE_ID, VERSION
Sources/NotifierCore/
  Events/HookEvent.swift               HookEvent, Origin (spool schema v1)
  Events/HookPayload.swift             raw Claude Code payload + env -> HookEvent
  Events/EventSpool.swift              atomic write / ordered drain
  Events/Interactivity.swift           interactive vs -p/SDK filter
  Sessions/Session.swift               Session, SessionState
  Sessions/SessionStore.swift          reducer -> [StoreEffect], prune, naming, ordering
  Attention/Preferences.swift          AppPreferences, AlertMode, SnoozeMode
  Attention/AttentionCenter.swift      lines, grace, rebounce, snooze -> [PresentationCommand]
  Attention/Snapshot.swift             persisted store + lines
  Install/OrderedJSON.swift            order-preserving JSON parse/serialize
  Install/HookInstaller.swift          merge/unmerge our hook entries
  Install/SettingsFile.swift           symlink-safe read/backup/write
  Navigation/NavigationTarget.swift    origin -> iterm/terminal/vscode/activate, AppleScript sources, app labels
  Skin/Skin.swift                      skin.json model + validation
  Sounds/SoundCatalog.swift            10 sound ids, default, file lookup
  Support/AppPaths.swift               data-root layout
  Support/ProcessInspector.swift       ancestor pids, process names, tty (sysctl)
Sources/notifier-hook/main.swift       stdin -> HookPayload -> EventSpool; always exit 0
Sources/NotifierApp/
  main.swift, AppDelegate.swift, AppModel.swift, SpoolWatcher.swift, L10n.swift
  StatusItemController.swift, MenuBuilder.swift, SpriteRenderer.swift
  OverlayController.swift, BubbleView.swift, MotionScript.swift, SoundPlayer.swift
  AppleScriptRunner.swift, SessionNavigator.swift, FocusProbe.swift
  HookSetup.swift, LoginItem.swift, PreferencesStore.swift
  Settings/SettingsView.swift, Settings/SettingsWindowController.swift
  Onboarding/OnboardingView.swift, Onboarding/OnboardingWindowController.swift
Resources/
  Info.plist.template, Notifier.entitlements
  Skins/clawd/skin.json
  Sounds/<id>/{done,wait}-{1..4}.wav
  en.lproj/Localizable.strings, ko.lproj/Localizable.strings
Tests/NotifierCoreTests/*.swift, Tests/NotifierCoreTests/Fixtures/*.json
tools/spike/log_hook.py, tools/spike/spike_settings.py
tools/sounds/package.json, synth.mjs, render.mjs, wav.mjs
scripts/bundle.sh, scripts/send-test-event.sh, scripts/notarize.sh
docs/event-schema.md, docs/verification.md, README.md
```

---

### Task 1: Verification spike (spec §8)

Some checks need the user at the keyboard. Run the agent-runnable parts first, then hand the checklist to the user.

**Files:**
- Create: `tools/spike/log_hook.py`, `tools/spike/spike_settings.py`, `docs/verification.md`

**Interfaces:**
- Produces: `docs/verification.md`. Later tasks read these decisions from it:
  - the **interactive entrypoint rule** (Task 2)
  - the **ancestor rule for the claude pid** (Task 3)
  - the **shapes of `background_tasks` and `session_crons`** (Tasks 3, 4)
  - the **Desktop-app verdict**, supported or dropped (Task 12)
  - the **bundle ids** seen for each client (Task 10)

- [ ] **Step 1: Write `tools/spike/log_hook.py`** (`#!/usr/bin/python3`).
  - It reads stdin and appends one JSON line to `~/Library/Logs/notifier-spike.jsonl`.
  - The line contains: `{payload, env: {TERM_PROGRAM, ITERM_SESSION_ID, TERM_SESSION_ID, __CFBundleIdentifier, CLAUDE_CODE_ENTRYPOINT, CLAUDE_PROJECT_DIR}, ancestors: [{pid, comm, tty}] ×4 via ps}`.
  - It always exits 0.
- [ ] **Step 2: Write `tools/spike/spike_settings.py install|uninstall`.**
  - `install` backs up `~/.claude/settings.json` to `settings.json.spike-bak`, then appends an async entry pointing at log_hook.py for the 9 Global Constraints events plus `SubagentStop`.
  - `uninstall` removes every entry whose command contains `log_hook.py`.
- [ ] **Step 3: Install and run the agent-side scenarios.**
  - Run: `python3 tools/spike/spike_settings.py install && claude -p "reply with ok"`
  - Expected: the log gains `SessionStart`/`UserPromptSubmit`/`Stop` lines. Record their `CLAUDE_CODE_ENTRYPOINT` and the transcript's first-line `entrypoint`.
- [ ] **Step 4: Ask the user to run these scenarios, then read the log.** All are in new sessions.
  - (a) iTerm: send a prompt that needs a Bash permission, approve it. Repeat and deny it.
  - (b) iTerm: press Esc mid-response. Record which hook events fire, if any, and the exact text the transcript's last JSONL lines contain after the interrupt.
  - (c) iTerm: ask Claude to start `sleep 60` in the background and end its turn. Then run `/loop 1m say hi` for two cycles.
  - (d) A VS Code extension session.
  - (e) A Claude desktop app Code-tab session.
  - (f) A Terminal.app session.
- [ ] **Step 5: Fill in `docs/verification.md`.** One answer per question.
  - Spec §8 Q1–Q6.
  - The exact values for every row of spec §5.4's table.
  - The rule for picking the claude pid from the ancestors (expected: the first ancestor whose `comm` is `claude`).
  - Whether `PermissionRequest` precedes `Notification(permission_prompt)`, and which event follows a denial.
- [ ] **Step 6: Uninstall and prove settings.json is restored.**
  - Run: `python3 tools/spike/spike_settings.py uninstall && diff ~/.claude/settings.json ~/.claude/settings.json.spike-bak && echo RESTORED`
  - Expected: `RESTORED`.
- [ ] **Step 7: Commit.** Run `git add tools/spike docs/verification.md && git commit -m "spike: verify hook payloads across clients"`.

### Task 2: Package scaffold, event schema, interactivity, paths

**Files:**
- Create: `Package.swift`, `Config/app.env`, `Sources/NotifierCore/Events/HookEvent.swift`, `Sources/NotifierCore/Events/Interactivity.swift`, `Sources/NotifierCore/Support/AppPaths.swift`, `docs/event-schema.md`
- Test: `Tests/NotifierCoreTests/HookEventTests.swift`, `Tests/NotifierCoreTests/Fixtures/event-stop-v1.json`

**Interfaces:**
- Produces:
  - `public struct Origin: Codable, Equatable, Sendable { termProgram: String?; itermSessionID: String?; termSessionID: String?; bundleID: String?; entrypoint: String?; claudePID: Int32?; tty: String? }`
  - `public struct HookEvent: Codable, Equatable, Sendable { v: Int; ts: Double; event: String; sessionID: String; cwd: String?; transcriptPath: String?; prompt: String?; notificationType: String?; message: String?; toolName: String?; source: String?; reason: String?; backgroundTaskCount: Int?; sessionCronCount: Int?; origin: Origin }`
  - JSON keys are explicit CodingKeys, not a key strategy: `v, ts, event, session_id, cwd, transcript_path, prompt, notification_type, message, tool_name, source, reason, background_task_count, session_cron_count, origin{term_program, iterm_session_id, term_session_id, bundle_id, entrypoint, claude_pid, tty}`.
  - `public enum Interactivity { static func isInteractive(_ origin: Origin) -> Bool }`
  - `public struct AppPaths { init(root: URL); init(helperExecutable: URL); static func `default`(appName: String, environment: [String:String]) -> AppPaths; root, events, bin, hookExecutable, stateFile: URL }`

- [ ] **Step 1: Write `Package.swift`.**
  - Targets: `NotifierCore` (library), `notifier-hook` (executable → Core), `NotifierApp` (executable → Core, with an empty `main.swift` for now), `NotifierCoreTests` (with `resources: [.copy("Fixtures")]`).
  - Set platforms to `.macOS(.v14)`.
  - Append `build/` and `tools/sounds/node_modules/` to `.gitignore`.
- [ ] **Step 2: Write failing tests.**
```swift
@Test func decodesStopFixture() throws {
  let e = try JSONDecoder().decode(HookEvent.self, from: fixture("event-stop-v1.json"))
  #expect(e.v == 1 && e.event == "Stop" && e.sessionID == "s-1" && e.backgroundTaskCount == 0)
  #expect(e.origin.itermSessionID == "w0t1p0:6F1C2D3E-0000-4000-8000-ABCDEFABCDEF")
}
@Test func encodesExactKeys() throws {   // keys listed in Interfaces, nothing else
  let json = try JSONSerialization.jsonObject(with: JSONEncoder().encode(sampleEvent())) as! [String: Any]
  #expect(Set(json.keys).isSuperset(of: ["v","ts","event","session_id","origin"]))
  #expect(json["sessionID"] == nil)
}
@Test(arguments: [(nil, true), ("cli", true), ("claude-vscode", true), ("sdk-ts", false), ("sdk-cli", false)])
func interactivity(entry: String?, expected: Bool) { #expect(Interactivity.isInteractive(Origin(entrypoint: entry)) == expected) }
@Test func pathsFromHelperLocation() {
  let p = AppPaths(helperExecutable: URL(fileURLWithPath: "/tmp/r oot/bin/notifier-hook"))
  #expect(p.root.path == "/tmp/r oot" && p.events.path == "/tmp/r oot/events" && p.stateFile.lastPathComponent == "state.json")
}
@Test func rootOverride() { #expect(AppPaths.default(appName: "Pinch", environment: ["NOTIFIER_ROOT": "/tmp/x"]).root.path == "/tmp/x") }
```
- [ ] **Step 3: Run the tests.** Run `swift test --filter HookEventTests`. Expected: FAIL (types missing).
- [ ] **Step 4: Implement the Interfaces.**
  - `Interactivity.isInteractive` returns false when `entrypoint` has the prefix `sdk`. If `docs/verification.md` records different `-p`/SDK values, use those instead and update the test arguments.
  - `Origin` gets a memberwise init with all parameters defaulting to nil.
  - Write `docs/event-schema.md` to document schema v1 field by field. This is the contract the Windows version will reuse.
- [ ] **Step 5: Run the tests.** Run `swift test --filter HookEventTests`. Expected: PASS.
- [ ] **Step 6: Commit.** Message: `feat(core): event schema v1, interactivity, app paths`.

### Task 3: Hook helper, payload slimming, spool

**Files:**
- Create: `Sources/NotifierCore/Events/HookPayload.swift`, `Sources/NotifierCore/Events/EventSpool.swift`, `Sources/NotifierCore/Support/ProcessInspector.swift`, `Sources/notifier-hook/main.swift`
- Test: `Tests/NotifierCoreTests/HookPayloadTests.swift`, `Tests/NotifierCoreTests/EventSpoolTests.swift`, `Fixtures/payload-*.json` (stop, permission-request, post-tool-use-huge generated in the test, notification)

**Interfaces:**
- Consumes: `HookEvent`, `Origin`, `AppPaths` (Task 2).
- Produces:
  - `public enum HookPayload { static func makeEvent(payload: Data, environment: [String:String], claudePID: Int32?, tty: String?, now: Date) throws -> HookEvent }`
  - `public enum HookPayloadError: Error { case notJSON, missingField(String) }`
  - `public struct EventSpool { init(directory: URL); func write(_ e: HookEvent) throws; func drain() throws -> [HookEvent] }`
  - `public enum ProcessInspector { static func parentPID(of: Int32) -> Int32?; static func name(of: Int32) -> String?; static func ttyPath(of: Int32) -> String?; static func claudeAncestor(startingAt: Int32, maxDepth: Int = 4) -> Int32? }`

- [ ] **Step 1: Write failing tests** for `makeEvent`.
  - `hook_event_name` maps to `event`, `session_id` to `sessionID`, and so on for every field in Task 2.
  - The env vars map to Origin: `TERM_PROGRAM`, `ITERM_SESSION_ID`, `TERM_SESSION_ID`, `__CFBundleIdentifier`, `CLAUDE_CODE_ENTRYPOINT`.
  - `background_tasks: [{…},{…}]` gives 2, `{a:…,b:…,c:…}` gives 3, an integer 4 gives 4, and absent gives nil. `session_crons` follows the same rules. Adjust these to the shapes recorded in `docs/verification.md`.
  - `prompt` and `message` are truncated to 200 `Character`s, with "…" appended when cut. A test uses a 500-character Korean string and expects `count == 201` and `last == "…"`.
  - A `PostToolUse` payload with a 5 MB `tool_response` encodes to < 4096 bytes.
  - Non-JSON input throws `.notJSON`. A missing `session_id` or `hook_event_name` throws `.missingField`.
- [ ] **Step 2: Write failing tests** for `EventSpool`.
  - Writing 3 events with an identical `ts` drains them in write order and leaves the directory empty.
  - Events with ts 9.0 and 10.0 drain in numeric order.
  - A `.tmp-*` file is ignored. An undecodable `x.json` is deleted and skipped.
  - File names follow `String(format: "%020lld-%010d-%06d.json", tsNanos, pid, seq)`, where `seq` is a per-process atomic counter starting at a random value.
  - Writes are atomic: data goes to `.tmp-<name>`, then `rename`.
- [ ] **Step 3: Write a failing test** for `ProcessInspector`. `name(of: getpid())` is non-empty, `parentPID(of: getpid())` is non-nil, and `claudeAncestor(startingAt: getpid())` does not crash and may be nil.
- [ ] **Step 4: Run the tests.** Run `swift test --filter "HookPayloadTests|EventSpoolTests"`. Expected: FAIL.
- [ ] **Step 5: Implement.**
  - `ProcessInspector` uses `sysctl([CTL_KERN, KERN_PROC, KERN_PROC_PID, pid])`. It reads `kp_eproc.e_ppid`, `kp_proc.p_comm` and `kp_eproc.e_tdev`, and turns the device into a path with `devname(dev, S_IFCHR)`, giving `/dev/<name>`. When `e_tdev` is `NODEV`, the tty is nil.
  - `claudeAncestor` returns the first ancestor whose name is `claude`. If `docs/verification.md` says otherwise, follow that.
  - `main.swift`:
    - Read stdin to EOF.
    - Resolve `AppPaths` from the `NOTIFIER_ROOT` env if set, else from `Bundle.main.executableURL`.
    - Create `events/` if missing, run `makeEvent`, then `EventSpool.write`.
    - Wrap everything in `do/catch` and always call `exit(0)`.
- [ ] **Step 6: Run the tests.** Run the same filter. Expected: PASS.
- [ ] **Step 7: Integration and timing check.**
  - Run:
    ```
    swift build -c release --product notifier-hook && R=$(mktemp -d) && mkdir -p $R/bin && cp .build/release/notifier-hook $R/bin/ && time (cat Tests/NotifierCoreTests/Fixtures/payload-stop.json | $R/bin/notifier-hook) && ls $R/events
    ```
  - Expected: exactly one `*.json`, `real` < 0.05 s, exit status 0. Also run with garbage input (`echo nope | $R/bin/notifier-hook; echo $?`). Expected: `0`.
- [ ] **Step 8: Commit.** Message: `feat(hook): slim payload helper with atomic spool`.

### Task 4: Session state machine

**Files:**
- Create: `Sources/NotifierCore/Sessions/Session.swift`, `Sources/NotifierCore/Sessions/SessionStore.swift`
- Test: `Tests/NotifierCoreTests/SessionStoreTests.swift`

**Interfaces:**
- Consumes: `HookEvent`, `Origin`, `Interactivity` (Task 2).
- Produces:
  - `public enum SessionState: String, Codable, Sendable { case idle, working, done, waiting, backgroundWait, looping }`
  - `public struct Session: Codable, Equatable, Sendable { id: String; cwd: String; state: SessionState; stateSince: Date; lastEventAt: Date; lastPrompt: String?; waitingDetail: String?; origin: Origin }`
  - `public enum AlertKind: String, Codable, Sendable { case done, waiting }`
  - `public enum StoreEffect: Equatable, Sendable { case raise(sessionID: String, kind: AlertKind, at: Date); case retract(sessionID: String) }`
  - `public struct SessionStore: Codable, Equatable, Sendable { private(set) var sessions: [String: Session]; init(); mutating func apply(_ e: HookEvent, waitingGrace: TimeInterval) -> [StoreEffect]; mutating func prune(now: Date, isAlive: (Int32) -> Bool, idleTimeout: TimeInterval = 86_400) -> [StoreEffect]; mutating func markInterrupted(_ id: String, now: Date) -> [StoreEffect]; func displayName(for id: String) -> String; var orderedForMenu: [Session] }`
  - `public enum TranscriptProbe { static let interruptMarker: String; static func wasInterrupted(tail: String) -> Bool }`. Esc fires no `Stop` (spec §5.1). The marker is `"[Request interrupted by user"` unless `docs/verification.md` records otherwise. `wasInterrupted` is true when the last JSONL line of `tail` that contains a `"type"` field also contains the marker.

**Transition rules.** These are the test table. "Leaving" means moving from done or waiting to any other state, and leaving always emits `.retract(id)`. Every event updates `lastEventAt`, and `cwd` takes the latest non-nil value.

| Event | Resulting state | Effects |
|---|---|---|
| `SessionStart` | upsert, `idle` | none |
| `UserPromptSubmit` | `working`, `lastPrompt = prompt` | `.retract` |
| `Stop` with bg>0 | `backgroundWait` | `.retract` |
| `Stop` with bg 0/nil, cron>0 | `looping` | `.retract` |
| `Stop` otherwise | `done` | `.raise(.done, at: ts)` |
| `PermissionRequest` | `waiting`, `waitingDetail = toolName` | `.raise(.waiting, at: ts + grace)` |
| `Notification` `elicitation_dialog` / `elicitation_url_dialog` | `waiting` | `.raise(.waiting, at: ts + grace)` |
| `Notification` `permission_prompt`, not already waiting | `waiting` | `.raise(.waiting, at: ts)` |
| `Notification` `permission_prompt`, already waiting | unchanged | none |
| `Notification`, other types (incl. `idle_prompt`) | ignored | none |
| `PostToolUse` / `PostToolUseFailure` from `waiting/done/backgroundWait/looping/idle` | `working` | `.retract` |
| `PreToolUse` from `done/backgroundWait/looping/idle` | `working` | `.retract` |
| `PreToolUse` from `waiting` | unchanged (it precedes the permission request) | none |
| `SessionEnd` | removed | `.retract` |
| Non-interactive origin, or unknown event name | ignored entirely, no session created | none |

- [ ] **Step 1: Write failing tests.** Write one `@Test` per table row, plus the following.
  - `unknownSessionIsUpserted`: a `Stop` with no prior `SessionStart` creates the session and raises.
  - `burstAfterStop`: `Stop`, then 500 × `PreToolUse`. The total effects are `[.raise(.done), .retract]` and the state is `working`.
  - `displayNameUsesFolder`: cwd `/Users/j/Desktop/내 프로젝트` gives `"내 프로젝트"`.
  - `duplicateNamesGetPromptSuffix`: two sessions in `/a/api` with prompts "fix login" and "write docs" give `"api · fix login"` and `"api · write docs"`. Use the first 20 Characters of the prompt. A session with no prompt keeps the bare name.
  - `orderedForMenu`: the order is done/waiting (newest `stateSince` first), then working, backgroundWait, looping, idle.
  - `pruneDeadProcess`: `isAlive` returns false for the claudePID, so the session is removed and `.retract` is emitted. A nil pid is never pruned by liveness.
  - `pruneIdle`: an idle session with `lastEventAt` older than 24 h is removed.
  - `markInterruptedOnlyFromWorking`: a working session goes to `idle` with no raise, and any other state is unchanged.
  - `TranscriptProbe`: a tail whose last entry is the interrupt line gives true, and a tail where an assistant message follows the marker gives false.
- [ ] **Step 2: Run the tests.** Run `swift test --filter SessionStoreTests`. Expected: FAIL.
- [ ] **Step 3: Implement** `SessionStore` per the table. Timestamps are `Date(timeIntervalSince1970: e.ts)`.
- [ ] **Step 4: Run the tests.** Expected: PASS.
- [ ] **Step 5: Commit.** Message: `feat(core): session state machine`.

### Task 5: Preferences, attention policy, snapshot

**Files:**
- Create: `Sources/NotifierCore/Attention/Preferences.swift`, `Sources/NotifierCore/Attention/AttentionCenter.swift`, `Sources/NotifierCore/Attention/Snapshot.swift`
- Test: `Tests/NotifierCoreTests/AttentionCenterTests.swift`, `Tests/NotifierCoreTests/PreferencesTests.swift`

**Interfaces:**
- Consumes: `StoreEffect`, `AlertKind`, `SessionStore` (Task 4).
- Produces:
  - `public enum AlertMode: String, Codable { case stayUntilAcknowledged, notifyOnce }`
  - `public enum SnoozeMode: String, Codable { case soundOnly, soundAndJump }`
  - `public struct AppPreferences: Codable, Equatable { alertMode = .stayUntilAcknowledged; rebounceInterval: TimeInterval = 20; waitingGrace: TimeInterval = 5; notifyOnceHold: TimeInterval = 3.5; soundEnabled = true; volume: Double = 0.8; soundID = "thock"; launchAtLogin = false; onboardingDone = false; snoozeMode: SnoozeMode? = nil; snoozeUntil: Date? = nil }`. Decoding must tolerate missing keys: `{}` decodes to the defaults.
  - `public struct AttentionLine: Codable, Equatable, Sendable { sessionID: String; kind: AlertKind; raisedAt: Date }`
  - `public enum PresentationCommand: Equatable, Sendable { case jumpOut(lines: [AttentionLine], overflow: Int, sound: AlertKind?); case update(lines: [AttentionLine], overflow: Int, hop: Bool, sound: AlertKind?); case rebounce; case returnToMenuBar }`
  - `public struct AttentionCenter: Codable, Equatable`, with these members:
    - `init()`
    - `var lines: [AttentionLine]` (all unacknowledged, oldest first)
    - `var visibleLines: [AttentionLine]` (the first 5)
    - `var overflow: Int`
    - `var newestLine: AttentionLine?`
    - `var isOut: Bool`
    - `var badgeCount: Int` (equals `lines.count`)
    - `mutating func handle(_ effects: [StoreEffect], prefs: AppPreferences, now: Date, quiet: Bool = false, isLookingAt: (String) -> Bool) -> [PresentationCommand]`
    - `mutating func tick(prefs: AppPreferences, now: Date, isLookingAt: (String) -> Bool) -> [PresentationCommand]`
    - `mutating func acknowledge(sessionID: String, prefs: AppPreferences, now: Date) -> [PresentationCommand]`
  - `isOut` is not persisted; it decodes to false.
  - `public struct Snapshot: Codable { store: SessionStore; attention: AttentionCenter; static func load(from: URL) -> Snapshot?; func save(to: URL) throws }`. A corrupt or missing file gives nil.

**Policy rules.** These are the test list.
- **Raises:**
  - A raise with `at <= now` is due immediately. A raise with `at > now` is held in a private `scheduled` list until `tick` reaches `at`.
  - When a raise becomes due and `isLookingAt(id)` is true, it is dropped silently.
  - Otherwise it appends a line. Only one line exists per session, and a newer raise replaces the kind and the time.
- **Sound** is `kind` of the newest added line. It is nil when `!soundEnabled` or when a snooze is active (either mode).
- **New lines, not snoozed in `soundAndJump`:**
  - Not out: `.jumpOut`, and `isOut` becomes true.
  - Already out: `.update(hop: true)`.
- **Snooze in `soundAndJump`:** lines accumulate and no commands are issued. When `tick` sees `now >= snoozeUntil`, the snooze is over. If there are lines, emit one `.jumpOut` with sound per `soundEnabled`. Clearing the snooze fields is the app's job.
- **`.retract`** removes the line and the scheduled raise. If no lines remain and the center is out, emit `.returnToMenuBar`. Otherwise emit `.update(hop: false, sound: nil)`.
- **`acknowledge`** follows the same rule as a retract.
- **`tick` also:**
  - auto-acknowledges any line whose `isLookingAt` is true;
  - in `stayUntilAcknowledged` mode while out and not snoozed, emits `.rebounce` when `now - lastHop >= rebounceInterval` (`lastHop` is set by jumpOut, update(hop) and rebounce);
  - in `notifyOnce` mode while out, emits `.returnToMenuBar` when `now - jumpedAt >= notifyOnceHold`. The lines stay, so the badge stays.
- **`quiet: true`** (backlog catch-up) appends due lines but issues no commands.

- [ ] **Step 1: Write failing tests**, one per rule above.
  - The B-1 test checks that `badgeCount` stays at 1 after `.returnToMenuBar`.
  - The overflow test uses 7 lines and expects `visibleLines.count == 5` and `overflow == 2`.
  - `PreferencesTests`: `{}` decodes to the defaults, and an encode/decode round trip is equal.
  - `Snapshot`: a round trip works, and a garbage file gives nil.
- [ ] **Step 2: Run the tests.** Run `swift test --filter "AttentionCenterTests|PreferencesTests"`. Expected: FAIL.
- [ ] **Step 3: Implement** per the rules.
- [ ] **Step 4: Run the tests.** Expected: PASS.
- [ ] **Step 5: Commit.** Message: `feat(core): attention policy, preferences, snapshot`.

### Task 6: Order-preserving JSON, hook installer, settings file

**Files:**
- Create: `Sources/NotifierCore/Install/OrderedJSON.swift`, `Sources/NotifierCore/Install/HookInstaller.swift`, `Sources/NotifierCore/Install/SettingsFile.swift`
- Test: `Tests/NotifierCoreTests/InstallerTests.swift`, `Fixtures/settings-user.json` (a copy of this machine's current `~/.claude/settings.json` shape with the gstack `Stop` hook, values redacted), `Fixtures/settings-broken.json`

**Interfaces:**
- Produces:
  - `public indirect enum OrderedJSON: Equatable { case object([(String, OrderedJSON)]); case array([OrderedJSON]); case string(String); case number(String); case bool(Bool); case null; static func parse(_ data: Data) throws -> OrderedJSON; func serialized() -> Data }`. Numbers keep their raw text. Output uses 2-space indentation, `": "` separators and a trailing newline.
  - `public enum HookInstaller`:
    - `static let events: [String]` (the 9 events, in Global Constraints order)
    - `static let matcherEvents: Set<String>`
    - `static func command(for helper: URL) -> String` (double-quoted path)
    - `static func install(into settings: Data?, command: String) throws -> Data`
    - `static func uninstall(from settings: Data, marker: String = "/bin/notifier-hook") throws -> Data`
    - `static func isInstalled(in settings: Data, command: String) -> Bool`
  - `public enum InstallerError: Error, Equatable { case invalidJSON, unexpectedShape(String) }`
  - `public struct SettingsFile { init(url: URL); func read() throws -> Data?; func write(_ data: Data, now: Date) throws -> URL }`. `write` returns the backup URL `<target>.bak-yyyyMMdd-HHmmss`, which is a copy of the old content. It resolves symlinks, writes atomically next to the real target, and preserves POSIX permissions.

- [ ] **Step 1: Write failing tests.**
  - `OrderedJSON`: a round trip of a fixture with out-of-alphabetical key order, `1.50`, unicode and escapes is byte-stable after one normalization. A parse error throws.
  - `installKeepsUserHooks`: after installing into `settings-user.json`, `hooks.Stop[0]` is still the gstack entry, our entries are appended, and the top-level key order is unchanged.
  - `installIsIdempotent`: `install(install(x))` equals `install(x)`, byte for byte.
  - `installIntoMissingFile`: `install(nil)` gives `{"hooks":{…9 events…}}`.
  - `entryShape`: our entries match Global Constraints exactly. `async` is true, `timeout` is 10, and the matcher is present only for `matcherEvents`.
  - `uninstallRestores`: `uninstall(install(user)) == user`, compared after parse.
  - `uninstallDropsEmptyContainers`: matcher groups, event arrays and `hooks` that become empty are removed.
  - `brokenJSONThrows`: `settings-broken.json` throws `.invalidJSON`. `{"hooks": []}` throws `.unexpectedShape("hooks")`.
  - `commandQuotesSpaces`: `command(for: /tmp/a b/bin/notifier-hook) == "\"/tmp/a b/bin/notifier-hook\""`.
  - `writeThroughSymlink`: with `link -> real/settings.json`, `write` leaves `link` a symlink, updates `real/settings.json`, creates the backup next to the target, and keeps the mode at `0600`.
- [ ] **Step 2: Run the tests.** Run `swift test --filter InstallerTests`. Expected: FAIL.
- [ ] **Step 3: Implement.**
  - Install removes our existing entries (matched by marker) before appending, which makes it idempotent.
  - `OrderedJSON` is a small recursive-descent parser over UTF-8 bytes.
- [ ] **Step 4: Run the tests.** Expected: PASS.
- [ ] **Step 5: Commit.** Message: `feat(core): order-preserving settings.json hook installer`.

### Task 7: Sound assets and catalog

**Files:**
- Create: `tools/sounds/package.json` (dependency `node-web-audio-api@2.3.0`), `tools/sounds/synth.mjs`, `tools/sounds/render.mjs`, `tools/sounds/wav.mjs`, `Resources/Sounds/**`, `Sources/NotifierCore/Sounds/SoundCatalog.swift`
- Test: `Tests/NotifierCoreTests/SoundCatalogTests.swift`

**Interfaces:**
- Produces:
  - `public struct SoundOption: Equatable { id: String; nameKey: String }`
  - `public enum SoundCatalog { static let all: [SoundOption]; static let defaultID = "thock"; static func variants(id: String, kind: AlertKind, in soundsDir: URL) -> [URL] }`. `variants` returns the files named `<kind>-<n>.wav`, sorted.
  - The ids, in order: `thock, marble, clicky, typewriter, chip, babble, kalimba, drop, knock, pen`. Each name key is `sound.<id>`.

- [ ] **Step 1: Port the synth into `synth.mjs`.**
  - Export `phrases[id][kind](env, t0) -> void`, where `env = {ctx, master, revSend, noiseBuf, rand}`.
  - Sources:
    - Ids 1–4 come verbatim from the mockups' `sound.html` (`KEYS`, `RHYTHM`, `bus`, `noise`, `tone`, plus the per-key jitter in `playSound`).
    - Ids 5–10 come verbatim from `sound-v2.html` (`P`, `bus`, `env`, `tone`, `noise`, `midi`).
    - `pen` is the **sound-v2 version**, not `sound-pen.html`.
  - Replace every `Math.random()` with `env.rand()`.
- [ ] **Step 2: Write `render.mjs`.** For each id × kind ∈ {done, wait} × n ∈ 1…4:
  - Use `OfflineAudioContext(2, 48000*3, 48000)` and `rand = mulberry32(hash(id,kind,n))`.
  - Build the chain: compressor (threshold −14, ratio 3) → destination, master gain 0.8, reverb send 0.25.
  - Generate the IR with `rand`. Ids 1–4 use 0.9 s with decay power 3.2. Ids 5–10 use 1.1 s with decay power 3.
  - Call the phrase at `t0 = 0.02`.
  - Trim trailing samples below 1e‑4, keep 30 ms of padding, and fade out the last 10 ms.
  - `wav.mjs` writes 16-bit PCM stereo to `Resources/Sounds/<id>/<kind>-<n>.wav`.
- [ ] **Step 3: Render.**
  - Run: `cd tools/sounds && npm ci && node render.mjs && ls ../../Resources/Sounds/*/*.wav | wc -l`
  - Expected: `80`.
  - Then run `afinfo Resources/Sounds/kalimba/done-1.wav | grep duration`. Expected: under 3 s.
- [ ] **Step 4: Write failing tests.** `all.map(\.id)` equals the 10 ids in order, `defaultID == "thock"`, and every id has ≥ 1 `done` and ≥ 1 `wait` variant under `Resources/Sounds` (resolve the path from `#filePath`).
- [ ] **Step 5: Implement `SoundCatalog`, then run the tests.** Run `swift test --filter SoundCatalogTests`. Expected: PASS.
- [ ] **Step 6: User listening check.**
  - Run `for i in thock chip pen; do afplay Resources/Sounds/$i/done-1.wav; afplay Resources/Sounds/$i/wait-1.wav; done` and ask the user whether they match the browser versions.
  - If one sounds off, fix the port in `synth.mjs`. Don't retune.
- [ ] **Step 7: Commit.** Commit the WAVs, `tools/sounds` (with `node_modules` gitignored) and the catalog. Message: `feat: render the 10 approved sounds`.

### Task 8: App shell: bundle, skin, status item, menu, spool wiring

**Files:**
- Create: `Resources/Info.plist.template`, `Resources/Notifier.entitlements`, `Resources/Skins/clawd/skin.json`, `Resources/{en,ko}.lproj/Localizable.strings`, `Sources/NotifierCore/Skin/Skin.swift`, and these app files: `main.swift`, `AppDelegate.swift`, `AppModel.swift`, `SpoolWatcher.swift`, `L10n.swift`, `StatusItemController.swift`, `MenuBuilder.swift`, `SpriteRenderer.swift`, `PreferencesStore.swift`. Also `scripts/bundle.sh` and `scripts/send-test-event.sh`.
- Test: `Tests/NotifierCoreTests/SkinTests.swift`

**Interfaces:**
- Consumes: everything in Core so far.
- Produces:
  - `public struct Skin: Decodable { size: [Int]; palette: [String: String]; frames: [String: [String]]; static func load(from: URL) throws -> Skin; func validate() throws }`. Required frames: `idle, typeA, typeB, sleep`. Every frame must be `size[1]` rows of `size[0]` characters, and `.` is transparent.
  - App side:
    - `protocol Presenter: AnyObject { func perform(_ cmds: [PresentationCommand]) }`. Task 8 ships a `LoggingPresenter`, and Task 9 replaces it.
    - `AppModel.activate(sessionID:)` is a stub that logs in Task 8. Task 10 makes it real.
    - `AppModel.injectTestAlert()` is used by settings and onboarding.

**skin.json** frames are exact copy. Palette is `o:#D97757`, `e:#1A1A1A`, size `[16,10]`.
```
idle:  "..oooooooooooo..","..oooooooooooo..","..ooeooooooeoo..","..ooeooooooeoo..","oooooooooooooooo","oooooooooooooooo","..oooooooooooo..","..oooooooooooo..","...o.o....o.o...","...o.o....o.o..."
typeA: rows 0-2 as idle, "ooooeooooooeoo..","oooooooooooooo..","..oooooooooooooo","..oooooooooooooo","..oooooooooooo..", legs as idle
typeB: rows 0-2 as idle, "..ooeooooooeoooo","..oooooooooooooo","oooooooooooooo..","oooooooooooooo..","..oooooooooooo..", legs as idle
sleep: as idle but row 2 = "..oooooooooooo.." (eyes closed: only row 3 keeps the dark pixels)
```

- [ ] **Step 1: Write failing `SkinTests`.** The repo `skin.json` loads and validates. A frame with 15 characters throws.
- [ ] **Step 2: Run the tests.** Run `swift test --filter SkinTests`. Expected: FAIL. Then implement `Skin` and run again. Expected: PASS.
- [ ] **Step 3: Write `scripts/bundle.sh`.**
  - Source `Config/app.env`.
  - Run `swift build -c release`.
  - Assemble `build/$APP_NAME.app/Contents/{MacOS/$APP_NAME, Helpers/notifier-hook, Resources/(Skins,Sounds,*.lproj), Info.plist}`. Generate `Info.plist` from the template with `LSUIElement=true`, `LSMinimumSystemVersion=14.0`, `CFBundleLocalizations=[en,ko]` and `NSAppleEventsUsageDescription`.
  - Sign the helper, then the app, with `codesign --force --options runtime --timestamp=none --entitlements Resources/Notifier.entitlements -s "${SIGN_IDENTITY:--}"`.
  - Finish with `codesign --verify --deep --strict`.
- [ ] **Step 4: Implement the app shell.**
  - `AppModel` on launch:
    1. Resolve paths with `NOTIFIER_ROOT` support.
    2. Load the `Snapshot`.
    3. Drain the spool once with `quiet: true`.
    4. Start `SpoolWatcher`, which uses a DispatchSource vnode `.write` on `events/` plus a 2 s fallback poll and calls `drain()`.
    5. Start a 1 s tick timer that runs `attention.tick`, runs `store.prune` every 30 s with `isAlive = kill(pid,0)==0 || errno==EPERM`, and refreshes the UI.
       - In the same 30 s pass, look at each `working` session whose `lastEventAt` is more than 15 s old. Read the last 16 KB of its `transcriptPath`, and if `TranscriptProbe.wasInterrupted` is true, call `markInterrupted`.
    6. Save the snapshot, debounced by 1 s.
  - `drain()`:
    1. For each event, run `store.apply(e, waitingGrace: prefs.waitingGrace)`, then `attention.handle(effects, prefs: prefs, now: Date(), isLookingAt:)`. The closure always returns false until Task 10.
    2. Pass the commands to the `Presenter`.
  - `StatusItemController`:
    - The sprite is 24×15 pt: scale 1.5 from 16×10, nearest-neighbor, non-template.
    - It shows `typeA`/`typeB` alternating every 0.15 s while any session is `working`, `sleep` while snoozed in `soundAndJump`, and `idle` otherwise.
    - It composites a red count badge when `badgeCount > 0`.
    - `setHiddenForJump(_:)` swaps in a transparent image of the same size.
  - `MenuBuilder` (spec §5.5 layout):
    - It rebuilds in `menuNeedsUpdate`.
    - Row title is `<symbol>  <displayName>`. The right-aligned meta is `<state label> <elapsed> · <app label>`.
    - Symbols are ✓ done, ? waiting, ⌨ working, ⏳ backgroundWait, ↻ looping, · idle.
    - Elapsed reads 방금 (<60 s), `N분`, or `N시간`.
    - The app label is a placeholder from `termProgram` until Task 10.
    - Clicking a row calls `activate`.
    - Below a separator: the 잠시 조용히 submenu with 소리만 끄기 · 1시간 and 소리 + 뛰어내리기 끄기 › 30분 / 1시간 / 내일 아침까지 (until next 09:00 local), plus 스누즈 끄기 when active. Then 설정… (⌘,) and 종료 (⌘Q).
    - All strings go through `L10n`, and both `.strings` files get the keys.
  - `scripts/send-test-event.sh <Event> [session] [cwd]` builds a payload and pipes it to `.build/release/notifier-hook` with `NOTIFIER_ROOT` set.
- [ ] **Step 5: Manual verification.**
  - Run:
    ```
    scripts/bundle.sh && NOTIFIER_ROOT=/tmp/pinch-dev open -n build/Pinch.app --env NOTIFIER_ROOT=/tmp/pinch-dev; NOTIFIER_ROOT=/tmp/pinch-dev scripts/send-test-event.sh UserPromptSubmit s1 ~/Desktop/eeg-pipeline; sleep 1; NOTIFIER_ROOT=/tmp/pinch-dev scripts/send-test-event.sh Stop s1 ~/Desktop/eeg-pipeline
    ```
  - Expected: Clawd types after the first event, then stops and shows badge `1`. The menu lists `✓  eeg-pipeline  방금 끝남 · …`, and the log shows a `jumpOut` command.
- [ ] **Step 6: Commit.** Message: `feat(app): status item, menu, spool wiring, bundle script`.

### Task 9: Jump-out overlay, bubble, sound

**Files:**
- Create: `Sources/NotifierApp/OverlayController.swift`, `BubbleView.swift`, `MotionScript.swift`, `SoundPlayer.swift`
- Modify: `AppModel.swift` (swap `LoggingPresenter` for `OverlayController`)

**Interfaces:**
- Consumes: `PresentationCommand`, `AttentionLine`, `Skin`, `SoundCatalog`, `AppPreferences`, `StatusItemController.setHiddenForJump`.
- Produces:
  - `final class OverlayController: Presenter` with `onSelect: (String) -> Void`. A row click passes its session id. A Clawd click passes `newestLine.sessionID`.
  - `final class SoundPlayer { func play(_ kind: AlertKind, soundID: String, volume: Double); func preview(soundID: String, kind: AlertKind, volume: Double) }`. It picks a random variant and preloads with `AVAudioPlayer`.

**MotionScript constants.** These are ported from the `motion-v2.html` B-2 mockup.
- On-screen sprite is 64×40 pt (scale 4).
- Landing point is 40 pt left of the status item centre and 80 pt below the menu bar.
- Crouch takes 150 ms at scale (1.25, 0.68).
- The leap takes 560 ms along an arc through 35 % of dx at the menu bar height, growing from scale 1.5 to 4.
- Landing bounce is 4 hops of 32 pt over 1.9 s, with squash (1.18, 0.8) on each landing.
- An added line or a rebounce is 3 hops of 26 pt over 1.35 s.
- The return is the reverse arc in 560 ms.
- While landed, the arms wave using `typeA`/`typeB` at 0.3 s.
- With `NSWorkspace.shared.accessibilityDisplayShouldReduceMotion`, Clawd fades in at the landing point, and each bounce is a single 12 pt hop.

- [ ] **Step 1: Implement `OverlayController`.**
  - Use a borderless `NSPanel` subclass with `canBecomeKey` and `canBecomeMain` false, `styleMask [.borderless, .nonactivatingPanel]`, `isOpaque` false, a `.clear` background, no shadow and `level .statusBar`.
  - `collectionBehavior` is `[.canJoinAllSpaces, .fullScreenAuxiliary, .stationary, .ignoresCycle]`.
  - Screen: the one containing `NSEvent.mouseLocation`. Start from the status-item button's window frame if it is on that screen. Otherwise start 120 pt from that screen's top-right.
  - In flight, the panel covers the start-to-landing rect with `ignoresMouseEvents = true`.
  - Once landed, shrink the panel to the union of Clawd and the bubble plus 8 pt, and set `ignoresMouseEvents = false`.
  - Animate with Core Animation (CAKeyframeAnimation) on a sprite layer, swapping frame images for typing and waving.
  - Call `setHiddenForJump(true)` from the leap until the return completes.
- [ ] **Step 2: Implement `BubbleView`.**
  - Each row is ✓ (#16A34A) or ? (#D97706), then a monospaced bold name, then the copy `bubble.done` ("끝났어요!" / "is done!") or `bubble.waiting` ("승인 기다려요" / "needs approval").
  - Add a `+N` row when overflow > 0. Rows are clickable.
  - Place the bubble left of Clawd, or right of it if it would clip the screen.
- [ ] **Step 3: Implement `SoundPlayer`.** When a command carries a sound, play it as Clawd takes off: at the start of `jumpOut`, or at the hop of `update`.
- [ ] **Step 4: Manual verification matrix.** Use `send-test-event.sh` with the dev root.
  - (a) `Stop s1`: crouch, leap, 4 bounces, bubble, `thock` done sound. Clawd stays and rebounces silently every 20 s.
  - (b) `Stop s2` while out: one hop, second line, done sound.
  - (c) Click line s1: the line disappears and the log shows activate s1. Clicking the last line sends Clawd back and restores the menu bar icon.
  - (d) Set prefs to `notifyOnce`: Clawd returns after about 3.5 s and the badge stays.
  - (e) Play a full-screen video in Safari: the overlay is visible above it.
  - (f) Type continuously in TextEdit during a jump: no keystroke is lost and TextEdit stays key.
  - (g) Click 30 pt away from a landed Clawd: the click reaches the app underneath.
  - (h) Turn on Reduce motion: the fade and single-hop path is used.
  - (i) `PermissionRequest s3`: nothing for 5 s, then the jump with the `wait` sound.
- [ ] **Step 5: Commit.** Message: `feat(app): jump-out overlay, bubble, sounds`.

### Task 10: Navigation and focus

**Files:**
- Create: `Sources/NotifierCore/Navigation/NavigationTarget.swift`, `Sources/NotifierApp/AppleScriptRunner.swift`, `SessionNavigator.swift`, `FocusProbe.swift`
- Modify: `AppModel.swift` (real `activate` and `isLookingAt`), `MenuBuilder.swift` (real app labels)
- Test: `Tests/NotifierCoreTests/NavigationTargetTests.swift`

**Interfaces:**
- Produces:
  - `public enum NavigationTarget: Equatable { case iterm(uuid: String); case terminal(tty: String); case vscode(folder: String); case activate(bundleID: String); case none; static func resolve(_ o: Origin, cwd: String) -> NavigationTarget }`
  - `public enum KnownApp { static let iterm = "com.googlecode.iterm2", terminal = "com.apple.Terminal", vscode = "com.microsoft.VSCode", claudeDesktop = <value from docs/verification.md>; static func label(for: Origin) -> String }`. Labels are iTerm, Terminal, VS Code, Desktop, `termProgram`, or "?".
  - `public enum AppleScriptSource { static func itermSelect(uuid: String) -> String; static func itermCurrentSessionID() -> String; static func terminalSelect(tty: String) -> String; static func terminalSelectedTTY() -> String; static func escape(_ s: String) -> String }`
  - App side: `SessionNavigator.reveal(_ s: Session)` and `FocusProbe.isLookingAt(_ s: Session) -> Bool`.

- [ ] **Step 1: Write failing tests.**
  - The iTerm id `w0t1p0:6F1C…` resolves to `.iterm(uuid: "6F1C…")` (the part after `:`), and it takes priority over the bundle id.
  - A tty with Terminal's bundle id resolves to `.terminal`.
  - The VS Code bundle id resolves to `.vscode(folder: cwd)`.
  - Any other bundle id resolves to `.activate`. Nothing resolves to `.none`.
  - `escape("a\"b\\c") == "a\\\"b\\\\c"`.
  - `itermSelect` contains the escaped uuid inside quotes.
  - Labels cover every case.
- [ ] **Step 2: Run the tests.** Run `swift test --filter NavigationTargetTests`. Expected: FAIL. Then implement and run again. Expected: PASS.
- [ ] **Step 3: Implement the app side.**
  - `AppleScriptRunner` uses NSAppleScript on the main actor and returns the string result or nil.
  - `reveal`:
    - iTerm: loop over windows, tabs and sessions. On a matching `unique id`, select the window, tab and session, then `activate`.
    - Terminal: on a matching `tty` tab, `set selected` to true, `set index of window to 1`, and `activate`.
    - VS Code: run `Process("/usr/bin/open", ["-b", vscode, folder])` (an argument array, no shell).
    - Otherwise: activate via `NSRunningApplication`.
  - `isLookingAt`:
    - Returns false unless the frontmost app's bundle id matches.
    - iTerm: compare `itermCurrentSessionID()` with the uuid.
    - Terminal: compare `terminalSelectedTTY()` with the tty.
    - Every other target returns false.
  - Wiring:
    - Pass `FocusProbe` as the `isLookingAt` closure to `handle` and `tick`. Only probe while there are lines or due raises.
    - `activate(id)` calls `reveal`, then `attention.acknowledge`.
    - The overlay's `onSelect` and the menu rows call `activate`.
- [ ] **Step 4: Manual verification with real sessions.** Install the dev hook by pointing a temporary settings entry at the dev root via `NOTIFIER_ROOT` in the command env, or wait for Task 11's installer.
  - (a) Two iTerm tabs with Claude. Focus tab 1, finish tab 2: alert. Click: tab 2 comes to front.
  - (b) Finish the focused tab: no alert.
  - (c) A Terminal.app session finishes: click selects its tab.
  - (d) A VS Code session finishes: click brings its window forward.
  - (e) The first click triggers the macOS Automation prompt, with the usage string from the Info.plist.
- [ ] **Step 5: Commit.** Message: `feat: jump to the exact session; stay quiet when it is in focus`.

### Task 11: Hook setup, settings, onboarding, launch at login

**Files:**
- Create: `Sources/NotifierApp/HookSetup.swift`, `LoginItem.swift`, `Settings/SettingsView.swift`, `Settings/SettingsWindowController.swift`, `Onboarding/OnboardingView.swift`, `Onboarding/OnboardingWindowController.swift`
- Modify: `AppModel.swift`, `PreferencesStore.swift`, both `Localizable.strings`

**Interfaces:**
- Consumes: `HookInstaller`, `SettingsFile`, `AppPaths`, `AppPreferences`, `SoundPlayer.preview`, `AppModel.injectTestAlert()`.
- Produces:
  - `HookSetup`:
    - `refreshHelper() throws` copies `Contents/Helpers/notifier-hook` to `paths.hookExecutable` when the SHA-256 differs, with chmod 755. It runs on every launch.
    - `install() throws -> URL` returns the backup URL.
    - `uninstall() throws`
    - `isInstalled: Bool`
    - Target file: `~/.claude/settings.json`.
  - `LoginItem.set(_ on: Bool) throws` uses `SMAppService.mainApp`.
  - `PreferencesStore` keeps `AppPreferences` as JSON in UserDefaults under key `preferences.v1`.

- [ ] **Step 1: Write `SettingsView`** as a SwiftUI `Form`, mirroring spec §5.7.
  - 알림 방식 picker.
  - 다시 튀는 간격 picker (10/20/30/60 s), shown only for B-2.
  - 승인 대기 유예 picker (3/5/10 s).
  - 소리 toggle, volume slider, and a sound list with ▶완료 / ▶승인 대기 preview buttons for all 10.
  - 로그인 시 자동 실행 toggle.
  - Hook status with 다시 설치 and 제거 buttons, showing errors inline.
  - 테스트 알림 button.
  - 고급 section with a 스킨 폴더 열기 button.
  - Bind each control to `PreferencesStore` and apply changes live.
- [ ] **Step 2: Write `OnboardingView`** (spec §5.7). Show it when `!onboardingDone`.
  - (1) Explain, list the 9 events and the target path, then **설치**. On error, show the message and allow 건너뛰기. On success, show the backup path.
  - (2) Sound picker with `thock` preselected and previews.
  - (3) **테스트 알림** calls `injectTestAlert()` with name `onboarding.testSession` ("테스트 세션"). If iTerm is installed, run `tell application "iTerm2" to get version` once so the Automation prompt appears now.
  - **완료** sets `onboardingDone = true`.
- [ ] **Step 3: Snooze wiring.**
  - The menu items set `snoozeMode` and `snoozeUntil` in prefs.
  - When `tick` sees the snooze has expired, the app clears both fields after passing them to `AttentionCenter`.
  - 스누즈 끄기 clears them immediately.
- [ ] **Step 4: Manual verification.**
  - (a) Run `defaults delete dev.example.pinch; scripts/bundle.sh && open build/Pinch.app`. Onboarding appears.
  - (b) After 설치, run `diff <(python3 -m json.tool ~/.claude/settings.json.bak-*) <(python3 -m json.tool ~/.claude/settings.json)`. Only our 9 additions appear, and the gstack `Stop` entry is intact.
  - (c) Settings → 제거, then the same diff against the backup shows no differences.
  - (d) Every control persists across relaunch.
  - (e) The 소리 + 뛰어내리기 끄기 · 30분 snooze suppresses jumps (the badge still counts). 스누즈 끄기 with pending lines causes one jump.
  - (f) The login item toggles and appears in System Settings › General › Login Items.
- [ ] **Step 5: Commit.** Message: `feat(app): onboarding, settings, hook install, snooze, login item`.

### Task 12: End-to-end acceptance and README

**Files:**
- Create: `README.md` (what it is, install, how hooks are added and removed, privacy, the trademark disclaimer copied from Global Constraints, a screenshot placeholder)
- Modify: `docs/verification.md` (acceptance results)

- [ ] **Step 1: Install the bundled app for real.** Do onboarding, then run these real-session scenarios and record pass/fail.
  - (a) The spec §1 success criterion: 3 iTerm sessions plus a YouTube video. One finishes, Clawd jumps within 1 s, and the click lands in that tab.
  - (b) A permission prompt approved within 5 s: no alert. Left for more than 5 s: the wait alert.
  - (c) `claude -p "hi"` from the shell: no session row, no alert.
  - (d) A background `sleep 60` turn-end: no alert, row shows ⏳. When Claude truly stops: alert.
  - (e) `/loop 1m`: no alert per cycle, row shows ↻.
  - (f) Kill a session's terminal tab: the row disappears within 30 s.
  - (g) Reboot or relaunch with pending lines: badge only, no jump storm.
  - (h) Desktop app per the verdict in `docs/verification.md`. If unsupported, confirm that it simply never shows up.
  - (i) Confirm Claude stays responsive: compare `time claude -p "hi"` with the hooks installed and without them. The difference should be under 100 ms.
- [ ] **Step 2: Fix any failure.** Fix it in the owning task's code, adding a Core test where the failure is logic, then re-run the scenario.
- [ ] **Step 3: Commit.** Message: `docs: README, acceptance results`.

### Task 13: Release pipeline (blocked on the user: Developer ID, Team ID, final name, license)

**Files:**
- Create: `scripts/notarize.sh`, `LICENSE` (once the user picks one; MIT is proposed)
- Modify: `Config/app.env` (final `APP_NAME`/`BUNDLE_ID`), `scripts/bundle.sh` (release mode)

- [ ] **Step 1: Get the release details from the user.** Ask for the final name, bundle id, license, and the Developer ID identity / Team ID / notarytool keychain profile name. Update `Config/app.env`.
- [ ] **Step 2: Release-mode `bundle.sh`.** `RELEASE=1` requires `SIGN_IDENTITY="Developer ID Application: …"` and uses `--timestamp`.
- [ ] **Step 3: Write `scripts/notarize.sh`.**
  - Run `ditto -c -k --keepParent build/$APP_NAME.app build/$APP_NAME.zip`.
  - Run `xcrun notarytool submit build/$APP_NAME.zip --keychain-profile "$NOTARY_PROFILE" --wait`.
  - Run `xcrun stapler staple build/$APP_NAME.app`, then re-zip.
- [ ] **Step 4: Verify.**
  - Run: `spctl -a -vv build/$APP_NAME.app`
  - Expected: `accepted` / `source=Notarized Developer ID`.
  - On a second macOS user account, the downloaded zip opens with no Gatekeeper override. After a version bump and reinstall, the Automation permission is not asked again.
- [ ] **Step 5: Commit.** Message: `build: signed + notarized release pipeline`.
