# Codex Support Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Pinch alerts for Codex sessions as it does for Claude Code, for people who use either or both.

**Architecture:** Every event and session carries its tool (`Agent`). Rules stay shared in NotifierCore. The app keeps
one `AttentionCenter` and one overlay stage per tool, so badges, bounces and returns are independent, and one shared
bubble shows both. The menu bar draws one or two characters per item.

**Tech Stack:** Swift 6, AppKit/SwiftUI, Swift Testing. No new dependencies.

**Spec:** `docs/superpowers/specs/2026-12-27-codex-support-design.md`

## Global Constraints

- macOS 14. No agent in an event, session or preference means Claude; files from 1.0.4 load unchanged.
- The Codex hook command never changes once released: `[ -x "<helper>" ] && "<helper>" codex || true`.
- `SessionEnd` is not async in `hooks.json`; `SessionEnd` and `Interrupt` have timeout 3, the others 10.
- Pinch never edits `~/.codex/config.toml`, never reads `auth.json`, never trusts its own hooks.
- A Claude-only user sees no difference. All new text in `en` and `ko`.
- The still Codex character is approved by the maintainer before its other frames are drawn.
- `.build` holds paths from the repo's old location: build with `--scratch-path`.

## Review Focus

- Codex started inside a Claude session (inherits `CLAUDE_*`): named and routed as Codex (Task 1).
- Two `codex` in the same folder: no guessed tab (Task 2).
- `hooks.json` missing, empty, or holding the user's own hooks: created or kept intact (Task 1).
- Codex signed out or its CLI missing: usage says so, hooks don't turn "broken" (Tasks 3, 4).
- State saved by 1.0.4: sessions and alerts load as Claude's (Task 1).

### Task 1: The tool in events, sessions, hooks and preferences (core)

**Files:** Create `Sources/NotifierCore/Support/Agent.swift`, `Tests/NotifierCoreTests/CodexTests.swift`. Modify `HookEvent`,
`HookPayload`, `HookInstaller`, `Health`, `Session`, `SessionStore`, `Preferences`, `Snapshot`, `notifier-hook/main.swift`.

**Produces:** `enum Agent: String { case claude, codex }`; `HookEvent.agent: Agent?`; `Session.agent: Agent`;
`HookPayload.makeEvent(agent:payload:environment:claudePID:tty:now:)`; `HookInstaller.command(for:agent:)`, `install(into:command:agent:)`,
`isInstalled(in:command:agent:)`; `AppPreferences.agents: [Agent]`, `.menuBarLayout`, `.codexHome`, `.codexUsage`;
`Snapshot.codexAttention`, `.codexUsage`, `.codexLastEventAt`; `CodexConfig.hooksPath(codexHome:home:)`.

- [ ] Failing tests: Codex payload ignores `CLAUDE_*`; `exec` transcript is not interactive; `Interrupt` makes a session idle
  and retracts; `PermissionRequest` from Codex uses the grace; `hooks.json` install/uninstall round trip, `SessionEnd` without
  `async`; old state and preferences decode as Claude.
- [ ] Implement; `swift test` passes, existing vectors unchanged.

### Task 2: The right terminal

**Files:** Create `Sources/NotifierCore/Navigation/CodexTerminal.swift`. Modify `ProcessInspector`.

**Produces:** `struct TerminalProcess { pid, tty, cwd, environment }`; `ProcessInspector.codexTerminals() -> [TerminalProcess]`;
`CodexTerminal.resolve(_ origin: Origin, cwd:, terminals:, claimed: Set<Int32>, known: Origin?) -> Origin`.

- [ ] Failing tests: one match gives its iTerm id, tty and pid; a stale server tab is never kept; two matches in one app give
  only the bundle id; a claimed terminal is skipped; a known live terminal is kept.
- [ ] Implement; tests pass.

### Task 3: Usage, trust and titles from Codex

**Files:** Create `Sources/NotifierCore/Usage/CodexServer.swift`. Modify `ClaudeLocator` (probe by command name).

**Produces:** `CodexServer.query(executable:path:codexHome:timeout:) async -> CodexServer.Reply` with `usage: UsageReading?`,
`trust: CodexTrust` (`trusted`, `untrusted`, `disabled`, `unknown`); `CodexServer.parseUsage`, `parseTrust(_:command:)`; `CodexIndex.title(for:in:)`.

- [ ] Failing tests with the real replies recorded on 2026-12-26 and a fake server script, including no weekly window,
  a signed-out error, and a server that hangs.
- [ ] Implement; tests pass.

### Task 4: The app: two tools, menu bar, menu

**Files:** Create `Sources/NotifierCore/Attention/MenuBarPlan.swift`, `Sources/NotifierApp/MenuBarController.swift`,
`Sources/NotifierApp/CodexSetup.swift`. Modify `AppModel`, `StatusItemController`, `HealthMonitor`, `MenuBuilder`, `UsageMenuView`.

**Produces:** `MenuBarPlan.items(layout:agents:latest:) -> [[Agent]]`; `MenuBarController.update(...)`, `anchor(for: Agent)`,
`setHidden(_:for:)`.

- [ ] Tests for `MenuBarPlan`; app builds; the three layouts checked on screen.

### Task 5: Both characters on screen

**Files:** Create `Sources/NotifierApp/BubbleDesk.swift`. Modify `OverlayController`, `MotionScript`, `OverlayGeometry`.

- [ ] Geometry tests: Codex lands beside Clawd, both stay on screen near the right edge, the bubble clears both.
- [ ] One stage per tool, one shared bubble; both out at once checked on screen.

### Task 6: First run, settings, uninstall, words

**Files:** Modify `OnboardingView`, `SettingsView`, `UsageSettings`, both `Localizable.strings`, `AppModel` (uninstall).

- [ ] Onboarding offers the tools found; Settings connects and removes each; the layout picker shows with both.
- [ ] Every new key exists in both languages.

### Task 7: The character

**Files:** Create `tools/skin/make-codex-frames.swift`, `Resources/Skins/codex/skin.json`.

- [ ] Still and typing frames, 16×16. Show the maintainer. **Stop for approval.**
- [ ] After approval: every stage frame Clawd has, hats included; a test compares the two frame lists.

### Task 8: Documents

- [ ] README, `docs/event-schema.md`, `docs/verification.md`, `docs/windows-catch-up.md`.
