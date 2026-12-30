# Windows catch-up

What the Mac app gained since 1.0.1, and where it is in the Windows app. `Config/app.env` keeps
`WINDOWS_RELEASE=true` only while the Windows app has everything the release ships, checked on Windows. One exception:
1.1.0 shipped for both, with Codex support on the Mac alone (its release notes say so); Windows has it since 1.1.1.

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

## Windows fixes: VS Code, the Claude desktop app, background waits (branch `windows-focus-desktop-fixes`)

- **A turn that ends with a background task still running alerts after 2 quiet minutes**, as on the Mac.
  `SessionStore.SettleBackgroundWaits` was ported and tested, but the app never called it, so such a session stayed
  "background" and never alerted. `AppModel` now calls it at start and every tick.
- **Alerts of sessions in VS Code and the Claude desktop app go away by themselves** (Windows only). VS Code's window
  doesn't tell which terminal is on screen, so the alert always shows; it goes once there was input while that window
  was in front, 3 s or more after it appeared (`FocusRules.HasUsedSince`, `AttentionCenter.Tick(hasUsedSince:)`). An
  alert held back by a snooze or sharing isn't cleared this way.
- **In the desktop app only the alert of the chat on screen goes** (`DesktopChats.Shows`). The window's title is
  `<chat> — Claude`, with the `custom-title` Pinch reads from the transcript. In an app that was never seen naming a
  chat, using its window clears the alerts of all its sessions, as before.
- **A click opens the session's chat in the desktop app** with `claude://resume?session=<session id>` (the app shows the
  chat it has for that id), also when its window is minimized or closed to the notification area. A window that shows
  the chat already is only raised. The Mac brings the app forward and leaves its chat as it is.
- **VS Code windows** are looked for among those of the VS Code that claude runs under, by the session's folder and then
  its nearest parent (`VsCodeWindows.Pick`). Before, a session in a subfolder of the open folder opened a second window.
- **VS Code opened from Windows Terminal** (`code .`) passes `WT_SESSION` on; such a session is now VS Code's.
- **Claude desktop app** has its own target (`NavigationTarget.Desktop`), which needs no live claude process, and the
  label "Desktop". `claude-desktop-3p` counts as the desktop app too, so its permission requests alert.
- Checked on Windows with a development copy: see `docs/verification.md`, "Windows: VS Code and the Claude desktop app".
- The real desktop app was used on 2026-12-28 (`docs/verification.md`, "The desktop app itself").
- Not checked: desktop app versions that don't name the chat in the title, a click while the app isn't running at all, two
  chats with the same name (using one clears both), and VS Code Insiders or forks.

## Memory that grew while Pinch ran (Windows only)

- Pinch 1.0.7 held 1.1 GB after two weeks: each UI Automation walk of the taskbar, every 30 s, left 17 KB for good.
  `Native/UiaTree.cs` reads the taskbar and Windows Terminal's tabs without that. Measurements: `docs/verification.md`,
  "Memory on Windows". New reads that repeat should go through `UiaTree`, not a `TreeWalker`.

## Codex support (Mac: branch `codex-support`; Windows: branch `windows-codex-support`)

- Alerts, sessions and usage for Codex, with its own character; either tool alone or both, and a setting for how the
  taskbar shows them. Spec: `docs/superpowers/specs/2026-12-27-codex-support-design.md`; what differs on Windows:
  `docs/superpowers/plans/2026-12-27-codex-support-windows.md`.
- Core: `Support/{Agent,ProcessDetails}.cs`, `Navigation/CodexTerminal.cs`, `Usage/CodexServer.cs`,
  `Attention/MenuBarPlan.cs`, `Taskbar/CharacterLook.cs`, and the Codex parts of the files the Mac changed. Tests:
  `CodexTests.cs`, `CodexTerminalTests.cs`, `CodexServerTests.cs`.
- App: `AppModel` keeps a `ToolState` per tool and a `CodexLink`; one `OverlayController` per tool shares a bubble through
  `BubbleDesk`; the widget is built from one `CharacterView` per character shown. Every character shows its usage in the
  same form (detailed, compact or none), the widest that fits them all.
- Settings › General follows the Mac's (Connections, with "Manage…" opening in place instead of a sheet). The WSL
  environments show only on a PC that has a distro. In the first run each distro is a row under Claude Code.
- Checked on Windows with a development copy and the real CLI: see `docs/verification.md`, "Codex on Windows".
- Not checked: Codex's sessions in the VS Code extension and in the desktop app, usage from a signed-in Codex (a stand-in
  program answered), and a click that opens VS Code on a Codex session.
- Not in this version: Codex inside a WSL distro.
- **For the Mac:** `CodexTerminal.IsLeftover` has no Swift counterpart yet. From the code, a terminal killed in the middle
  of a turn can bring its session back there too, when the turn ends after the prune pass; not tried on a Mac.

## Usage that drops within its window (both apps, 1.1.2)

- Seen on the Mac: after a move to a bigger plan `/usage` said 11% for the week, and Pinch stayed at 22% in the menu and
  the terminal. Both apps kept the higher number until the window reset, whatever came later.
- Core: `StatusLineUsage` (`usage.json` now also holds each session's last report) and `UsageReading.Merge`. A newer number
  counts also when it is lower; a session that only repeats its last report changes nothing. The `fold` and `newest`
  vectors in `usage.json` pass.
- Checked on Windows by CI only (unit and helper tests, the installer's self-test), not on a PC.
