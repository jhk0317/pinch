# Pinch for Windows — Plan 2: taskbar widget, tray icon, overlay, sounds, menu

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A Windows app the user can run on their PC: Clawd lives in the taskbar next to the clock with the usage beside it, types while a session works, pops **up** out of the taskbar with a bubble and a sound when a session finishes or waits, and opens a menu of sessions and snooze when clicked.

**Architecture:** A new WPF project `windows/src/Pinch.App` (`net10.0-windows`) runs the same event flow as the Mac `AppModel` (spool → `SessionStore` → `AttentionCenter` → presentation commands) on the rules already in `Pinch.Core`. Everything that can be decided without a screen goes into `Pinch.Core` and is tested there: the Mac motion/frame/skin rules are ported behind new shared vectors (Swift stays the reference, checked by the CI Mac job), and the Windows-only geometry, layout and text rules get C#-only unit tests. The app layer is thin and is checked by a `--self-test` run in CI and by the user on this PC.

**Tech Stack:** C# / .NET 10, WPF + `System.Windows.Forms.NotifyIcon` (tray), Win32 via `[LibraryImport]`, NAudio 2.2.1 (sound), xUnit; Node 22 for `tools/sounds` WAV rendering; GitHub Actions `windows-latest`.

**Spec:** `docs/superpowers/specs/2026-12-04-windows-port-design.md` §5.1, §5.2, §5.5, §6.6, with §8.1 (probe results). Behaviour not stated there follows the Mac spec `docs/superpowers/specs/2026-11-29-menubar-clawd-design.md` §5.2, §5.3, §5.5, §5.9, §5.11, and the Mac app itself (`Sources/NotifierApp/OverlayController.swift`, `MotionScript.swift`, `BubbleView.swift`, `StatusItemController.swift`, `MenuBuilder.swift`, `AppModel.swift`, `SoundPlayer.swift`).

## Global Constraints

- Plan 1's Global Constraints still hold (data folder and `NOTIFIER_ROOT`, Swift field names in files, never read Claude credentials, never touch the real `%USERPROFILE%\.claude\settings.json`, Mac stays green).
- No Swift toolchain on this PC: every change to `Sources/` or `Tests/` is verified by pushing the branch and watching both CI jobs (`test-and-package` and `windows`) go green. Shared rules are not changed; new vectors only describe existing Swift behaviour.
- Expected values in new vectors are written by hand from the Swift code (Swift update mode can't run here) in the format of `testdata/vectors/README.md`; the CI Mac job is what proves them.
- `Pinch.App` overrides `InvariantGlobalization=false` (dates in the user's regional format); `Pinch.Core.Tests` does too, so it can test `ko-KR` and `en-US`. `Pinch.Hook` stays invariant.
- Text comes from `Resources/{en,ko}.lproj/Localizable.strings` (single source); new keys go into both files. Skin from `Resources/Skins/clawd/skin.json`. Both are copied next to `Pinch.exe` at build.
- Windows sounds are WAV rendered by `tools/sounds` at build time, never committed.
- Sprites are drawn with nearest-neighbour scaling at a whole number of physical pixels per art pixel at every DPI (100–200%).
- The overlay never takes focus (`WS_EX_NOACTIVATE`, `ShowActivated=false`); clicks pass through everywhere except Clawd and the bubble.
- Development runs use `NOTIFIER_ROOT` (temp data folder) and `NOTIFIER_CLAUDE_SETTINGS` (temp settings file); the dev script never writes the user's settings.
- Navigation to the session's window, settings window, onboarding, sharing quiet, hot key, single-instance lock: Plan 3. Menu usage bars and `/usage` refresh: Plan 4. Updates, installer, self-contained publish: Plan 5. In this plan, clicking a session (bubble, Clawd, menu row) acknowledges it only.

## Review Focus

1. Display scale 125%/150%/175%: Clawd must stay crisp and the two usage rows must fit the 48-DIP taskbar. → Task 2 `SpritePixelIsWholeAtEveryScale`, `DetailedWidgetFitsTaskbarHeight`.
2. Explorer restarts (crash, update, `taskkill`) while Pinch runs: the widget and the tray icon come back by themselves within a few seconds. → Task 5 host re-attaches on `TaskbarCreated`; user check in Task 8.
3. Centered taskbar with many app buttons, or left-aligned with few: the widget never covers an app button; it shrinks to "compact", then to Clawd only. → Task 2 `LayoutShrinksBeforeOverlappingApps`.
4. Long session names and five waiting sessions: the bubble stays on screen (left of Clawd, or right when there is no room) and inside the overlay window. → Task 2 `BubbleFlipsRightNearLeftEdge`, `BubbleRowsAreCappedAndElided`.
5. No usage yet, a stale reading past its reset, or usage turned off: the widget shows Clawd alone, never "0%" or an old number. → Task 2 `NoReadingShowsClawdOnly`, `ResetWindowShowsAsZeroOnlyAfterReset`.

---

### Task 1: Shared vectors for Clawd's motions, frame sequencing, skin and bubble text

**Files:**
- Create: `testdata/vectors/clawd.json`, `windows/src/Pinch.Core/Clawd/FrameMotion.cs`, `…/Clawd/ClawdMotions.cs`, `…/Clawd/FrameSequencer.cs`, `…/Clawd/Skin.cs`, `…/Clawd/BubbleText.cs`, `windows/tests/Pinch.Core.Tests/Vectors/ClawdVectorTests.cs`, `windows/tests/Pinch.Core.Tests/SkinTests.cs`
- Modify: `Tests/NotifierCoreTests/VectorTests.swift` (new `clawd` area), `testdata/vectors/README.md` (ops table)

**Interfaces:**
- Vector ops (`area: "clawd"`), motion JSON = `{"steps": [[frame, seconds], …], "loops": bool}`:
  - `motion {name, bounces?, duration?, gaze?, mood?}` → motion JSON. Names: `menuIdle, typing, screenIdle, wait, bow, doze, startled, dance, cheer (bounces, duration), wave (gaze "left"|"right"), resting (mood "content"|"waiting"|"dozing")`.
  - `frameAt {motion, elapsed}` → frame name. `wearing {motion, hat: "santa"|"nightcap"|null, available: [frame]}` → motion JSON.
  - `sequence {steps}` → list of events. Steps: `{play: motion, withCompletion: bool}`, `{wake}` (fires the one pending wait), `{finish}`, `{stop}`, `{hold: frame}`, `{dark: bool}`. Events: `{"show": frame}`, `{"wait": seconds}`, `{"cancel": true}`, `{"completed": true}`, in the order they happen. Swift runs it with a fake `wait` that records the delay and keeps the wake.
  - `stageRows {skin, frame}` → `[string]`; `validate {skin}` → `"ok"` or `{"error": "missingFrame:<n>"|"badFrame:<n>"|"badColour:<k>"|"badSize"}`. `skin` is inline skin JSON; one case uses the real `Resources/Skins/clawd/skin.json` via `{"skinFile": "Resources/Skins/clawd/skin.json"}`.
  - `bubbleParts {format}` → `{prefix, suffix}`.
- C# (namespace `Pinch.Core`), ports of the Swift types of the same names: `MotionStep(string Frame, double Duration)`, `FrameMotion(IReadOnlyList<MotionStep> Steps, bool Loops)` with `Duration`, `FrameAt(double elapsed)`, `Wearing(Hat? hat, Func<string,bool> available)`; static `ClawdMotions` (same members, `Cheer(int bounces, double duration)`, `Wave(Gaze)`, `Resting(RestingMood)`); `FrameSequencer(Action<string> show, Func<double, Action, Action> wait)` with `Play(FrameMotion, Action? completion = null)`, `Stop()`, `Finish()`, `Hold(string)`, `IsPlaying`, `IsDark { get; set; }`; `Skin` (`Load(string path)`, `Validate()`, `Width/Height/StageWidth/StageHeight/BodyOrigin`, `HasStageFrame`, `StageRows`, `Rgba(string frame)`, `StageRgba(string frame)`) throwing `SkinException(string code)`; `BubbleText.Parts(string format)` → `(string Prefix, string Suffix)`.

- [ ] **Step 1:** Write `clawd.json`: one case per `@Test` in `Tests/NotifierCoreTests/FrameSequencerTests.swift` and `SkinTests.swift`, the `ClawdMotions`/`FrameMotion` tests in `ClawdMoodTests.swift` (the mood tests there are already in `clawd-mood.json`) and the `BubbleText` tests in `HotKeyTests.swift`, same names, plus one `motion` case per `ClawdMotions` member, `expected` written from the Swift code. Add the `clawd` area to `VectorTests.swift`.
- [ ] **Step 2: Failing C#** `ClawdVectorTests` (`[Theory]` over `clawd.json`) and `SkinTests.RealSkinLoadsAndHasEveryFrameTheAppUses` (every frame named by `ClawdMotions` plus `worried`, `sleep`, `typeA`, `typeB` renders from `Resources/Skins/clawd/skin.json`). Run `dotnet test windows/Pinch.sln -c Release`. Expected: FAIL (types missing).
- [ ] **Step 3:** Port the five Swift files. Run. Expected: PASS.
- [ ] **Step 4:** Push the branch; `gh run watch`. Expected: both CI jobs green (this is where the hand-written Swift expectations are proven; fix the vector, not the Swift code, if a case fails).
- [ ] **Step 5: Commit** `feat(windows): Clawd's motions, frame sequencer, skin and bubble text in C#, pinned by shared vectors`

### Task 2: Windows layout and text rules (C#-only)

**Files:**
- Create: `windows/src/Pinch.Core/Taskbar/TaskbarGeometry.cs`, `…/Taskbar/WidgetLayout.cs`, `…/Taskbar/TaskbarContent.cs`, `…/Taskbar/SpritePixel.cs`, `…/Taskbar/MotionPhases.cs`, `…/Text/Strings.cs`, `…/Text/UsageText.cs`, `…/Text/AppLabel.cs`, `windows/tests/Pinch.Core.Tests/TaskbarTests.cs`, `…/TextTests.cs`
- Modify: `Resources/en.lproj/Localizable.strings`, `Resources/ko.lproj/Localizable.strings`, `windows/tests/Pinch.Core.Tests/Pinch.Core.Tests.csproj` (`InvariantGlobalization=false`, copy `Resources/**` to output)

**Interfaces** (all coordinates in DIPs, y grows **down**, screen coordinates unless noted):
- `SpritePixel.Physical(double dipPerArtPixel, double dpiScale)` → `int` = `max(1, round(dipPerArtPixel × dpiScale))`. Widget Clawd: 2 DIP per art pixel (16×10 → 32×20). Landed Clawd: 4 DIP (64×40, Mac `landedSize`).
- `WidgetLayout.Measure(TaskbarStyle style, bool hasUsage, int badgeDigits)` → `Size`; `WidgetLayout.Choose(TaskbarStyle preferred, double freeWidth, bool hasUsage, int badgeDigits)` → `TaskbarStyle` (`Detailed` → `Compact` → `ClawdOnly`, the first that fits `freeWidth`). Sizes from the mockup (`docs/superpowers/specs/mockups/2026-12-04-windows-taskbar.html`, `.pw`): padding 9, gap 9, Clawd 32×20, rows 11.5-DIP text with 15-DIP line height and 3 gap, bar = 10 segments 5×9 with 2 gap; compact text 13-DIP semibold. Height ≤ 40.
- `TaskbarContent.For(UsageReading? reading, UsageMenuBarMode mode, DateTimeOffset now)` → `TaskbarUsage?` = `null` when `UsageDisplay.MenuBar(reading, mode, now)` is null (usage off, nothing yet, or `WhenWarning` and all comfortable); else `TaskbarUsage(IReadOnlyList<TaskbarRow> Rows, (bool Weekly, int Percent, UsagePaceStatus Pace) Compact)` with one row per present window of `reading.Current(now)`: `TaskbarRow(UsageWindowKind Kind, int Percent, int LitSegments, UsagePaceStatus Pace, DateTimeOffset ResetsAt)`, `LitSegments = round(percent / 10)` clamped 0…10.
- `TaskbarGeometry.Compute(Rect screen, Rect workArea, Rect? widgetClawd)` → `TaskbarGeometry(Rect Panel, Point Start, Point Landing)`; `Start`/`Landing` are the sprite's **bottom-centre**, panel-local. Start = centre-bottom of `widgetClawd` (else `screen.Right − 200, workArea.Bottom + 34`). Landing: `x = start.x − 40`, feet `24` above `workArea.Bottom` (works for a taskbar at the bottom; a top/side taskbar (Windows 10) lands 24 above `screen.Bottom`). Panel: from `max(screen.Left, landing.x − 520)` to `min(screen.Right, start.x + 80)`, from `landing.y − 40 − 32 (bounce) − MaxBubbleHeight (160) − 8` to `screen.Bottom`. `SpriteRect` (64×40 above `Landing`). `BubbleOrigin(Size bubble)`: right edge `10` left of the sprite, bottom aligned with the sprite's bottom; when that puts the bubble's left under `4`, `10` right of the sprite instead; top never above `4`. `BubbleRowMaxWidth = 420` (rows elide with "…").
- `MotionPhases` (Windows counterpart of `MotionScript.swift`; `MotionPhase(double Duration, double[] KeyTimes, Point[] Positions, Size[] Scales, CubicBezier[] Timing)`, `CubicBezier(x1,y1,x2,y2)`, `EaseOut = (0.2,0.7,0.4,1)`, `EaseIn = (0.6,0,0.8,0.3)`): `Crouch`, `Leap`, `LeapBack`, `Bounce(at, heights, duration)`, constants `MenuScale = 0.5` (32/64), `CrouchDuration 0.15`, `LeapDuration 0.56`, `LandingBounce = (4 × 32, 1.9 s)`, `HopBounce = (3 × 26, 1.35 s)`, `ReducedHop = ([12], 0.35 s)`, `SettleDuration 0.3`. Same scales as Mac. Direction is reversed (spec §5.2): `Leap` rises from `start` to above the landing and drops onto it — positions `[start, (start.x + (landing.x − start.x) × 0.35, landing.y − 24), landing]`, keyTimes `[0, 0.55, 1]`, timing `[EaseOut, EaseIn]`; `LeapBack` hops up and drops into the taskbar — `[landing, (landing.x + (start.x − landing.x) × 0.45, landing.y − 16), start]`, keyTimes `[0, 0.4, 1]`, timing `[EaseOut, EaseIn]`; `Bounce` goes **up** (`y − h`) with Mac's key times, squash/stretch and timing.
- `Strings.Load(string resourcesDir, CultureInfo ui)` → `Strings` with `T(string key)` and `F(string key, params object[] args)` (`%@`, `%d`, `%1$@` style; `%%`); `ko` when the UI language is Korean, else `en`; a missing key falls back to `en`, then to the key itself. Parses the `.strings` format (comments, `\"`, `\n`, UTF-8).
- `UsageText`: `Duration(TimeSpan, Strings)` (`max(1 min)`, two largest of day/hour/minute, new keys `duration.dh`, `duration.hm`, `duration.m`), `Day(DateTimeOffset, CultureInfo)` (abbreviated weekday + the culture's short time, e.g. `월 오전 9:00`, `Mon 9:00 AM`), `Reset(UsageWindowKind, DateTimeOffset at, DateTimeOffset now, Strings, CultureInfo)`, `Notice(UsageNotice, DateTimeOffset now, Strings, CultureInfo)` — ports of `UsageFormat.swift`.
- `AppLabel.For(Origin)`: `wslDistro` → `WSL · <distro>`; `wtSession` → `Windows Terminal`; `termProgram == "vscode"` → `VS Code`; else `Claude Code`.
- New string keys (en / ko): `taskbar.session` `5h`/`5h`, `taskbar.weekly` `7d`/`7d`, `duration.dh` `%1$dd %2$dh`/`%1$d일 %2$d시간`, `duration.hm` `%1$dh %2$dm`/`%1$d시간 %2$d분`, `duration.m` `%dm`/`%d분`, `tray.tooltip` `%@`/`%@`, `menu.style` / `menu.style.detailed` / `menu.style.compact` (`Taskbar`/`작업표시줄`, `Detailed`/`자세히`, `Compact`/`간단히`).

- [ ] **Step 1: Failing tests** in `TaskbarTests`: `SpritePixelIsWholeAtEveryScale` (scales 1, 1.25, 1.5, 1.75, 2 → 2,3,3,4,4 for 2 DIP; 4,5,6,7,8 for 4 DIP), `DetailedWidgetFitsTaskbarHeight` (`Measure(Detailed, true, 2).Height ≤ 40`), `LayoutShrinksBeforeOverlappingApps` (free width = detailed − 1 → `Compact`; = compact − 1 → `ClawdOnly`; `Compact` preferred with room → `Compact`), `NoReadingShowsClawdOnly` (null reading, `Off` mode, comfortable + `WhenWarning` → null), `ResetWindowShowsAsZeroOnlyAfterReset` (a session window whose `ResetsAt` passed → row percent 0, weekly untouched), `LitSegments` (0→0, 4→0, 5→1, 42→4, 100→10, 130→10), `StartAndLandingSitAboveTaskbar` (1920×1080, work area bottom 1032, widget Clawd at (1500,1046,32,20) → screen landing feet at y 1008, x 1476), `BubbleFlipsRightNearLeftEdge`, `BubbleRowsAreCappedAndElided`, `LeapRisesThenDrops` (mid y < landing y < start y), `BounceGoesUp`. In `TextTests`: `StringsFallBackToEnglishThenKey`, `StringsFormatPositionalArgs`, `DurationShowsTwoLargestUnits` (en `1h 20m`, ko `1시간 20분`, 30 s → `1m`/`1분`, 2 d 4 h 5 m → `2d 4h`), `DayUsesRegionalFormat` (ko-KR, en-US), `NoticeTextMatchesMac` (one per `UsageFormat.notice` branch), `AppLabelPicksTerminal`. Run. Expected: FAIL.
- [ ] **Step 2:** Implement; add the string keys to both `.strings` files. Run. Expected: PASS.
- [ ] **Step 3: Commit** `feat(windows): taskbar geometry, widget layout, usage text and strings for the Windows app`

### Task 3: WAV sounds at build time

**Files:**
- Modify: `tools/sounds/render.mjs` (`--wav <dir>` writes `<dir>/<id>/<kind>-<n>.wav` and skips `afconvert`; without the flag it behaves exactly as now), `tools/sounds/README` section in `render.mjs`'s header comment, `.github/workflows/ci.yml` (`windows` job: `actions/setup-node` 22, `npm ci` in `tools/sounds`, `node render.mjs --wav build/win/Sounds`), `.gitignore` (`build/`)
- Create: `windows/src/Pinch.Core/Sounds/SoundFiles.cs`, `windows/tests/Pinch.Core.Tests/SoundFilesTests.cs`

**Interfaces:**
- `SoundFiles.Variants(string soundsDir, string soundId, AlertKind kind)` → `IReadOnlyList<string>` (sorted `done-*.wav` / `wait-*.wav`; an unknown id falls back to `SoundCatalog.DefaultId`; missing folder → empty).
- The app looks for sounds in `<app dir>\Sounds` (Task 4 copies `build/win/Sounds` there).

- [ ] **Step 1: Failing test** `SoundFilesTests` (temp folder with `babble/done-1.wav … wait-4.wav`: `Done` → 4 paths, unknown id → babble's, no folder → empty). Run. Expected: FAIL.
- [ ] **Step 2:** Implement `SoundFiles`; add `--wav`. Run `cd tools/sounds; npm ci; node render.mjs --wav ../../build/win/Sounds`. Expected: 10 folders × 8 WAV files (`thock … pen`), each 3 s, 48 kHz stereo; `git status` shows no change under `Resources/Sounds`.
- [ ] **Step 3:** CI step; push; `gh run watch`. Expected: green.
- [ ] **Step 4: Commit** `build(windows): render the sounds as WAV for the Windows app (same seeds as the Mac's)`

### Task 4: `Pinch.App` — the event flow, preferences, usage and health, with a self-test

**Files:**
- Create: `windows/src/Pinch.App/Pinch.App.csproj`, `App.xaml`, `App.xaml.cs`, `AppModel.cs`, `PreferencesStore.cs`, `SpoolWatcher.cs`, `PowerWatcher.cs`, `ProcessLiveness.cs`, `ClaudeSettings.cs`, `SelfTest.cs`, `windows/src/Pinch.Core/Health/HealthCheck.cs`, `windows/tests/Pinch.Core.Tests/HealthTests.cs`, `windows/tools/dev-run.ps1`
- Modify: `windows/Pinch.sln`, `.github/workflows/ci.yml` (`dotnet build windows/src/Pinch.App -c Release -o build/win/app`, copy `build/win/Sounds`, run `build/win/app/Pinch.exe --self-test`)

**Interfaces:**
- `Pinch.App.csproj`: `net10.0-windows`, `UseWPF`, `UseWindowsForms` (tray only), `OutputType=WinExe`, `AssemblyName=Pinch`, `InvariantGlobalization=false`, `ApplicationManifest` with Per-Monitor-V2 DPI awareness and Windows 10/11 `supportedOS`; `NAudio` 2.2.1; content links: `..\..\..\Resources\Skins\**` → `Skins\`, `..\..\..\Resources\*.lproj\Localizable.strings` → `<lang>.lproj\`, `..\..\..\build\win\Sounds\**` → `Sounds\` (when present).
- `HealthCheck.Evaluate(string? settingsJson, string helperPath)` → `HookHealth { Ok, NotInstalled, Disabled, Unreadable }` (port of `Health.swift`, using `HookInstaller`'s Windows "is ours" test) and `ClaudeConfig.SettingsPath(string? configDir, string home)` (port).
- `ClaudeSettings.Path(env)`: `NOTIFIER_CLAUDE_SETTINGS`, else `ClaudeConfig.SettingsPath(CLAUDE_CONFIG_DIR, %USERPROFILE%)`. Read only.
- `PreferencesStore`: `<root>\preferences.json` = `{"app": <AppPreferences JSON>, "windows": {"taskbarStyle": "detailed"|"compact"}}`; `Value`, `Windows`, `Update(Action<AppPreferences>)`, `Changed` event; atomic write (`AtomicFile`).
- `AppModel` (port of the Mac `AppModel`'s event flow, minus what Global Constraints defer): `Start()`, `Drain(bool quiet)`, `Tick()` every 1 s (prune every 30 s with `ProcessLiveness.IsAlive(pid)` — `Process.GetProcessById` + not exited; WSL sessions count as alive, `prune`'s idle timeout ends them), `Acknowledge(string sessionId)` (the Plan 2 stand-in for `activate`), `AcknowledgeAll()`, `JumpToNewest()` (= acknowledge newest), `Snooze(SnoozeMode, DateTimeOffset until)`, `EndSnooze()`, usage: read `usage.json` when its write time changes, `UsageMonitor.Observe/Tick/Commands` like `pollUsage` (no `/usage` refresh, no `.claude.json`), health every 60 s, state save like `scheduleSave`; events: `StateChanged`, `Present(IReadOnlyList<PresentationCommand>)`; `IsLookingAt` always false and `sharing` always false in this plan; `ScreensAsleep` from `PowerWatcher` (`RegisterPowerSettingNotification(GUID_CONSOLE_DISPLAY_STATE)`).
- Dev aid: `NOTIFIER_OPEN=test-alert` injects a test alert after start (Mac `injectTestAlert`, session id `__test__`).
- `SelfTest.Run()` → exit code: loads skin, strings (en and ko), sound variants (≥ 1 per id when `Sounds` exists), creates and closes the widget, tray and overlay windows hidden, drains an empty spool in a temp `NOTIFIER_ROOT`; 0 when all pass, prints what failed otherwise.
- `dev-run.ps1 [-Style detailed|compact] [-Build]`: builds the hook and the app, makes `%TEMP%\pinch-dev\{root,claude-settings.json}`, copies `notifier-hook.exe` into `root\bin`, writes the hooks (Windows exec form) and a status line `"<root>/bin/notifier-hook.exe" statusline` (forward slashes) into the temp settings via a small `Pinch.App --write-dev-settings <path> <helper>` switch that calls `HookInstaller`/`StatusLineInstaller`, starts `Pinch.exe` with `NOTIFIER_ROOT` and `NOTIFIER_CLAUDE_SETTINGS`, and prints `claude --settings "<temp settings>"` for the user. Windows PowerShell 5.1 and 7 both parse it (`windows/tools/check-ps-syntax.ps1` in CI).

- [ ] **Step 1: Failing test** `HealthTests` (ours installed → Ok; `"disableAllHooks": true` → Disabled; broken JSON → Unreadable; null → NotInstalled; foreign hooks only → NotInstalled; `SettingsPath` with `~`, trailing slashes, empty). Run. Expected: FAIL.
- [ ] **Step 2:** Implement `HealthCheck`, `ClaudeConfig`. Run. Expected: PASS.
- [ ] **Step 3:** Create `Pinch.App` with `AppModel`, stores, watchers and `SelfTest` (no visible UI yet: `SelfTest` only checks what exists). Run `dotnet build windows/src/Pinch.App -c Release -o build/win/app` then `build/win/app/Pinch.exe --self-test; $LASTEXITCODE`. Expected: `0`.
- [ ] **Step 4:** `dev-run.ps1`; run it; in the printed `claude --settings` session send one prompt. Expected: `%TEMP%\pinch-dev\root\state.json` lists the session with its folder name; `usage.json` appears after the reply.
- [ ] **Step 5:** CI steps; push; `gh run watch`. Expected: green.
- [ ] **Step 6: Commit** `feat(windows): Pinch.App runs the Mac event flow (spool, sessions, attention, usage notices, health) with a self-test and a dev launcher`

### Task 5: Taskbar widget and tray icon

**Files:**
- Create: `windows/src/Pinch.App/Taskbar/TaskbarHost.cs`, `…/Taskbar/TaskbarLocator.cs`, `…/Taskbar/WidgetView.xaml(.cs)`, `…/Taskbar/ClawdSprite.cs`, `…/Taskbar/TrayIcon.cs`, `…/Taskbar/TaskbarTheme.cs`, `…/Native/User32.cs`, `…/Native/Shell32.cs`

**Interfaces:**
- `TaskbarLocator.Find()` → `TaskbarInfo(IntPtr Taskbar, Rect Bounds, Rect NotifyArea, double FreeLeftOfTray, Edge Edge, bool AutoHide, double DpiScale)?`: `Shell_TrayWnd` bounds; the notification area from `TrayNotifyWnd` when it has a size, else UI Automation (leftmost of the system-tray buttons / chevron inside `Shell_TrayWnd`), else `Bounds.Right − 320`; the app-button span from UI Automation (`MSTaskListWClass` or the Windows 11 task list buttons) to compute free width; `SHAppBarMessage(ABM_GETSTATE)` for auto-hide, `ABM_GETTASKBARPOS` for the edge.
- `TaskbarHost`: puts `WidgetView` in an `HwndSource` that is a `WS_CHILD` of `Shell_TrayWnd` with per-pixel transparency, right-aligned just left of the notification area and vertically centred; when `SetParent` fails or the window doesn't render, falls back to a top-level `WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_TOPMOST` window at the same spot, hidden while a full-screen window covers the primary monitor and while an auto-hidden taskbar is hidden. Re-attaches on the `TaskbarCreated` registered message and re-checks position every tick (taskbar moved, resolution, DPI). Exposes `ClawdScreenRect` (for `TaskbarGeometry.Compute`), `Hidden` (Clawd out), `MenuRequested`, `Mode` (`Attached`/`Floating`, logged).
- `WidgetView`: Clawd (body frames, `SpritePixel.Physical(2, dpi)` physical px per art pixel, nearest neighbour), the badge (red 12-DIP circle, `9+`) or the worried pixel `!` (Mac `StatusItemController.compose`), the shake on newly broken hooks (Mac values, skipped when animations are off), then usage per `TaskbarContent` and `WidgetLayout.Choose`: detailed rows `5h ▮▮▮▮▯… 42% · 1h 20m` / `7d … 11% · 월 오전 9:00`, or compact `42%` / `주 85%` (`usage.menuBar.*`). Colours: text white 92%/labels 60%/reset 55% on a dark taskbar, black equivalents on a light one (`TaskbarTheme` reads `SystemUsesLightTheme`, re-read on `WM_SETTINGCHANGE "ImmersiveColorSet"`); pace colours dark/light: comfortable `#30D158`/`#248A3D`, near `#FFD60A`/`#CC9400`, over `#FF453A`/`#D70015`; unlit segments 18% of the text colour; hover background 7%. While Clawd is out the sprite slot stays empty and the width stays. Tooltip: session and weekly percent with reset times (`UsageText`). Sprite state as Mac `StatusItemController.sprite`: worried > sleep (jump-snoozed) > typing (`ClawdMotions.typing`) > `ClawdMotions.menuIdle`; a `FrameSequencer` driven by a `DispatcherTimer` per wait; nothing plays while hidden or while the screens are off.
- `TrayIcon` (`NotifyIcon`): icon drawn from the skin's `idle` frame at 16 and 32 px (worried frame when hooks are broken), tooltip `tray.tooltip`, left or right click opens the same menu as the widget.

- [ ] **Step 1:** Implement locator, host, view, tray. Build; run `Pinch.exe --self-test`. Expected: `0`.
- [ ] **Step 2:** `dev-run.ps1`; `NOTIFIER_OPEN=test-alert` not set. Check on this PC: the widget sits left of `︿` with Clawd blinking and glancing; in the `claude --settings` session a prompt makes Clawd type; after the reply the two usage rows appear in pace colours. Log line says `Attached` (or `Floating` with the reason). Restart Explorer (`Stop-Process -Name explorer`; it restarts by itself): widget and tray icon return.
- [ ] **Step 3:** `dev-run.ps1 -Style compact`. Expected: one number beside Clawd.
- [ ] **Step 4: Commit** `feat(windows): Clawd and the usage live in the taskbar (attached as a child of the taskbar, floating fallback) with a tray icon`

### Task 6: The menu

**Files:**
- Create: `windows/src/Pinch.App/Menu/MenuBuilder.cs`, `…/Menu/SessionRow.xaml(.cs)`
- Modify: `windows/src/Pinch.App/Taskbar/TaskbarHost.cs`, `TrayIcon.cs` (open it)

**Interfaces:**
- `MenuBuilder.Build(AppModel model, DateTimeOffset now)` → WPF `ContextMenu`, opened above the widget (`Placement=Top`) or at the tray icon, closed by Esc or a click elsewhere, keyboard-navigable. Order (Mac `MenuBuilder.populate`, minus later plans): health line (`health.lastEvent` / `health.noEventYet`, or `⚠️ health.*`), `menu.jumpNewest` when there are pending alerts, `menu.dismissAll` when more than one, separator, session rows or `menu.empty`, separator, snooze submenu (Mac items and durations; `menu.snooze.active` shows the end time in the regional short-time format), `menu.style` submenu with the two styles checked by `PreferencesStore.Windows.TaskbarStyle`, `menu.quit`.
- `SessionRow`: `symbol  name` left, `state · elapsed · AppLabel.For(origin)` right in secondary colour (Mac `MenuBuilder.row`, `symbol`, `stateLabel`, `elapsed`); click → `AppModel.Acknowledge(id)`.

- [ ] **Step 1:** Implement. Build; self-test. Expected: `0`.
- [ ] **Step 2:** `dev-run.ps1`; with two `claude --settings` sessions, one working and one done: click the widget. Expected: menu above the taskbar, done row first, right-hand meta reads `끝남 · 방금 · Windows Terminal` (or the English equivalent on an English UI); snooze → "소리 + 뛰어내리기 끄기 · 30분" makes Clawd sleep; switching to 간단히 changes the widget at once.
- [ ] **Step 3: Commit** `feat(windows): the menu (health, sessions, snooze, taskbar style, quit) from the widget and the tray`

### Task 7: The overlay — pop up, bounce, bubble, moods, sound

**Files:**
- Create: `windows/src/Pinch.App/Overlay/OverlayWindow.xaml(.cs)`, `…/Overlay/OverlayController.cs`, `…/Overlay/BubbleView.xaml(.cs)`, `…/Overlay/PhaseAnimator.cs`, `…/Overlay/SoundPlayer.cs`

**Interfaces:**
- `OverlayController : IPresenter` (`void Perform(IReadOnlyList<PresentationCommand>)`, `SetRestingMood(RestingMood)`, `SetScreensAsleep(bool)`, `Selected` event with a session id): a port of the Mac `OverlayController` — the same command queue, notice timers (hops at 3 and 6 s, leave at 10 s), `jumpOut`/`land`/`update`/`hop`/`returnToMenuBar`/`leapBack`, bow and dance (tilt 14° over 1.1 s; wiggle ±6° per 0.33 s step), hover settle, gaze and wave, `dressed` (hat via `ClawdMood.HatAt` with the local zone), the dozing "startled" first bounce, finishing a bow or dance when a new alert arrives — with `TaskbarGeometry` and `MotionPhases` in place of `OverlayGeometry` and `MotionScript`, and `TaskbarHost.Hidden` in place of `setStatusItemHidden`.
- `OverlayWindow`: borderless, transparent, `Topmost`, `ShowActivated=false`, `WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW`, plus `WS_EX_TRANSPARENT` (click-through) except while the cursor is over the sprite hit rect (sprite ± 6 wide, + bounce height tall) or the bubble; while out, the cursor is polled every 50 ms (nothing runs while Clawd is in the taskbar). Placed on the monitor under the cursor (`TaskbarGeometry` with that monitor's taskbar, else its bottom edge).
- `PhaseAnimator.Run(MotionPhase, Action completion)`: WPF `Storyboard` of `TranslateTransform` and `ScaleTransform` key frames (`SplineDoubleKeyFrame` with the phase's cubic Béziers), scale origin at the sprite's bottom centre; `Settle()` eases from the current animated values to rest over 0.3 s and fires the running phase's completion.
- Reduced motion = `SystemParameters.ClientAreaAnimation == false`: fade in/out 0.25 s instead of leaps, `ReducedHop`, no tilt or wiggle (Mac rules).
- `BubbleView`: white, corner radius 11, padding 7/11, row spacing 3, drop shadow (black 28%, blur 9, 4 down); rows from `BubbleText.Parts(bubble.done|bubble.waiting)` with the name in bold monospace (Cascadia Mono, else Consolas), `✓` `#16A34A`, `?` `#D97706`, notice `!` `#E5484D` / `✓` green, `bubble.more` in grey 45%; rows ≤ `BubbleRowMaxWidth` with ellipsis; clicking a row selects it, clicking the notice dismisses it.
- `SoundPlayer.Play(AlertKind, string soundId, double volume)`: a random variant from `SoundFiles.Variants`; every variant of the chosen sound decoded into memory when the sound id is set (and at start), played through one shared NAudio `WaveOutEvent` + `MixingSampleProvider` so the first alert has no load delay; volume 0…1.

- [ ] **Step 1:** Implement. Build; self-test. Expected: `0`.
- [ ] **Step 2:** `dev-run.ps1` with `NOTIFIER_OPEN=test-alert`. Expected on this PC: Clawd crouches in the taskbar, rises and drops onto a spot just above it, bounces four times cheering with the babble sound, the bubble shows `✓ Pinch test 끝났어요!` left of Clawd; the pointer over Clawd stops it and it waves toward the pointer; a click elsewhere on the screen reaches the window underneath; clicking Clawd bows and it drops back into the taskbar, whose sprite slot fills again.
- [ ] **Step 3:** In a `claude --settings` session, ask for a file to be created (`--permission-mode default`). Expected: `?` row with the foot-tapping Clawd and the waiting sound after the grace time; approving in the terminal sends Clawd back.
- [ ] **Step 4: Commit** `feat(windows): Clawd pops up out of the taskbar with the bubble, moods and sounds`

### Task 8: User check on this PC, branch review

- [ ] **Step 1:** Push; `gh run watch`. Expected: both CI jobs green.
- [ ] **Step 2:** Start `dev-run.ps1` and give the user the check list in Korean: the widget at 100% and at 125% display scale (Settings → Display), dark and light taskbar, taskbar icons left-aligned, Explorer restart, a full-screen video (widget hides, alert still pops), two monitors if available, screen off and on during an alert, "애니메이션 효과" off. Record what the user reports in the plan's checkboxes; fix before moving on.
- [ ] **Step 3:** One fresh reviewer (most capable model) reviews the whole branch against this plan and the spec; fix what holds up; push; CI green.
- [ ] **Step 4:** Ask the user whether to fast-forward `master`.
