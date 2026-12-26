# Codex support (design)

Approved by the maintainer on 2026-12-27.

## Why

Pinch only works for people who use Claude Code. It should be just as useful to someone who uses only
Codex, only Claude Code, or both at once.

**Success:** a Codex-only user installs Pinch and never meets a Claude character, setting or warning. A
Claude-only user notices no change. Someone with both sees all sessions in one place and can tell at a
glance which tool is calling.

## What the maintainer decided

- All three kinds of user are supported.
- Codex's character is the blue cloud-headed robot from the picture they gave (`>_` on a dark screen face
  and on the belly).
- With both tools connected, how the menu bar shows them is a setting.

Everything else here is a proposal, approved with this document.

## What the person sees

### First run and connecting

- Pinch looks for each tool: its config folder (`~/.claude`, `~/.codex`) or its executable. It offers to
  connect the ones it finds, each with its own checkbox, showing the file it will change. With neither
  found, it shows both and says which file it would create.
- An existing user who has Codex is asked once, from the menu, like "Turn on usage…" is today. Nothing is
  changed in `~/.codex` without a yes.
- Settings has a row per tool: connected or not, Connect/Remove, and the config folder when it isn't the
  default (`CODEX_HOME`, like `CLAUDE_CONFIG_DIR` today).
- **Trusting the hooks:** Codex runs a new hook only after the person trusts it. After connecting, Pinch
  shows "One step left: open Codex, type `/hooks` and trust Pinch's hooks", and clears it by itself once
  they are trusted. Pinch never trusts its own hooks or edits Codex's trust records.

### Menu bar

One tool connected: that tool's character alone, and no layout setting. Both connected: Settings › General ›
**Menu bar characters**:

| Choice | Shows |
|---|---|
| **Side by side** (default) | one item: `[Clawd] 42%  [Codex] 5%` |
| **Separate icons** | two items, one per tool, that can be moved apart. Both open the same full menu |
| **One at a time** | one item: the character and usage of the tool used last. While alerts are pending, the tool of the newest one |

- Each character shows its own tool's state: typing while a session works, worried when its hooks are
  broken, a red badge counting its own sessions. In "One at a time" the badge counts both tools' sessions.
- The existing usage settings (off, session, week, both) apply to both tools.

### Menu

One list, in today's order. With both tools connected, each row starts with a small marker of its tool.
Usage has one section per connected tool that has numbers.

### Alerts

- The character of the tool that is calling jumps from its own spot. When both have alerts they stand side
  by side and share one bubble, one line per session as today. When one tool's alerts are all checked, its
  character goes back and the other stays.
- Clicking a character goes to its newest session. Sounds, the shortcut, snooze, screen sharing and Dismiss
  all work across both tools as they do now.
- Usage notices use the character of the tool they are about.

### The Codex character

- Redrawn as pixel art in the skin format; the picture is a blurry screenshot and only a reference. It is
  nearly square, unlike Clawd (16×10), so the overlay and the menu bar stop assuming Clawd's shape. The two
  characters stand at the same height on screen.
- Its face is the screen: `>` and `_` do what Clawd's eyes do (blink, look aside, happy, asleep).
- It has every motion Clawd has, the night and December hats included.
- **The still character is shown to the maintainer, large and at menu-bar size, before the other frames are
  drawn.**
- Like Clawd, it is another company's character. The README's note names OpenAI too, and the art stays in
  one replaceable folder, `Resources/Skins/codex/`.

## What Codex provides

Checked on 2026-12-26 with Codex CLI 0.180.0 (in a scratch `CODEX_HOME` with a mock model), and in
[Codex's hook docs](https://developers.openai.com/codex/hooks).

| Need | Source |
|---|---|
| Turn starts, tools, turn ends | hooks `UserPromptSubmit`, `PreToolUse`, `PostToolUse`, `Stop` |
| Approval | hook `PermissionRequest`. There is no `Notification` event, so the 5-second grace applies, as for Claude in VS Code |
| Esc | hook `Interrupt`; the transcript isn't needed |
| Session ends | hook `SessionEnd` |
| Title | `thread_name` in `$CODEX_HOME/session_index.jsonl` |
| Usage | `codex app-server`, method `account/rateLimits/read`: percent, window length and reset time. It took 1.1 s, calls no model, and Pinch reads no credentials |
| Hook trust | the same server's `hooks/list` (`trustStatus`) |

Consequences:

- `~/.codex/hooks.json` has the same shape as Claude's `settings.json`, so the installer, its backups and its
  uninstall are reused with a different event list.
- Hooks are async, except `SessionEnd`: Codex always runs that one synchronously and shows a warning when it
  is marked async. `SessionEnd` and `Interrupt` allow at most 3 seconds.
- **The hook command must stay the same from release to release.** Changing it makes Codex ask for trust again.
- The helper is told its tool by an argument (`notifier-hook codex`). The environment can't tell: Codex
  started from inside a Claude session inherits Claude's variables, which must be ignored for a Codex event.
- `codex exec` runs never alert, like `claude -p`. The transcript's first line says `source: "exec"`.
- Usage windows are told apart by their length, not their position: up to a day is the session, longer is
  the week. A plan may report only one.
- Codex documents neither the transcript nor the index as stable. If either can't be read, the session is
  named by its folder and nothing else breaks.

### Sessions run by Codex's background server

Checked on 2026-12-27: with the shared server running, a normal `codex` in a terminal hands its session to that
server, and the hooks run there. They carry the tab of the terminal that **first started the server**, so
trusting it would open the wrong tab. (With `--dangerously-bypass-hook-trust` Codex doesn't use the server,
which is why the first test looked fine.) When the hook's parent is an `app-server`, Pinch therefore:

1. ignores the terminal details the hook passes;
2. finds the `codex` process in a terminal whose folder matches the session's, and takes the tab from it. A
   session keeps the terminal it was matched to, and that terminal isn't offered to another session;
3. if none or several are left, opens the terminal app when they all run in the same one, and never guesses a tab.

A server started by VS Code or the ChatGPT app belongs to that app, and a click opens it. What those two clients
send beyond that is unchecked and goes in `docs/verification.md` once someone runs them.

## Approaches

**Telling the tools apart**

- **One app, each session marked with its tool (chosen).** The alert rules, sounds, bubble and navigation are
  shared, and both tools appear in one list.
- A second app for Codex: no risk to today's app, but two menus, two updaters and characters that jump over
  each other. It fails people who use both.
- A general plug-in system for any tool: more than two tools need. Marking sessions doesn't rule it out.

**Reading Codex**

- **Hooks (chosen).** Documented, and the same model Pinch already uses.
- Codex's `notify` setting: it holds one command, and the maintainer's is already used by Codex Computer Use.
- Watching the transcripts: no trust step, but an undocumented format and no reliable approval signal.

**Menu bar**: side by side, separate or one at a time. The maintainer chose to make it a setting.

## Builder's constraints

- An event, saved session or preference without a tool means Claude, so files from 1.0.4 and helpers already
  installed keep working. The spool schema stays v1 with one optional field.
- Usage readings, thresholds already alerted, hook health and the "stopped" state are kept per tool. One
  tool's failure never marks the other as broken.
- Hook health for Codex has a state of its own, "waiting for trust", which is not "broken".
- Codex usage is refreshed on the interval the person chose and pauses like Claude's (screen locked, away).
  It needs no status line. The executable may be on the login shell's `PATH` or inside the ChatGPT app.
- Uninstall removes Pinch's entries from both tools' files, and only those.
- Rules go in NotifierCore with shared vectors. All new text is in English and Korean.

## Not in this version

- **Windows.** It is still behind the Mac app; Codex support is added to `docs/windows-catch-up.md`.
- Starting the next 5-hour session automatically for Codex. It spends the person's plan, so it is a separate decision.
- Codex Cloud tasks, which run no local hooks, and Codex credits.
- Choosing a different character per tool.

**It would be a failure if** a Codex-only user sees Claude warnings, a click opens the wrong tab, a
Claude-only user's app changes, or an update makes Codex ask for trust again.

## Known limit

Codex sends nothing when an approval is given, only when the approved command finishes. A command approved
quickly that then runs longer than 5 seconds can therefore look like a wait and alert. The README says so.

## Testing

- Core: hook payloads, the store's rules for Codex events, `hooks.json` install and uninstall, usage parsing,
  1.0.4 state files, and the badge and character for each layout.
- By hand: Codex only, Claude only and both; the three layouts; both characters out at once; trust pending;
  Esc; approval; a session with the background server.

## Left to the builder

Names in code, exact wording, the tool marker's look, spacing between characters, and the pixel grid.

## Added after QA: always one character (2026-12-27)

The menu-bar setting also offers "Clawd only" and "Codex only". The character shown speaks for both tools: its badge
counts both, it types while either works, and it warns about either's hooks. The other tool's character still jumps
out with its alerts, from behind the one shown, which stays in the menu bar. Usage beside it is its own tool's.

## Added after a UX review: less on screen (2026-12-27)

- Menu: hooks that work take no row (only a problem, or that no signal has come yet, shows). With both tools, the usage
  page is a link beside the tool's name.
- Settings › General: one row per tool ("Connected", "Manage…"); its file, last signal, "Connect again" and "Disconnect"
  are in a sheet. The Codex trust step is a numbered list with a "Copy /hooks" button, the same in the first run.
- The "Separate icons" layout is gone: both icons opened the same menu. A saved one reads as side by side.
- Usage: the two settings only Claude Code has are in its section.
- The Mac app says connect and disconnect. The Windows app still uses its own "Install" strings.
