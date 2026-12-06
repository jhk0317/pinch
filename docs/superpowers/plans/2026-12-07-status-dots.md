# Status Dots Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** The last text symbols lose their glyphs. Bubble lines start with a drawn colored dot instead of `✓ ? !`, and the menu's hook warning row starts with a red dot instead of `⚠️`.

**Architecture:** The rule for which dot a bubble line or notice gets lives in `NotifierCore` (tested). The app draws the dot as an `NSTextAttachment` image: 7×7 in the bubble, centered on the text's cap height; in the menu it uses the same 18×12 slot and position as the session rows' orange dot (`SessionMarkerImage`), so the warning text starts where session names start.

**Tech Stack:** Swift 6, AppKit, Swift Testing.

**Spec:** `docs/superpowers/specs/2026-11-29-menubar-clawd-design.md` §5.3 "줄 앞 점" and §5.5 "hook 경고 줄" (2026-12-07).

## Global Constraints

- No font glyphs or emoji for these marks; they are drawn.
- Green `#16A34A`: done, usage limit reset. Orange `#D97706`: waiting for approval. Red `#E5484D`: usage warning, hook warning row.
- Dot diameter 7 pt everywhere.
- Kept as they are: `⌘ ⌥ ⌃ ⇧` in the shortcut picker, Clawd's pixel "!"/"?" sprites, the "+N" overflow row (no dot).
- The Mac app's existing tests stay green (`swift test`).

## Review Focus

1. Korean and English bubble text: the dot sits at the middle of the letters, not on the baseline or above. Checked on a test-copy screenshot (Task 2, Step 4).
2. VoiceOver on the bubble: its label must not contain the attachment character U+FFFC ("attachment"). Checked by reading the label code (Task 2).
3. A bubble with a notice, done and waiting lines and a "+N" row: dots line up in one column; "+N" has none. Screenshot (Task 2, Step 4).
4. The hook warning row in light and dark menus, and highlighted: the red dot stays visible. Checked by reading (fixed sRGB color) and the screenshot of the menu if one can be taken.
5. Clicking the hook warning row still opens Settings (action and target unchanged). Checked by reading.

---

### Task 1: Dot rule in NotifierCore

**Files:**
- Create: `Sources/NotifierCore/Attention/StatusDot.swift`
- Test: `Tests/NotifierCoreTests/StatusDotTests.swift`

**Interfaces:**
- Produces: `public enum StatusDot: Equatable, Sendable { case good, waiting, warning; public init(_ kind: AlertKind); public init(notice good: Bool) }`

- [ ] **Step 1: Failing tests**
  - `dotForEachAlertKind`: `StatusDot(.done) == .good`, `StatusDot(.waiting) == .waiting`.
  - `dotForNotices`: `StatusDot(notice: true) == .good`, `StatusDot(notice: false) == .warning`.
- [ ] **Step 2:** `swift test --filter StatusDot`. Expected: FAIL (type missing).
- [ ] **Step 3: Implement** the enum.
- [ ] **Step 4:** `swift test`. Expected: PASS, whole suite.
- [ ] **Step 5: Commit** `feat(bubble): dot rule for bubble lines and notices (green done or limit reset, orange waiting, red warning)`

### Task 2: Draw the dots in the bubble and the menu

**Files:**
- Create: `Sources/NotifierApp/StatusDotImage.swift`
- Modify: `Sources/NotifierApp/BubbleView.swift` (`noticeText`, `text(for:name:)`, accessibility label, remove `doneColor`/`waitColor`/`noticeColor`), `Sources/NotifierApp/SessionMarkerImage.swift` (shared menu dot), `Sources/NotifierApp/MenuBuilder.swift` (`healthItem`)
- Modify: `docs/superpowers/handoffs/2026-12-06-windows.md` (one line under the Mac changes the Windows UI follows)

**Interfaces:**
- Consumes: `StatusDot` (Task 1).
- Produces:
  - `enum StatusDotImage { static func color(_ dot: StatusDot) -> NSColor; static func prefix(_ dot: StatusDot, font: NSFont) -> NSAttributedString }`: `prefix` is a 7×7 dot attachment with `bounds.origin.y = (font.capHeight - 7) / 2`, then a space in `font`.
  - `SessionMarkerImage.dot(_ color: NSColor) -> NSImage`: 18×12, a 7 pt dot at x 2, vertically centered (what `.waitingOnYou` draws today; `.waitingOnYou` now calls it with Clawd orange).

- [ ] **Step 1:** Implement `StatusDotImage`; in `BubbleView` replace the `"✓ "`/`"? "`/`"! "` runs with `StatusDotImage.prefix(StatusDot(line.kind), font:)` and `StatusDotImage.prefix(StatusDot(notice: good), font:)`, using the 12 pt bold font the glyphs used; the accessibility label drops U+FFFC and trims the leading space.
- [ ] **Step 2:** In `MenuBuilder.healthItem`, the not-installed, disabled and unreadable rows get an `attributedTitle`: the `SessionMarkerImage.dot(StatusDotImage.color(.warning))` attachment with bounds (0, −1, 18, 12), then `" " + text` in `NSFont.menuFont(ofSize: 0)`. Keep `title` as the plain text, and keep the action and target.
- [ ] **Step 3:** `swift build` with no new warnings; `swift test`. Expected: PASS.
- [ ] **Step 4:** Test copy (separate bundle id; `NOTIFIER_ROOT` and `NOTIFIER_CLAUDE_SETTINGS` given per command, never exported). Send `UserPromptSubmit`+`Stop` for one session and `UserPromptSubmit`+`PermissionRequest` for another with `scripts/send-test-event.sh`; capture the bubble window by window ID; check the dots' colors and position. The sandbox settings have no hooks, so the menu shows the hook warning row.
- [ ] **Step 5:** Handoff line: the Windows bubble and hook warning row follow these dots (spec §5.3, §5.5; rule in `StatusDot.swift`).
- [ ] **Step 6: Commit** `feat(bubble,menu): bubble lines start with a drawn colored dot instead of ✓ ? !, and the hook warning row with a red dot instead of ⚠️ (no symbols or emoji, user request)`
