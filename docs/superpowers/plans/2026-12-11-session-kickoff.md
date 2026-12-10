# Start the Next Session Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** When the 5-hour session resets, Pinch sends Haiku a one-word message so the next session starts at once (Mac only).

**Architecture:** A pure rule `SessionKickoffPolicy` (when to send) and `SessionKickoffCommand` (what to run) in NotifierCore, pinned by shared vectors; AppModel checks the rule every tick, runs `claude` through the existing `UsageCommandRunner`, then schedules a `/usage` refresh.

**Tech Stack:** Swift 6, Swift Testing, shared JSON vectors.

**Spec:** docs/superpowers/specs/2026-12-11-session-kickoff-design.md

## Global Constraints

- Preference key `startNextSession`, Bool, default `true`; old files without it decode to `true`.
- Arguments exactly: `["-p", "hi", "--model", "haiku", "--tools", "", "--system-prompt", "Reply with one word.", "--no-session-persistence", "--strict-mcp-config", "--settings", UsageCommand.settings]`.
- Environment: `CLAUDE_CODE_SKIP_PROMPT_HISTORY=1`, `DISABLE_AUTOUPDATER=1`, plus `CLAUDE_CONFIG_DIR` as `UsageCommand.environment(settingsPath:home:fileExists:)` sets it; never the guard-model keys.
- Timeout 60 s. Retry waits after the n-th failure: `min(60 · 2^(n-1), 1800)` s from the failed attempt's end.
- Already sent: due again only when the session's `resetsAt` is after the last send, or 5 h (`UsageWindowKind.session.duration`) after it.
- The `/usage` refresh after a send runs `UsageCommand.claudeSaveInterval + 5` s after it, even while idle or locked.
- Strings — en: "settings.usage.startNextSession" = "Start the next session right away"; caption "settings.usage.startNextSession.caption" = "When the 5-hour session resets, Pinch sends Haiku a one-word message so the next one starts at once. It uses a little of your plan."; ko: "초기화되면 새 세션 바로 시작"; "5시간 세션이 초기화되면 Haiku에 한 단어짜리 메시지를 보내 다음 세션을 곧바로 시작해요. 플랜 사용량을 조금 써요."
- No change under `windows/`.

## Review Focus

- A Mac that slept through the reset: due at wake, exactly once.
- The `/usage` check after a send fails or returns the old window: no second send within 5 h.
- Week at 100%: never sends until the week resets.
- A send that fails over and over (logged out): attempts spread out to 30 min, never a tight loop.
- An account without a plan (`usageRefresh.stopped`, or no session window ever): never sends.

---

### Task 1: The rule (core, vectors, preference)

**Files:**
- Create: `Sources/NotifierCore/Usage/SessionKickoff.swift`
- Modify: `Sources/NotifierCore/Attention/Preferences.swift` (`startNextSession`)
- Test: `testdata/vectors/usage.json` (cases `kickoff`, `kickoffCommand`), `Tests/NotifierCoreTests/VectorTests.swift`, `Tests/NotifierCoreTests/PreferencesTests.swift`

**Interfaces:**
- Produces:
  - `public struct SessionKickoffPolicy: Equatable, Sendable { running: Bool; failures: Int; lastSent: Date?; func isDue(now: Date, reading: UsageReading?, enabled: Bool) -> Bool; mutating func begin(now: Date) -> Bool; mutating func finish(sent: Bool, now: Date) }`
  - `public enum SessionKickoffCommand { static let arguments: [String]; static func environment(settingsPath: String, home: String, fileExists: (String) -> Bool) -> [String: String]; static let timeout: TimeInterval }`
  - `AppPreferences.startNextSession: Bool`

- [ ] **Step 1: Vectors.** `kickoff` cases run steps on one policy like `refresh` (`{"due": {"now", "enabled", "reading"}}` → `{"due", "running", "failures"}`; `{"begin": t}` → `{"began", …}`; `{"finish": "sent"|"failed", "now": t}` → `{"running", "failures"}`), covering: due from the session's end on and not a second before; disabled; no reading / no session window; week at 100% holds it, a reset week or 99.5% doesn't; not while running; sent → not again for the same ended session, again 5 h after the send, again at once when a newer session has ended; failures wait 60, 120, … capped at 1800, and a success clears them. `kickoffCommand` cases: default config folder and a custom one (`existing` holds `<dir>/.claude.json`) → `{"arguments", "environment"}`.
- [ ] **Step 2: Run** `swift test --filter Vector` — Expected: FAIL (unknown fn `kickoff`, `kickoffCommand`).
- [ ] **Step 3: Implement** `SessionKickoff.swift` and the two vector dispatches; `startNextSession` with `decodeIfPresent ?? true`; PreferencesTests: default `true`, a file without the key decodes `true`, round trip `false`.
- [ ] **Step 4: Run** `swift test` — Expected: all pass.
- [ ] **Step 5: Commit** `feat(usage): the rule for starting the next session when one resets (core, vectors)`.

### Task 2: The app, Settings, README, Windows list

**Files:**
- Modify: `Sources/NotifierCore/Usage/UsageRefresh.swift` (`UsageCommandRunner.run` takes `arguments`, default `UsageCommand.arguments`)
- Modify: `Sources/NotifierApp/AppModel.swift`, `Sources/NotifierApp/Settings/UsageSettings.swift`, `Resources/{en,ko}.lproj/Localizable.strings`, `README.md`
- Create: `docs/windows-catch-up.md`

**Interfaces:**
- Consumes: Task 1's `SessionKickoffPolicy`, `SessionKickoffCommand`, `startNextSession`.

- [ ] **Step 1:** `UsageCommandRunner.run(executable:arguments:path:directory:timeout:extra:)`; existing callers unchanged (default). Run `swift test` — Expected: pass.
- [ ] **Step 2:** AppModel: `kickoff` policy; in `pollUsage` (every tick, no idle/lock condition) `isDue(now:, reading: usage, enabled: preferences.startNextSession && usageInstalled && !usageRefresh.stopped)` → `startNextSession()` (detached run like `refreshUsage`, finds `claude` the same way, logs a failure's exit code); `finishKickoff(sent:)` → `kickoff.finish`, and when sent sets `kickoffRefreshAt = now + UsageCommand.claudeSaveInterval + 5`; `pollUsage` runs `refreshUsage()` once that time has passed and no refresh is running.
- [ ] **Step 3:** Settings › Usage: a Toggle bound to `startNextSession` with the caption, in the section with Auto-refresh; disabled while usage tracking is off. Strings per Global Constraints. README usage section: a paragraph on what is sent, when (always, at wake after sleep), the `/usage` check after it even when locked or idle, the plan cost, how to turn it off. `docs/windows-catch-up.md`: every Mac-only change since 1.0.1 (session titles from `custom-title`, Settings › Alerts › Session name length, short names in the menu and tab matching on the uncut name, Settings › Usage › Usage shown, this feature), each with the Swift files and vectors to port.
- [ ] **Step 4:** `swift build` clean; QA: one real send from the maintainer's account with these arguments (`--output-format json` to read the token use), then `claude -p /usage` shows the session; record both in the ledger.
- [ ] **Step 5: Commit** `feat(usage): start the next session right away when one resets (Settings › Usage, README)`.
