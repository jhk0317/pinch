# Verification log (spec §8)

Claude Code 2.1.332, macOS 27. The spike hook (`tools/spike/`) was installed in this
repo's `.claude/settings.local.json` (project-local), so `~/.claude/settings.json`
was never touched during the spike.

## Agent-run results (2026-11-29)

| Question | Finding | Decision |
|---|---|---|
| Q2 non-interactive | `claude -p`: env `CLAUDE_CODE_ENTRYPOINT=sdk-cli`, `CLAUDE_CODE_SESSION_ATTENDED=0`; transcript `entrypoint` = `sdk-cli`. Interactive iTerm session: `cli` / `1`. | Superseded below: `attended` is **not** reliable (background-hosted interactive sessions report `0`). Use the entrypoint only. |
| Q3 claude pid | The hook's direct parent is the `claude` process, and `CLAUDE_PID` env equals it. | Use `CLAUDE_PID` env; fall back to the direct parent (`ProcessInspector.claudePID`). |
| Q6 background | `Stop.background_tasks` is an array of `{id, type:"shell", status:"running", description, command}` while a background shell runs; `[]` otherwise. `session_crons` is an array (`[]` when none). | Count = array length (as planned). |
| Self-resume | When a background task finishes, Claude resumes via a `UserPromptSubmit` whose `prompt` starts with `<task-notification>`, then a later `Stop` with `background_tasks: []`. | Treat such prompts as self-resume: go `working` + retract, but do not overwrite `lastPrompt`. |
| Payload keys | Common: `session_id, transcript_path, cwd, hook_event_name, permission_mode, prompt_id, effort`. `Stop`: `background_tasks, session_crons, stop_hook_active, last_assistant_message`. `SessionStart.source` = `startup`. `SessionEnd.reason` = `other` for `-p`. | Matches the docs. |
| Live reload | Project-local hooks were picked up by an already-running session without restart. | — |

## User-run results (2026-11-29)

| Client | entrypoint | bundle id | Other env | Hooks fire? |
|---|---|---|---|---|
| iTerm2 (direct) | `cli`, attended `1` | `com.googlecode.iterm2` | `TERM_PROGRAM=iTerm.app`; `ITERM_SESSION_ID` and `TERM_SESSION_ID` are both `w4t0p0:<UUID>`; tty `ttys001` | yes |
| iTerm2, background-hosted session (Claude Code moved it into `claude --bg-pty-host` and forked it: `SessionStart.source = fork`, new session id) | `cli`, attended **`0`** | none | no `TERM_PROGRAM`/`ITERM_SESSION_ID`; `TERM_SESSION_ID=w4t0p0:<UUID>` survives; tty is the host pty | yes |
| Pre-warmed spare (`claude bg-spare`) | `cli`, attended `0` | none | sends `SessionStart` only, and stays alive | yes |
| VS Code extension | `claude-vscode`, attended `1` | `com.microsoft.VSCode` | no tty; `CLAUDE_PID` set | yes |
| Claude desktop app, Code tab | `claude-desktop`, attended `1` or unset | `com.anthropic.claudefordesktop` | no tty; `CLAUDE_PID` sometimes unset (parent is the claude process) | **yes** |
| Terminal.app | `cli`, attended `1` | `com.apple.Terminal` | `TERM_PROGRAM=Apple_Terminal`; `TERM_SESSION_ID` is a plain UUID; tty `ttys008` | yes |
| VS Code Copilot runtime | none | `com.microsoft.VSCode` | sent only `SessionEnd (user_exit)` | harmless |

Answers:
- **Q1 Desktop app:** hooks run (project-local settings were honoured), and `Stop` arrives. **The Desktop app is supported in v1.** Navigation activates `com.anthropic.claudefordesktop`.
- **Q2 non-interactive:** filter on the entrypoint prefix `sdk` only. `attended=0` also appears on real interactive background-hosted sessions, so it must not filter.
- **Q3 claude pid:** use `CLAUDE_PID`, and fall back to the direct parent (it is the claude process in every client, Desktop included).
- **Q4 env per client:** see the table. For iTerm, take the UUID from `ITERM_SESSION_ID`, or else from a `TERM_SESSION_ID` of the form `w<N>t<N>p<N>:<UUID>` (background-hosted sessions keep only that).
- **Q5 permissions:** `PreToolUse` and `PermissionRequest` arrive in the same instant. Approval is followed by `PostToolUse`, about 2.7 s later in this run. **A denial sends no hook event**: the next event was the user's next prompt. The transcript gets a `user` entry `[Request interrupted by user for tool use]`.
- **Esc:** no `Stop`. The transcript gets a `user` entry `[Request interrupted by user]`. Meta entries (`api-request-blob`, `file-history-snapshot`, …) are written after it, so the probe must look at the last `user`/`assistant` entry, not the last line.
- **Q6 background / loop:** a background shell gives `Stop` with `background_tasks` length 1, then `UserPromptSubmit("<task-notification>…")`, then `Stop` with length 0. `/loop` gives `Stop` with `session_crons` length 1. A loop iteration arrives as a plain `UserPromptSubmit` carrying the loop's prompt text. After `CronDelete`, `Stop` has `session_crons` length 0.
- **Other notification types seen:** `idle_prompt` and `agent_completed`. Both are ignored.

Follow-ups applied in code:
- `Interactivity` uses the entrypoint only.
- Spare sessions (`SessionStart` only) are hidden from the menu until they show activity.
- `TranscriptProbe` reads the last user/assistant entry.
- `markInterrupted` also ends a `waiting` state, which covers denials.
- `NavigationTarget` reads the iTerm UUID from `TERM_SESSION_ID`.
- `KnownApp.claudeDesktop = com.anthropic.claudefordesktop`.

Spike hooks removed from `.claude/settings.local.json`, and the local log deleted (2026-11-29).

## Session titles (2026-12-10)

Reported by a user of the Desktop app (Code tab): sessions there often share a folder, and the bubble read `Repo · <system-reminder> Li`, because the `prompt` of a Desktop `UserPromptSubmit` can start with a `<system-reminder>…</system-reminder>` block. A prompt that another session sent starts with `<cross-session-message from="…">`.

Seen in a local Desktop transcript (`entrypoint` `claude-desktop`):
- The title is a `{"type":"custom-title","customTitle":"…","sessionId":"…"}` line. Claude Code writes it again after each turn, next to `last-prompt` and `agent-name` lines, so it stays near the end of the file. `/rename` in the CLI writes the same record.
- Almost every session also has `{"type":"ai-title","aiTitle":"…"}` lines, Claude Code's own summary. 1.0.2 left them out ("they would rename every CLI session"); since 2026-12-11 a session without a `custom-title` is named `folder · aiTitle` (spec `docs/superpowers/specs/2026-12-11-ai-title-names-design.md`).
- The CLI wraps pasted text in `<pasted_content id="…">…</pasted_content>` inside the prompt.

Applied in code:
- `TranscriptProbe.customTitle` reads the last non-blank title from the last 64 KB of the transcript, after `SessionStart`, `UserPromptSubmit`, `Stop`, `PermissionRequest` and `Notification`, and on each prune pass. A title, once found, is kept.
- The helper drops leading `<system-reminder>` blocks before it cuts the prompt to 200 characters. A prompt that starts with `<task-notification>` or `<cross-session-message` does not replace the last prompt.
- The name drops paste tags and joins lines. The title or the prompt's start is cut at 20, 30 (default) or 45 characters, set in Settings.
- A bubble on screen is redrawn when the name length changes or a session gets a new title; a rebounce alone does not redraw it (found in QA).
- `TranscriptProbe.aiTitle` reads the last non-blank `ai-title` from the same tail at the same times (2026-12-11). Seen in 40 CLI transcripts: it appears right after the first prompt, has one value per session, and its last copy was at most 31 KB from the end.
- With `folder · aiTitle` the usual name, a long folder plus the 20 characters after it ran past the menu's state column (380 pt right tab): `claude-notification · ` and 20 Korean characters made a 542 pt row (measured in review, 2026-12-11), as 1.0.3's wide menu. The menu now cuts a name with "…" to end 12 pt before the state (`MenuRowText.fittedName`, measured in the menu font).

Fixed in 1.0.3, after 1.0.2 shipped (reported by the maintainer with Korean prompts at Long):
- The bubble lives in the overlay panel, which had 520 pt left of Clawd and 80 pt right of it. A bubble over 474 pt moved right of Clawd and only 78 pt of it showed. Measured with the bubble's fonts: `71-ml-ads · ` and a Korean prompt made 381 pt at Short, 476 pt at Medium and 620 pt at Long; an English prompt made 519 pt at Long. Korean characters are almost twice as wide as Latin ones, so Medium overflowed too. QA had used English names with a short folder (`Repo`), which stayed under 474 pt.
- Now the panel has 800 pt on each side of Clawd (within the screen). The bubble is no wider than the room on the roomier side (`OverlayGeometry.maxBubbleWidth`); a longer name is cut with "…" so the row's words still show (`BubbleText.fitted`).
- The menu's rows put the state at a right tab stop at 380 pt; a 45-character Korean name is about 510 pt, so the menu grew past 600 pt. The menu's names stay at 20 characters whatever the setting (`SessionStore.menuNameLength`).

## Windows: VS Code and the Claude desktop app (2026-12-27)

Reported on Windows: VS Code alerts go only on a click, and the desktop app's alerts don't come. Windows 11 (26300),
VS Code 1.151.1, desktop app 1.11847.5.0 (MSIX), with the app's own CLI (2.1.170) and the CLI installed on the PC.

The desktop app itself was not run that day (see below). Its Code tab was imitated: its CLI with `CLAUDE_CODE_ENTRYPOINT=claude-desktop`,
stream-json in and out, `--setting-sources=user,project,local`, the user's Pinch hooks and a mock API.
- `SessionStart`, `UserPromptSubmit` and `Stop` arrive, and the turn alerts. The same inside the app's MSIX container:
  the helper's file lands in the real `%LOCALAPPDATA%` when the events folder already exists.
- A permission request and `AskUserQuestion` each send `PreToolUse` and `PermissionRequest`, and no `Notification` was seen.
- Closing the CLI's input after a turn sent no `SessionEnd`.
- **A turn that leaves a background shell running sends `Stop` with one task, and Pinch never alerted**, even for one
  200 s old. The only case here without an alert. After the fix the 200 s old one alerts.

VS Code, a window open on `courseworks` with a terminal running in `courseworks/course36`:
- The terminal had `TERM_PROGRAM=vscode` and, as VS Code was started from Windows Terminal, that tab's `WT_SESSION`.
- A click on the `course36` session raised that window.
- Two alerts in one window, one clicked: the other stayed with no input, and went after a mouse move in the window. An
  alert for another folder stayed.

### The desktop app itself (2026-12-28)

Desktop app 20.3155.1.0 (MSIX), its CLI 2.1.358, Code tab, local sessions in a test folder whose hooks also fed a
development copy of this branch, so the released 1.1.0 (same Windows code as 1.0.7) and the new build saw the same events.

| | 1.1.0 | New build |
|---|---|---|
| Short turn, no background task | alerts at once | alerts at once |
| Turn that leaves `sleep 170` in the background | no alert while it ran | alerts 2 min after `Stop` |
| `AskUserQuestion`, permission to write a file | alert after the 5 s grace | the same |
| Permission given, question answered | alert goes, then "done" | the same |
| Input in the Claude window after the alert | alert stays | alert goes |
| Session archived in the app (`SessionEnd`, reason `other`) | leaves the list | the same |

- Entrypoint `claude-desktop`, `CLAUDE_PID` set. When a background task ends, the app sends `UserPromptSubmit` and a new `Stop`.
- `Notification` (`permission_prompt`) comes about 6 s after a permission request or question; the older CLI sent none.
- A click on the bubble's row brought the minimized Claude window back (42 ms) and dismissed only that alert, but the app
  kept showing the chat it had open, not the one clicked. Input in the Claude window cleared the alerts of every desktop
  session, also of chats that weren't opened. Both fixed the same day, see below.
- This version's window title is `<chat title> — Claude` (the title cut at 80 characters), `Claude` on the New page.

After the fix, with alerts of three chats (`Stop` events of the same chats, put into the development copy's spool):
- Minimized window, click on the second row: that chat opened, the other two alerts stayed.
- Mouse moved with that chat open, then on the New page: both stayed. With another of the chats open: only its alert went.
- Window closed to the notification area, click on the last row: the window came back with that chat.
- A new chat waiting for an answer, left for the New page: the click went back to it with the question still open. The
  answer's "done" alert went with the next mouse move there.
- `claude://resume?session=` takes an archived chat out of the archive.

- Memory on this 4096×2160 screen at 200%: the new build held 261 MB at the end of the run. Measured again, 12 alert rounds
  took it from 117 to about 210 MB, 19 more left it at 212 to 219, and alerts left out held 226. The .NET heap was 23 MB and
  a forced collection gave nothing back. 1.1.0 held 129 MB at that point and had peaked at 220.

Not checked: quitting the app with sessions open, sessions in a git worktree, Cowork.

## Codex (2026-12-27)

Codex CLI 0.180.0, in a `CODEX_HOME` of its own with a mock model.

- Hooks go in `$CODEX_HOME/hooks.json`. Codex skips a new or changed hook until the person trusts it, at start-up or in `/hooks`. `hooks/list` on `codex app-server` gives `trustStatus` per command; Pinch read `untrusted` before and `trusted` after.
- The terminal app usually hands its sessions to a shared `codex app-server --listen unix://`. Hooks then run under that server (parent pid 1, no tty) with the environment of the terminal that first started it. Two sessions in two terminals both carried the first one's `ITERM_SESSION_ID`. `CodexTerminal` matched each to its own tty and iTerm session by folder.
- Such a session's `session_meta` says `source: vscode` although it is a terminal's; its `originator` is `codex-tui`.
- Async hooks run side by side. In a turn shorter than a second the `UserPromptSubmit` helper finished after the `Stop` one, and the session stayed "working"; `turn_id` settles it.
- `account/rateLimits/read` gives the 5-hour and weekly windows in about a second. Signed out it answers an error.
- `SessionEnd` was not seen when a terminal quit while the shared server ran the session; the session goes once its `codex` process is gone.

- Live through the shared server (QA): an approval request alerts after the 5 s grace, and approving, refusing with Esc, Esc during a turn, and a turn after `/new` (same terminal) all end in the right state.
- When the terminal is killed in the middle of a turn, the server sends `Interrupt` afterwards. The session keeps the process that is gone, so the next prune pass drops it.

Not checked live: the VS Code extension and the ChatGPT app.

## Memory on Windows (2026-12-27)

The installed 1.0.7 had run for 356 hours and held 1,120 MB. The .NET heap had 26 MB in use; some 880 MB was native heap,
and a forced collection gave nothing back.

- Cause: UI Automation. Each element asked for (`AutomationElement.FromHandle`, each `TreeWalker` step) leaves about 4 to 8
  blocks of native memory for good. Walking the taskbar's 37 elements left 145 blocks, about 17 KB, and Pinch walks it every
  30 s: 43,000 walks, some 700 MB. Reading a property of an element leaves nothing.
- Fix: `UiaTree` keeps the window's one element and gets the whole tree in one call with a `CacheRequest`: 0 blocks per
  read after the first 40 or so, and the same positions as the walk. The read of Windows Terminal's tabs, up to one a
  second while an alert waits, left 95 blocks and now leaves 0.
- .NET can misread such an answer (`IndexOutOfRangeException` in `ParseTreeDescription`): 6 of 543 reads with four readers
  at once, none of 377 with one. Asked again at once, it always worked, so `UiaTree` does that.
- `Pinch.exe --self-test` now fails when reading the taskbar leaves memory behind (seen failing with the old walk, 144 blocks).

The rest, driven in one process, counting the native blocks in use after each batch:

| What | Repeated | Blocks (about 100 bytes) left per round, last three batches | Private memory after the first batch, and at the end |
|---|---|---|---|
| Nothing (the 1 s tick) | 4 min | 0 | 69, 67 MB |
| Both characters jump out and leave | 110 | 0 | 124, 128 MB |
| Events drained | 4,760 | 0 | 82, 77 MB |
| Widget badge and animation changes | 274 | 0 | 85, 75 MB |
| Menu opened and closed | 70 | 9 to 124 | 95, 100 MB |
| Settings opened and closed | 166 | 8 to 35 | 194, 183 MB |
| `codex app-server` asked (a stand-in) | 290 | 1 to 12 | 123, 116 MB |
| `claude /usage` run (a stand-in) | 951 | 0 to 2 | 97, 83 MB |

Handles, GDI and USER objects stayed level in all of them. CPU, next to a build from before the Codex port: both use about 2%
of a core for the first half minute, then under 1% at rest, and 0.2 to 2.7% while a character moves in the taskbar.

Not measured: the fixed app over days, and Explorer's side beyond the 2,449 MB it had before and after some 900 walks.

## Codex on Windows (2026-12-27)

Codex CLI 0.180.0 from npm, Windows 11 (26300), PowerShell 7, in a `CODEX_HOME` of its own with a mock model.

How Codex behaves:
- It runs a hook's command through a shell, `pwsh.exe` here. `cmd /c if exist "X" "X" codex` works in cmd, Windows
  PowerShell 5.1 and PowerShell 7 with spaces, Hangul, `&`, `'` and `%` in the path, and exits 0 without an event when the
  helper is gone. A `$` in the path gives no event in PowerShell.
- The first terminal starts a shared server (`codex.exe app-server --listen unix:// … --managed-daemon`), which stays after
  the terminal quits. Hooks run under it with the first terminal's environment: two sessions in two tabs both carried the
  first one's `WT_SESSION`. The hook's `cwd` was right for each.
- The copy of `codex.exe` in the VS Code extension can't start that server ("no complete local package").
- At start Codex asks to review new hooks; "Trust all and continue" makes them run.
- `UserPromptSubmit`, `PreToolUse`, `PermissionRequest`, `Interrupt` (Esc on an approval and during a turn) and `Stop` came
  with a `turn_id`. `SessionEnd` came only when the server stopped.
- Tab titles: the folder at start, then `hello there | w1` with a spinner in front while working, and
  `[ ! ] Action Required | hello there | w1` during an approval.

Pinch, a development copy driving that CLI:
- Connect in Settings wrote `hooks.json`; the state went from "One step left" to "Connected" once the hooks were trusted.
- Two sessions at once: each was matched to its own terminal; the end of a turn and an approval alerted, and Esc in both
  cases took the alert or the working state away. `codex exec` didn't alert.
- In Windows Terminal with two Codex tabs, opening a session selected its own tab, both ways, and the session in the front
  tab counted as looked at.
- Two terminals closed, one of them in the middle of a turn: both sessions left the list within a minute while the shared
  server ran on. The server still finished the turn and sent its `Stop`; before the fix that brought the session back as
  "done" for good, as the server's own process lives on. `CodexTerminal.IsLeftover` passes such an event over.
- "Connect Codex…" in the menu, Disconnect, Connect again and "Uninstall Pinch…", over a `hooks.json` with a hook of the
  user's own: that hook stayed throughout, and after Disconnect and after the uninstall the file was the original again.
- Both characters out: side by side with one bubble holding both rows. A click on the Codex row in Clawd's bubble opened
  that session and dismissed only its alert.
- Usage from a stand-in `codex` program: bars for both tools in the menu, and in the taskbar for the character shown.
- Two copies of Pinch in one taskbar (the installed one and a development copy) push each other's widget aside when
  both show usage. Only seen with a development copy; `-Style trayOnly` avoids it.

Not checked: the VS Code extension's and the desktop app's own sessions, usage from a signed-in Codex, Windows 10.
