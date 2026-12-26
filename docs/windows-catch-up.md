# Windows catch-up

What the Mac app gained since 1.0.1 that the Windows app doesn't have yet. `Config/app.env` keeps
`WINDOWS_RELEASE=false` until all of it is in and checked on Windows; then the next release ships both.

The Swift code is the reference (`testdata/vectors/README.md`). For each item: what the person sees, what
the Windows core (`windows/src/Pinch.Core`) already has, and what is left.

## 1. Sessions are named by their title (1.0.2, issue #4)

- Seen: a session renamed in the Claude desktop app or with `/rename` shows that title in the bubble and the
  menu; prompt names drop injected `<system-reminder>`, cross-session and pasted text.
- Core: done (`Events/HookPayload.cs`, `Events/PromptText.cs`, `Sessions/Session.cs`, `Sessions/SessionStore.cs`;
  vectors in `attention.json`, `hook-payload.json`).
- Left: the app reads the title from the transcript's last `custom-title` line (Mac: `AppModel.refreshTitles`,
  every prune pass, so a rename between turns shows up), and matches a session to its terminal tab on the
  **uncut** name.

## 2. Settings › Alerts › Session name length (1.0.2)

- Seen: Short 20 / Medium 30 / Long 45 characters for names in the bubble.
- Core: done (`Preferences.cs` `NameLength`).
- Left: the picker in Settings and the bubble using it. The menu always uses the short length
  (`SessionStore.MenuNameLength`, 1.0.3).

## 3. A long name keeps the bubble beside Clawd (1.0.3)

- Seen on the Mac: with Long names the bubble flipped to the right of Clawd and was cut off at the screen edge.
- Core: `SessionStore.MenuNameLength` done.
- Left: check whether the Windows overlay has the same problem with a 45-character name. The Mac fix is in
  `OverlayGeometry.swift` (`bubbleOrigin` and `maxBubbleWidth`) and `BubbleText.fitted` in `HotKeyChoice.swift`.

## 4. Clawd's jump starts where Clawd sits (1.0.4)

- Seen on the Mac: with usage beside Clawd, the jump started from the middle of the whole menu-bar item, to the
  right of Clawd (about 40 pt with both figures).
- Core: nothing to port (`OverlayGeometry.clawdSlot` is Mac geometry).
- Left: check where the Windows jump starts when the taskbar shows usage beside Clawd; it should start from
  Clawd's own spot (Mac: `StatusItemController.anchor`).

## 5. Settings › Usage › Usage shown (1.0.4)

- Seen: Session, Weekly, Auto (the default, the old rule) or Both (`45% · W 85%`) beside Clawd.
- Core: done (`UsageMenuBarFigure`, `UsageDisplay.MenuBarItems`, `Preferences.UsageMenuBarFigure`; vectors
  `menuBarItems`).
- Left: the taskbar uses `MenuBarItems` instead of `MenuBar`, the picker in Settings (disabled while the usage
  display is Off), and the strings (see the Mac's `settings.usage.menuBarFigure*`).

## 6. Start the next session right away (this branch)

- Seen: Settings › Usage › Start the next session right away, on by default. A minute after the 5-hour
  session ends, Pinch runs `claude -p hi --model haiku …` once, and `/usage` a minute after that.
  Spec: `docs/superpowers/specs/2026-12-11-session-kickoff-design.md`.
- Core: **not done**. Port `Sources/NotifierCore/Usage/SessionKickoff.swift` (`SessionKickoffPolicy`,
  `SessionKickoffCommand`) and `Preferences.startNextSession` (default true), and let the `/usage` runner take
  arguments. The C# suite fails on the `kickoff` and `kickoffCommand` vectors in `usage.json` until then.
- Left in the app: the check every tick (also when idle or locked), the send, `/usage` 65 s after a
  successful send, the toggle and caption in Settings › Usage, the strings
  (`settings.usage.startNextSession*`).
- Check on Windows: that `--tools ""` reaches `claude.exe` as an empty argument (quoting), and that a send
  works while the screen is locked.

## 7. A session without a title is named after Claude Code's own title (this branch)

- Seen: a CLI session shows `folder · aiTitle` (e.g. `jinho · openscience 프롬프트 및 하네스 설계 분석`) instead of
  the folder alone; a `custom-title` still wins. Spec: `docs/superpowers/specs/2026-12-11-ai-title-names-design.md`.
- Core: **not done**. Port `Session.aiTitle`, `SessionStore.setAITitle`, the `displayName` order and
  `TranscriptProbe.aiTitle`. The C# suite fails on the `aiTitle` cases and the `names` cases with an `aiTitle` step in
  `attention.json` until then.
- Left in the app: read the `ai-title` with the `custom-title` (item 1), every prune pass. In the menu, cut a name
  to end before the state column (Mac: `MenuRowText.fittedName`, used in `MenuBuilder.row`); the core function
  needs porting too.
- Check on Windows: a session is matched to its terminal tab on the uncut name; check a tab is still found when the
  name is `folder · aiTitle`.

## 8. Codex support

- Seen on the Mac: alerts, sessions and usage for Codex, with its own character; either tool alone or both, and
  a setting for how the menu bar shows them (`docs/superpowers/specs/2026-12-27-codex-support-design.md`).
- Core: **not done**. Port `Agent.swift`, `CodexTerminal.swift`, `CodexServer.swift`, `MenuBarPlan.swift`, and the
  Codex parts of `HookPayload`, `HookInstaller`, `SessionStore`, `Preferences` and `Snapshot` (tests: `CodexTests.swift`).
- Left in the app: all of it. How Codex runs hooks on Windows, and whether its shared server exists there, is not checked.
