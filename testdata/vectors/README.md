# Shared test vectors

Pinch's rules exist twice: in Swift (`Sources/NotifierCore`, the Mac app) and in C# (`windows/src/Pinch.Core`, the Windows app). These files hold inputs and expected results that **both** test suites check, so the two can't drift apart (Windows spec §6.5).

- Swift runner: `Tests/NotifierCoreTests/VectorTests.swift` (+ `VectorSupport.swift`)
- C# runner: `windows/tests/Pinch.Core.Tests/Vectors/`

## Format

```json
{ "area": "usage", "cases": [ { "name": "…", "input": { "fn": "<op>", … }, "expected": <json> } ] }
```

- Case names are unique within a file; both runners report failures by name.
- **Times are Unix seconds**, everywhere in a vector. The one exception is a `prefs` object: it is the persisted `AppPreferences` JSON, whose dates (`snoozeUntil`) are Swift `Date` seconds since 2001-01-01.
- Results compare structurally: numbers within a microsecond (or 1e-9 relative; Swift's `Date` keeps seconds since 2001 and loses digits there), booleans are not numbers, strings in Unicode NFC (macOS hands back some names decomposed), object key order is ignored unless a case says `"ordered": true`. Update mode writes strings in NFC.
- A case with `"platform": "windows"` in its input is checked by the C# suite only (Swift skips it). Cases without a platform, or with `"mac"`, are checked by both.

## Changing a rule

Swift is the reference. Change the Swift code, then let Swift rewrite the expected values:

```sh
PINCH_UPDATE_VECTORS=1 swift test --filter Vector
git diff testdata/vectors    # read every changed expectation
```

The C# suite then fails until the C# port does the same. Windows-only cases (`"platform": "windows"`) are not written by Swift: their expected text was generated in the same format Swift writes (Python's `json.dumps(indent=2, ensure_ascii=False)` plus a final newline); edit them the same way.

## Files and ops

| File | Ops (`input.fn`) |
|---|---|
| `usage.json` | `parse {statusLine, now}`, `fold {saved, steps: [{from, report, now}]}` (a session `from` reports its status line's numbers; each step gives the reading, null when nothing is written), `newest {a, b}`, `claudeState {text}` (Claude Code's `.claude.json`), `current {reading, now}`, `level {percent, thresholds}`, `menuBar {reading, mode, now}` (gives `{weekly, percent, pace}`), `pace {window, kind, now}` (gives `{allowance, elapsed, status}`, the numbers rounded to 3 places by each runner), `normalized {values}`, `refresh {steps: [{due: {now, newest, interval, idle, locked}} or {begin: t} or {finish: "refreshed"\|"failed"\|"unrecognized", now}]}` (each step gives `{due or began, running, failures, stopped}`), `refreshOutcome {exitCode, output, saved, startedAt}`, `refreshEnvironment {settingsPath, home, existing}`, `statePath {settingsPath, home, existing}` (`existing`: the files that exist), `refreshInterval {seconds}` |
| `usage-monitor.json` | `scenario {session, weekly, steps: [{observe: reading} or {tick: {now, limitBack}}]}`, `commands {notices, prefs, now, sharing}` |
| `statusline.json` | `render {reading, config, now}`, `compose {previous, ours, append}`, `config {json}` |
| `clawd.json` | `motion {name, bounces?, duration?, gaze?, mood?}` (a `ClawdMotions` member), `frameAt {motion, elapsed}`, `wearing {motion, hat, available}`, `sequence {steps}` (`FrameSequencer` with a fake wait; steps `{play, completion?, thenPlay?}`, `{wake}`, `{finish}`, `{stop}`, `{hold}`, `{dark}`, `{check}`; gives the events `{show}`, `{wait}`, `{cancel}`, `{completed}`, `{playing, pending}` in order), `validate {skin or skinFile}` (`"ok"` or `{error}`), `stageRows {skin or skinFile, frame}`, `pixel {skinFile, frame, x, y, stage}`, `hasStageFrame {skinFile, frame}`, `bubbleParts {format}` |

Shapes:

- reading: `{"session": {"usedPercentage": n, "resetsAt": t} | null, "weekly": … | null, "observedAt": t}`
- notice: `{"kind": "session"|"weekly", "event": {"crossed": {"threshold": n, "percent": n}} | "limitBack", "resetsAt": t | null}`
- presentation command (Swift `PresentationCommand`, C# `PresentationCommand`): `{"jumpOut": {lines, overflow, sound}}`, `{"update": {lines, overflow, hop, sound}}`, `{"rebounce": {sound}}`, `{"returnToMenuBar": "acknowledged"|"heldBack"|"timedOut"}`, `{"sound": "done"|"waiting"}`, `{"notice": {notices, sound}}`; a line is `{"session", "kind", "raisedAt"}`; `sound` is null when silent.
