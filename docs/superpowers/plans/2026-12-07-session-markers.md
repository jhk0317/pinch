# Menu Session Markers Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** The menu's session rows lose their text/emoji symbols: an orange dot for sessions waiting on the user, three gray dots that hop in turn while a session works, nothing otherwise.

**Architecture:** Which marker a state gets and where the three dots are at a moment are pure rules in `NotifierCore` (tested). The app draws the marker as an 18×12 pt image inside each row's `attributedTitle` (an `NSTextAttachment`, so the native menu keeps highlight, click and keyboard handling). While the menu is open, a `.common`-mode timer replaces the working rows' titles about 30 times a second; a spike (2026-12-07) showed the open menu redraws when a row's title is replaced.

**Tech Stack:** Swift 6, AppKit, Swift Testing.

**Spec:** `docs/superpowers/specs/2026-11-29-menubar-clawd-design.md` §5.5, "줄 왼쪽 표시" (2026-12-07). Mockup: `docs/superpowers/specs/mockups/2026-12-07-session-markers.html` (option A).

## Global Constraints

- No font glyphs or emoji for the markers; they are drawn.
- Waiting on the user = `done` and `waiting`: one dot, 7 pt, Clawd orange `#D97757`.
- Working: three gray dots (`secondaryLabelColor`), 3.5 pt each, 2.5 pt apart; each hops 3 pt in turn; period 1.2 s; each dot 0.15 s after the previous one; a hop takes the first 55% of a dot's cycle.
- Idle, background wait, looping: no marker, but the same blank width, so every session name starts at the same x.
- Moves only while the menu is open; with "Reduce motion" on, the dots stay still.
- The Mac app's existing tests stay green (`swift test`).

## Review Focus

1. Opening and closing the menu many times: no timer may outlive the menu (CPU when closed must be zero). Checked by reading `MenuBuilder`/`StatusItemController`; no app test target exists.
2. A clock value before the start or far after it (negative time, hours of uptime): the dots stay within 0…3 pt. → `TypingDots` sweep test in Task 1.
3. Reduce motion on: dots drawn level, no timer. → `reduceMotionKeepsDotsStill` (Task 1) plus the timer guard in Task 2.
4. Dark mode and a highlighted row: colors are resolved when drawn (the image's drawing handler), not when built. Checked on the test copy by the user.
5. Many working sessions at once (10+): each tick rebuilds only working rows' titles. Checked by reading.

---

### Task 1: Marker rules in NotifierCore

**Files:**
- Create: `Sources/NotifierCore/Sessions/SessionMarker.swift`
- Test: `Tests/NotifierCoreTests/SessionMarkerTests.swift`

**Interfaces:**
- Produces:
  - `public enum SessionMarker: Equatable, Sendable { case waitingOnYou, working, none; public init(_ state: SessionState) }`
  - `public enum TypingDots { public static let period: TimeInterval = 1.2; public static let stagger: TimeInterval = 0.15; public static let hopShare = 0.55; public static let height = 3.0; public static func lifts(at time: TimeInterval, reduceMotion: Bool = false) -> [Double] }`: three lifts in points, left dot first.

- [ ] **Step 1: Failing tests** in `SessionMarkerTests.swift`:
  - `markerForEachState`: `.done`, `.waiting` → `.waitingOnYou`; `.working` → `.working`; `.idle`, `.backgroundWait`, `.looping` → `.none`.
  - `dotsRestAtStart`: `lifts(at: 0) == [0, 0, 0]`.
  - `firstDotPeaksFirst`: at `t = 0.33`, `lifts[0]` is 3 (±1e-9) and `lifts[0] > lifts[1] > lifts[2] > 0`.
  - `dotsPeakInTurn`: `lifts(at: 0.48)[1]` and `lifts(at: 0.63)[2]` are 3 (±1e-9).
  - `repeatsEveryPeriod`: for `t` from −2.4 to 2.4 in steps of 0.05, `lifts(at: t)` equals `lifts(at: t + 1.2)` and `lifts(at: t + 3600)` (±1e-9).
  - `staysWithinHeight`: for `t` from −5 to 5 in steps of 0.01, every lift is in `0...3`.
  - `reduceMotionKeepsDotsStill`: `lifts(at: 0.33, reduceMotion: true) == [0, 0, 0]`.
- [ ] **Step 2:** `swift test --filter SessionMarker`. Expected: FAIL (types missing).
- [ ] **Step 3: Implement.** For dot `i`: `p = ((time − i·stagger) mod period) / period`, using a modulo that is never negative; `lift = p < hopShare ? height · sin(π · p / hopShare) : 0`.
- [ ] **Step 4:** `swift test`. Expected: PASS, whole suite.
- [ ] **Step 5: Commit** `feat(menu): marker rules for session rows (dot for sessions waiting on the user, three hopping dots while working, none otherwise)`

### Task 2: Draw and animate the markers in the menu

**Files:**
- Create: `Sources/NotifierApp/SessionMarkerImage.swift`
- Modify: `Sources/NotifierApp/MenuBuilder.swift` (`row`, remove `symbol`, the session loop in `populate`), `Sources/NotifierApp/StatusItemController.swift` (menu delegate), `Sources/NotifierApp/AppModel.swift` (wiring)
- Modify: `docs/superpowers/handoffs/2026-12-06-windows.md` (one line under the Mac changes the Windows UI follows)

**Interfaces:**
- Consumes: `SessionMarker`, `TypingDots` (Task 1).
- Produces:
  - `enum SessionMarkerImage { static let size = NSSize(width: 18, height: 12); static func image(_ marker: SessionMarker, lifts: [Double]) -> NSImage }`: always `size`, blank for `.none`, drawn in a drawing handler so dynamic colors follow the menu's appearance. Orange dot at x 2, vertically centered; dots from x 1, 6 pt apart, resting with their bottom at y 3 (lift added upward).
  - `MenuBuilder.row(_ session: Session, name: String, now: Date, lifts: [Double]) -> NSAttributedString`: attachment (bounds 18×12, y −1), then `" " + name`, then the tab and meta exactly as today.
  - `MenuBuilder.stopAnimating()`; `StatusItemController.menuClosed: (() -> Void)?`, called from `menuDidClose(_:)`.

- [ ] **Step 1:** Implement `SessionMarkerImage` and the new `row`; remove `symbol(_:)` (no other callers).
- [ ] **Step 2:** In `populate`, stop any running timer first. Keep the working rows (item, session, name). If there are any and `NSWorkspace.shared.accessibilityDisplayShouldReduceMotion` is false, add a 1/30 s `Timer` to `RunLoop.main` in `.common` mode that sets each working row's `attributedTitle` to `row(…, lifts: TypingDots.lifts(at: seconds since the menu was built))`. `stopAnimating()` invalidates it and clears the rows. Wire `StatusItemController.menuDidClose` → `menuClosed` → `menu.stopAnimating()` in `AppModel`.
- [ ] **Step 3:** `swift build` with no warnings from these files; `swift test`. Expected: PASS.
- [ ] **Step 4:** Handoff line: the Windows menu follows these markers (spec §5.5, rules in `SessionMarker.swift`).
- [ ] **Step 5: Commit** `feat(menu): session rows show an orange dot when waiting on the user and three dots that hop in turn while working, drawn rather than emoji; they move only while the menu is open and stay still with Reduce Motion`
- [ ] **Step 6:** Build a test copy (separate bundle id, `NOTIFIER_ROOT` and `NOTIFIER_CLAUDE_SETTINGS` pointing at scratch files). Seed its data folder so the menu shows every marker: a copy of the installed app's `state.json` (never the original), with states in the copy adjusted if no session is working or waiting. Ask the user to check: rows line up, the dots hop while the menu is open, light and dark mode, a highlighted row.
