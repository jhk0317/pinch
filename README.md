<img src="docs/icon-preview.png" width="96" alt="Pinch icon">

# Pinch

[![Buy Me a Coffee](https://img.shields.io/badge/Buy%20me%20a%20coffee-ffdd00?logo=buymeacoffee&logoColor=000)](https://buymeacoffee.com/jhk0317)

A macOS menu-bar companion for [Claude Code](https://code.claude.com). Clawd lives in your menu bar
and types while your sessions work. When a session finishes or waits for your approval, Clawd jumps
down onto your screen and bounces, with a little sound and a bubble naming the session. Click Clawd
or the bubble and you land in that exact terminal tab.

It's built for running several sessions at once, or for walking away while they work, so you never
lose time to a session that finished ten minutes ago.

> **Unofficial; not affiliated with Anthropic. Clawd is a trademark of Anthropic, PBC.**
> All character art lives in `Resources/Skins/clawd/`, so swapping one folder replaces the character.

## What it does

- **Finished** (`Stop`): Clawd jumps out right away and plays the "done" sound.
- **Needs approval or input** (`PermissionRequest`, elicitation dialogs): after a 5-second grace
  period, so approving straight away never triggers it.
- **Stays until you check** (default): Clawd waits on screen and bounces again every 20 s. You can
  instead have it bounce once and go back; the menu-bar badge keeps the count.
- **Several sessions** finishing together share one bubble, one line each, newest at the bottom.
- **Quiet when you're already there**: no alert for the iTerm2/Terminal tab you are looking at.
- **Not alerted**: `claude -p` / SDK runs, subagents, turns that end with background tasks still
  running, and `/loop` cycles.
- **Quiet during meetings**: while your screen is shared, recorded or mirrored, Pinch holds back
  the sound, the jumping, or both (you choose during setup; default: both). When sharing ends, it
  shows anything you missed. Detection uses SkyLight's `CGSIsScreenWatcherPresent`, a private
  function looked up at runtime: macOS has no public API for this. Focus mode can't be read without
  an entitlement Apple doesn't give to apps outside the App Store.
- **Keyboard**: ⌃⌥J (configurable) jumps to the newest session waiting for you. Press it again
  for the next one. *Dismiss all* clears every alert.
- **Snooze** from the menu: mute sounds for an hour, or mute sounds and jumps for 30 min, 1 h or
  until tomorrow morning.
- **10 sounds** (keyboard thock, marble, clicky, typewriter, 8-bit, babble, kalimba, water drop,
  knock, pen), picked during first run and changeable in Settings.
- **Claude usage** (optional): your session (5-hour) and weekly usage next to Clawd and at the top
  of the menu, colored as it nears the limit. Each time usage crosses a threshold you set (default
  80% and 100%), Clawd hops a few times and goes back on its own; it hops once more when a limit
  resets. The numbers come from the status line Claude Code feeds them to, which Pinch adds with
  your OK (a status line you already have keeps running and comes back when you turn this off). No
  credentials are read and nothing leaves your Mac. Per-model limits such as Fable and extra usage
  are only on claude.ai; the menu links there.

| Where the session runs | Clicking takes you to |
|---|---|
| iTerm2 (including background-hosted sessions) | the exact tab and split |
| Terminal.app | the exact tab |
| VS Code (Claude Code extension) | the window for that folder |
| Claude desktop app (Code tab) | the app |
| anything else | the app |

## Install

1. Download the latest `Pinch-x.y.z.dmg` from
   [Releases](https://github.com/jhk0317/pinch/releases). It is signed and notarized.
2. Open it and drag **Pinch** into **Applications**.
3. Start Pinch. The first-run window asks before it adds its hooks to Claude Code.

Requires macOS 14 or later (Apple silicon or Intel) and Claude Code.

Pinch keeps itself up to date (from 0.2.0 on). Once a day it asks GitHub whether there is a newer
release; that request carries only the Pinch and Sparkle versions and your preferred languages (the
browser-style `Accept-Language` header). A new version is downloaded and checked against Pinch's
signing keys. It installs while you are away and Clawd has nothing to show you (after a day of
waiting, whenever you have been away for half an hour), when you choose **Restart to Update** in
the menu, or when Pinch quits. Turn it off, or check by hand, in **Settings → About**.

## Uninstall

Choose **Uninstall Pinch…** from the menu-bar menu (also in Settings → About). After you confirm,
Pinch:

1. takes its hooks out of Claude Code's `settings.json` and leaves a backup next to it. Only the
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

On first run Pinch asks before touching anything. See the next section. A copy you build yourself
doesn't update itself; only the signed releases do.

## How it hooks into Claude Code

Pinch adds one entry per event to `~/.claude/settings.json` for these events: `SessionStart`,
`UserPromptSubmit`, `PreToolUse`, `PostToolUse`, `PostToolUseFailure`, `PermissionRequest`,
`Notification`, `Stop` and `SessionEnd`.

```json
{ "type": "command", "command": "[ -x \"$HELPER\" ] && \"$HELPER\" || true", "async": true, "timeout": 10 }
```

`$HELPER` stands for the full path, `~/Library/Application Support/Pinch/bin/notifier-hook`, written
out in quotes. The `[ -x … ]` check keeps hooks left behind by a deleted app silent.

- **It never slows a session.** Every hook runs async. The helper writes one small JSON file (under
  4 KB) to `~/Library/Application Support/Pinch/events/` and exits. It never fails a session.
- **Your settings stay yours.** A backup (`settings.json.bak-YYYYMMDD-HHMMSS`) is written first.
  Existing hooks, key order and formatting are kept, and symlinked settings files stay symlinks.
- **Removal is clean.** *Uninstall Pinch…* (or Settings → *Remove* for the hooks alone) takes out
  exactly the entries this copy of Pinch added. If Pinch isn't running, the helper stops writing once
  2,000 unread events have piled up.
- **Nothing leaves your Mac.** No network access, no analytics. The app reads only the hook
  events, plus the tail of a session transcript to notice Esc and permission denials.
  It keeps the first 200 characters of each session's last prompt in
  `~/Library/Application Support/Pinch/state.json`, so the menu can tell sessions in the same folder
  apart.

The spool format is documented in [docs/event-schema.md](docs/event-schema.md). What each Claude
Code client actually sends is recorded in [docs/verification.md](docs/verification.md).

## Development

```sh
swift test                                    # core logic: states, alerts, installer, ...
NOTIFIER_ROOT=/tmp/pinch-dev open -n build/Pinch.app --env NOTIFIER_ROOT=/tmp/pinch-dev
NOTIFIER_ROOT=/tmp/pinch-dev scripts/send-test-event.sh Stop s1 ~/Desktop/some-project
log show --predicate 'subsystem == "notifier"' --info --last 5m
```

- `NOTIFIER_ROOT` points the app and the helper at a scratch data folder.
- `NOTIFIER_CLAUDE_SETTINGS` points the installer at another settings file.
- The sounds are rendered from the original WebAudio synth in `tools/sounds`:
  `cd tools/sounds && npm ci && node render.mjs`.
- `scripts/make-dmg.sh` builds the drag-to-Applications DMG with
  [dmgbuild](https://github.com/dmgbuild/dmgbuild) (pinned in `tools/dmg/requirements.txt`, installed
  into `build/.venv-dmg`). Its background comes from the Clawd sprite:
  `swift tools/dmg/make-background.swift` writes `Resources/DMG/background.tiff`.
- The design and plan are in `docs/superpowers/`.

## Releasing

See [docs/RELEASING.md](docs/RELEASING.md). CI runs the tests on every push. Bumping `VERSION` in
`Config/app.env` on `master` builds, signs and notarizes a DMG, publishes it as a release, and
updates the feed installed copies check.

## Support

If Pinch saves you some waiting time, you can [buy me a coffee](https://buymeacoffee.com/jhk0317). ☕

## License

MIT; see [LICENSE](LICENSE). The Clawd character is a trademark of Anthropic, PBC and is not
covered by the license.
