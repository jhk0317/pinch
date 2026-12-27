<img src="docs/icon-preview.png" width="96" alt="Pinch app icon: Clawd, the pixel character from Claude Code">

# Pinch: Claude Code notifications for macOS and Windows

[![Latest release](https://img.shields.io/github/v/release/jhk0317/pinch)](https://github.com/jhk0317/pinch/releases/latest)
[![Buy Me a Coffee](https://img.shields.io/badge/Buy%20me%20a%20coffee-ffdd00?logo=buymeacoffee&logoColor=000)](https://buymeacoffee.com/jhk0317)

Pinch is a free, open-source app for macOS and Windows that tells you when a
[Claude Code](https://code.claude.com) session finishes or is waiting for your approval. Clawd,
Claude Code's pixel mascot, jumps from the menu bar onto your screen, plays a short sound and shows a
bubble with the session's name. Click Clawd or the bubble to go to that session's terminal tab.

Pinch is for running several Claude Code sessions at once, or for leaving one to work while you do
something else. It can also show your Claude usage (the 5-hour session limit and the weekly limit)
in the menu bar.

- Runs on macOS 14 Sonoma or later (Apple silicon and Intel Macs) and on Windows 10 and 11 (x64).
- Works with Claude Code in iTerm2, Terminal, VS Code and the Claude desktop app.
- Download the signed and notarized DMG from [Releases](https://github.com/jhk0317/pinch/releases/latest).
  Pinch updates itself after that.
- MIT license. See [Pinch for Windows](#pinch-for-windows) below for the Windows version.

> Pinch is not affiliated with Anthropic. Clawd is a trademark of Anthropic, PBC.
> All character art is in `Resources/Skins/clawd/`, so replacing that one folder replaces the character.

## Get notified when Claude Code finishes

When a session's turn ends (the `Stop` hook), Clawd jumps out right away with the "done" sound, and
the menu-bar icon shows a red badge with the number of sessions waiting for you. By default Clawd
stays on screen and bounces again every 20 seconds until you click it or open the session. You can
have it bounce once and go back to the menu bar instead; the badge keeps the count.

Sessions that finish around the same time share one bubble, one line each, newest at the bottom. A
green dot starts the line of a finished session and an orange dot the line of a session waiting for
approval.

## Know when Claude Code needs your approval

Pinch also alerts when a session stops at a permission prompt or asks you a question (a
`PermissionRequest`, a `permission_prompt` notification or an elicitation dialog). It waits 5
seconds first, so a prompt you approve straight away never sets it off.

## Go to the right terminal tab

| Where the session runs | Clicking takes you to |
|---|---|
| iTerm2 (including background-hosted sessions) | the exact tab and split |
| Terminal.app | the exact tab |
| VS Code (Claude Code extension) | the window for that folder |
| Claude desktop app (Code tab) | the app (on Windows, that chat) |
| anything else | the app |

Press ⌃⌥J to go to the newest session waiting for you, and again for the next one. You can change the
shortcut in Settings. **Dismiss all** in the menu clears every alert.

## See all your Claude Code sessions in the menu bar

Click Clawd in the menu bar to list your sessions. Sessions waiting for you come first and are marked
with an orange dot; working sessions have three gray dots that hop while the menu is open. Each row
shows the session's name, the state, how long ago it changed and the app the session runs in. The
name is the session's title when it has one (the name the Claude desktop app shows, or one you set
with `/rename`). Otherwise it is the folder name followed by the title Claude Code gives the session
after its first prompt, like `api · Fix the login redirect`. Before that title exists, the folder
name alone, and when two such sessions run in the same folder, the start of each one's last prompt
tells them apart. Settings › Alerts › Session name length sets how much of a name the bubble shows;
the menu keeps names short and cuts them to fit beside the state. Click a row to go to that session.

The menu-bar Clawd types while any session is working.

## When Pinch stays quiet

- It doesn't alert for the iTerm2 or Terminal tab you are already looking at.
- While your screen is shared, recorded or mirrored, it holds back the sound, the jumping, or both
  (you choose during setup; the default is both). When sharing ends, it shows what you missed. macOS
  has no public API for this, so Pinch looks up SkyLight's private `CGSIsScreenWatcherPresent` at
  runtime. Focus mode can't be read without an entitlement Apple doesn't give to apps outside the
  App Store.
- **Quiet for a while** in the menu mutes sounds for an hour, or mutes sounds and jumps for 30
  minutes, an hour or until tomorrow morning.
- `claude -p` and SDK runs, subagents and `/loop` cycles never alert.
- If a turn ends while Claude waits for a background task it started, such as a test run, Pinch waits
  for the turn Claude starts when the task finishes. If nothing happens for 2 minutes, it alerts
  anyway. A turn that ends with only tasks that were already running when you sent your prompt, such
  as a dev server, alerts right away.

## Track Claude usage limits in the menu bar

This part is optional. Pinch shows your Claude session (5-hour) and weekly usage next to Clawd and at
the top of the menu. The color follows your pace, which is the share of the window that has passed:
green while usage is under 70% of the pace, yellow from 70%, and red once usage reaches the pace.
Next to Clawd you see the session figure, or the week's (`W 85%`) when the week is further along its
pace; Settings › Usage › Usage shown can fix it to the session or the week, or show both.
Each time usage crosses a threshold you set (80% and 100% by default), Clawd hops a few times and
goes back on its own. It hops once more when a limit resets.

The numbers come from Claude Code. With your OK, Pinch adds a status line to Claude Code, which
updates it after each reply. A status line you already have keeps running and comes back when you
turn this off. When the numbers are older than a minute, Pinch runs `claude -p /usage` in the
background (you can choose every 5 or 10 minutes, or never). That run has hooks turned off, saves no
session and sends nothing to a model. It pauses while the screen is locked or off and after 5 minutes
without input. Pinch never reads your Claude credentials. Per-model limits such as Fable, and extra
usage, are only shown on claude.ai; the menu links there.

When a 5-hour session resets, Pinch starts the next one right away, so the reset after it comes
sooner. It runs `claude -p hi --model haiku` once, with no tools, a one-line system prompt, hooks
turned off and no saved session, and ignores the answer. Unlike `/usage`, this message reaches a
model and uses a little of your plan. It goes out a minute after a session ends, also while you are away
or the screen is locked (a Mac or PC that is asleep sends it when it wakes), but not while the week is at
its limit. A minute later Pinch runs `/usage` once, even while you are away, to learn when the new
session ends. Turn it off in Settings › Usage › Start the next session right away.

## Use it with Codex

Pinch also works with [Codex](https://developers.openai.com/codex), on its own or next to Claude Code. The first-run
window offers the tools it finds; later, choose **Connect Codex…** in the menu or go to Settings › General. Codex has
its own character, a blue robot with a cloud for a head, which jumps out when a Codex session finishes or waits for
approval.

- Codex runs new hooks only after you trust them: type `/hooks` in Codex and trust Pinch's. Settings › General shows
  the steps until you have.
- With both tools connected, Settings › General › Menu bar characters (Taskbar characters on Windows)
  shows them side by side, one at a time (the tool you used last), or always just Clawd or just Codex.
  Alerts from both tools jump out either way.
- Usage comes from your own Codex (`codex app-server`), which Pinch asks in the background. No model runs, and Pinch
  never reads your Codex credentials.
- When two Codex terminals are open in the same folder, Pinch may open the terminal app instead of the exact tab.
- `codex exec` runs don't alert.

## Sounds

Pinch has ten sounds, synthesized for it: Babble (the default), Thock, Marble, Clicky,
Typewriter + ding, 8-bit, Kalimba, Water drop, Knock knock and Pen + click. Each has a "done" and a
"waiting" version, and each plays one of four slightly different takes at random. You pick one during
setup and can change it, and the volume, in Settings.

## Install

1. Download the latest `Pinch-x.y.z.dmg` from
   [Releases](https://github.com/jhk0317/pinch/releases/latest). It is signed with a Developer ID and
   notarized by Apple.
2. Open it and drag Pinch into Applications.
3. Open Pinch. The first-run window shows what it will add to Claude Code's `settings.json` and asks
   before adding its hooks. Then you pick a sound and try a test alert.

You need macOS 14 or later, and Claude Code or Codex.

## Pinch for Windows

Pinch also runs on Windows 10 and 11 (x64). Clawd lives in the taskbar next to the usage numbers
instead of the menu bar, and it does the same things: it jumps out with a sound when a Claude Code or
Codex session finishes or needs approval, takes you to that session's Windows Terminal tab, VS Code or
console window, and shows your usage limits. It also installs its hooks into Claude Code running in
WSL (Codex in WSL isn't connected yet).

- Download `Pinch-x.y.z-setup.exe` from [Releases](https://github.com/jhk0317/pinch/releases/latest).
- The installer is per-user: it needs no administrator rights and puts Pinch in your user folder.
  Uninstall it from Pinch's Settings, or from Windows' installed apps.
- An installer without a code-signing certificate makes Windows SmartScreen say "Windows protected
  your PC" the first time; choose **More info**, then **Run anyway**.
- Pinch for Windows updates itself from the same feed as the Mac's, checked with the same signing
  key, and installs an update while you are away.
- The first-run window asks before it changes Claude Code's `settings.json`, in Windows and in each
  WSL distro it finds, or Codex's `hooks.json`.
- Settings › Usage › Usage shown picks the figures in the compact taskbar display, as next to the Mac's
  Clawd; in the detailed one it picks the rows (Auto keeps both). A session in WSL keeps its folder name:
  Pinch doesn't read titles from WSL transcripts.
- A session named `folder · title` is found in Windows Terminal by its title alone too, which is what
  Claude Code shows in its tab.

## Updates

Pinch updates itself (from 0.2.0 on). Once a day it asks GitHub whether there is a newer release;
that request carries only the Pinch and Sparkle versions and your preferred languages (the
browser-style `Accept-Language` header). A new version is downloaded and checked against Pinch's
signing keys. It installs while you are away and Clawd has nothing to show you (after a day of
waiting, whenever you have been away for half an hour), when you choose **Restart to Update** in
the menu, or when Pinch quits. Turn it off, or check by hand, in **Settings → About**.

## Privacy

Pinch sends no analytics. Its own network traffic is for updates: the daily check and, when there is a
new version, the download. The usage refresh and the message that starts the next session run your
own Claude Code, which talks to Anthropic as it always does.

The app reads the hook events, plus the end of a session's transcript to notice when you press Esc or
deny a permission and to find the session's titles. It keeps each session's titles and the first 200
characters of its last prompt in `~/Library/Application Support/Pinch/state.json`, so the menu can
tell sessions in the same folder apart.

## How Pinch works with Claude Code hooks

Pinch adds one entry per event to `~/.claude/settings.json` for these events: `SessionStart`,
`UserPromptSubmit`, `PreToolUse`, `PostToolUse`, `PostToolUseFailure`, `PermissionRequest`,
`Notification`, `Stop` and `SessionEnd`.

```json
{ "type": "command", "command": "[ -x \"$HELPER\" ] && \"$HELPER\" || true", "async": true, "timeout": 10 }
```

`$HELPER` stands for the full path, `~/Library/Application Support/Pinch/bin/notifier-hook`, written
out in quotes. The `[ -x … ]` check keeps hooks left behind by a deleted app silent.

- Every hook runs async. The helper writes one small JSON file (under 4 KB) to
  `~/Library/Application Support/Pinch/events/` and exits. It never fails a session.
- Before changing `settings.json`, Pinch writes a backup (`settings.json.bak-YYYYMMDD-HHMMSS`). It
  keeps your existing hooks, key order and formatting, and a symlinked settings file stays a symlink.
- **Uninstall Pinch…** (or **Settings → Remove** for the hooks alone) takes out only the entries this
  copy of Pinch added.
- If Pinch isn't running, the helper stops writing once 2,000 unread events have piled up.

The spool format is documented in [docs/event-schema.md](docs/event-schema.md). What each Claude
Code client actually sends is recorded in [docs/verification.md](docs/verification.md).

For Codex, Pinch adds the same kind of entry to `~/.codex/hooks.json` (or `$CODEX_HOME`), for `SessionStart`,
`UserPromptSubmit`, `PreToolUse`, `PostToolUse`, `PermissionRequest`, `Interrupt`, `Stop` and `SessionEnd`.

## Uninstall

Choose **Uninstall Pinch…** from the menu-bar menu (also in Settings → About). After you confirm,
Pinch:

1. takes its hooks out of Claude Code's `settings.json` and Codex's `hooks.json`, and leaves a backup next to each. Only the
   entries Pinch added are removed. If the file can't be changed (for example, it isn't valid JSON),
   Pinch stops here and removes nothing else;
2. turns off Open at login and resets its Automation access;
3. deletes `~/Library/Application Support/Pinch` and its preferences;
4. moves itself to the Trash and quits.

If you already dragged the app to the Trash, its leftover hooks do nothing: each one runs the helper
only if it still exists. To clean up by hand, delete the entries that mention `notifier-hook` from
`~/.claude/settings.json`, then run:

```sh
rm -rf ~/Library/Application\ Support/Pinch
defaults delete io.github.jhk0317.pinch
```

## Build from source

Requires Xcode 16+ (or the Swift 6 toolchain).

```sh
scripts/bundle.sh          # builds and ad-hoc signs build/Pinch.app
open build/Pinch.app       # or copy it to /Applications first
```

On first run Pinch asks before it changes anything (see the hooks section above). A copy you build
yourself doesn't update itself; only the signed releases do.

## Development

```sh
swift test                                    # core logic: states, alerts, installer, ...
NOTIFIER_ROOT=/tmp/pinch-dev open -n build/Pinch.app --env NOTIFIER_ROOT=/tmp/pinch-dev
NOTIFIER_ROOT=/tmp/pinch-dev scripts/send-test-event.sh Stop s1 ~/Desktop/some-project
log show --predicate 'subsystem == "notifier"' --info --last 5m
```

- `NOTIFIER_ROOT` points the app, and a helper run from a build folder, at a scratch data folder. The
  installed helper in `<data folder>/bin` ignores it.
- `NOTIFIER_CLAUDE_SETTINGS` points the installer at another settings file.
- The sounds are rendered from the original WebAudio synth in `tools/sounds`:
  `cd tools/sounds && npm ci && node render.mjs`. The script also sets each sound's level.
- `scripts/make-dmg.sh` builds the drag-to-Applications DMG with
  [dmgbuild](https://github.com/dmgbuild/dmgbuild) (pinned in `tools/dmg/requirements.txt`, installed
  into `build/.venv-dmg`). Its background comes from the Clawd sprite:
  `swift tools/dmg/make-background.swift` writes `Resources/DMG/background.tiff`.
- The Windows port (C#, .NET) is in `windows/`; `dotnet test windows/Pinch.sln` runs its tests, and
  `windows/tools/dev-run.ps1` starts a development copy that touches neither your data nor your Claude
  Code settings.
- The design and plans are in `docs/superpowers/`.

## Releasing

See [docs/RELEASING.md](docs/RELEASING.md). CI runs the tests on every push. Bumping `VERSION` in
`Config/app.env` on `master` builds, signs and notarizes a DMG, publishes it as a release, and
updates the feed installed copies check.

## Support

If Pinch saves you some waiting time, you can [buy me a coffee](https://buymeacoffee.com/jhk0317).

## License

MIT; see [LICENSE](LICENSE). The Clawd character is a trademark of Anthropic, PBC and is not
covered by the license.
