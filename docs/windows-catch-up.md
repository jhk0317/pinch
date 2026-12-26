# Windows catch-up

What the Mac app gained since 1.0.1, and where it is in the Windows app. `Config/app.env` keeps
`WINDOWS_RELEASE=true` only while the Windows app has everything the release ships, checked on Windows. One exception:
1.1.0 ships for both, with Codex support on the Mac alone (its release notes say so).

The Swift code is the reference (`testdata/vectors/README.md`).

## In the Windows app since 1.0.5 (PR #7)

1. **Sessions are named by their title** (Mac 1.0.2, issue #4): the last `custom-title` line of the transcript,
   read every prune pass (`AppModel.RefreshTitles`); a session is matched to its terminal tab on the uncut name.
   WSL sessions still keep their folder name.
2. **Settings › Alerts › Session name length** (Mac 1.0.2); the menu always uses the short length (1.0.3).
3. **A long name keeps the bubble beside Clawd** (Mac 1.0.3): `TaskbarGeometry.BubbleOrigin`/`MaxBubbleWidth`
   with 800 px of room on each side, `BubbleText.Fitted`.
4. **Clawd's jump starts where Clawd sits** (Mac 1.0.4): the Windows jump already starts from Clawd's own slot.
5. **Settings › Usage › Usage shown** (Mac 1.0.4): the taskbar uses `UsageDisplay.MenuBarItems`.

## Start the next session right away (Mac: branch `session-kickoff`)

- Core: `windows/src/Pinch.Core/Usage/SessionKickoff.cs` (`SessionKickoffPolicy`, `SessionKickoffCommand`),
  `AppPreferences.StartNextSession` (default true), `UsageCommandRunner.RunAsync(arguments:)`. The `kickoff` and
  `kickoffCommand` vectors in `usage.json` pass.
- App: `AppModel.PollUsage` checks every tick (also while idle or locked), `StartNextSession` sends, and `/usage`
  runs 65 s after a send. Settings › Usage has the toggle and caption, disabled while usage tracking is off.
  Through an npm `claude.cmd` the settings JSON goes through a file, as for `/usage`.
- Checked on Windows: `--tools ""` reaches `claude.exe` as an empty argument through .NET's `ArgumentList`
  (a real send answered in one word, exit 0), and a development copy whose saved session had ended sent once on
  its first tick, then refreshed `/usage`.
- Not checked yet: a send while the screen is locked, and after the PC wakes from sleep.

## A session without a title is named after Claude Code's own title (Mac: branch `session-ai-title`)

- Seen: a CLI session shows `folder · aiTitle` (e.g. `jinho · openscience 프롬프트 및 하네스 설계 분석`) instead of
  the folder alone; a `custom-title` still wins. Spec: `docs/superpowers/specs/2026-12-11-ai-title-names-design.md`.
- Core: `Session.AiTitle`, `SessionStore.SetAiTitle`, the `DisplayName` order, `TranscriptProbe.AiTitle`, and
  `MenuRowText.FittedName` (with the Windows menu's geometry). The `aiTitle` and `names` vectors in `attention.json` pass.
- App: `AppModel.RefreshTitles` reads the `ai-title` with the `custom-title`, every prune pass. The menu window cuts a
  session's name with "…" to end 16 px before its state (`MenuWindow.SessionRowName`, measured in the menu's font), so
  a long name no longer widens the menu toward its 640 px cap; the old 48-character cut is gone.
- Tab matching: Claude Code titles its Windows Terminal tab with the `ai-title` after a spinner (seen 2026-12-11:
  `◑ 맥 개선 사항의 Windows 포팅`), never with `folder · aiTitle`. A session's tab is now found by its whole name or its
  `ai-title` (`SessionStore.TabNames`, used by `FocusRules.IsLookingAt` and `SessionNavigator`). Before, with several
  Claude Code tabs, a CLI session's tab was never told apart by its folder name.
- Checked on Windows: this session's transcript and live tab gave `pinch · 맥 개선 사항의 Windows 포팅` and picked its
  tab (none by the whole name alone); a development copy seeded with four sessions read their titles from the
  transcripts and drew the menu 400 px wide with the long names cut before the state.

## Codex support (Mac: branch `codex-support`)

- Seen on the Mac: alerts, sessions and usage for Codex, with its own character; either tool alone or both, and
  a setting for how the menu bar shows them (`docs/superpowers/specs/2026-12-27-codex-support-design.md`).
- Core: **not done**. Port `Agent.swift`, `CodexTerminal.swift`, `CodexServer.swift`, `MenuBarPlan.swift`, and the
  Codex parts of `HookPayload`, `HookInstaller`, `SessionStore`, `Preferences` and `Snapshot` (tests: `CodexTests.swift`).
- Left in the app: all of it. How Codex runs hooks on Windows, and whether its shared server exists there, is not checked.
