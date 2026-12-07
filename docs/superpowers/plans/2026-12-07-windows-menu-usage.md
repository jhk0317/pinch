# Pinch for Windows — Plan 3: the Mac's menu and usage (bars, pace, refresh, status line)

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Clicking the widget or the tray icon opens a menu that looks and works like the Mac's, with usage on top: a bar per window in the pace colour with the pace marker, the percentage, the reset time, "N분 전 기준" with a refresh button, and the claude.ai link. Usage arrives the Mac's three ways: Pinch's status line (installed after the user agrees, chaining any status line they had), Claude Code's `.claude.json` (`/usage`), and Pinch running `claude -p /usage` on its own.

**Architecture:** Reordered after the user asked for Mac parity (2026-12-07): the old "Plan 4" (usage UI) comes before onboarding/settings, which becomes Plan 4; release becomes Plan 5. The menu becomes a Pinch-drawn popup window (`MenuWindow`) instead of the native menu (Plan 2's stop-gap): a WPF `ContextMenu` closed itself ~20 ms after a click on the taskbar (it lost the mouse capture), so the popup is a plain top-level window that closes on what the user does (Esc, a pick, a click outside Pinch, another app in front), never on capture. Rules stay in `Pinch.Core` with tests; the WPF layer renders them.

**Tech Stack:** C# / .NET 10, WPF, Win32 (`GetLastInputInfo`, `WTSRegisterSessionNotification`), xUnit.

**Spec:** `docs/superpowers/specs/2026-12-04-windows-port-design.md` §5.1 (menu contents), §5.7 (usage), §8.1 item 3 (status line form). Behaviour follows the Mac spec `docs/superpowers/specs/2026-11-29-menubar-clawd-design.md` §5.5 and §5.11 (read §5.11 in full) and the Mac app: `Sources/NotifierApp/UsageMenuView.swift`, `MenuBuilder.swift`, `AppModel.swift` (`pollUsage`, `readClaudeState`, `refreshUsage`, `finishUsageRefresh`, `turnOnUsage`, `turnOffUsage`, `offerUsage`, `openUsagePage`), `StatusLineSetup.swift`.

## Global Constraints

- Plan 1 and Plan 2 Global Constraints hold (data folder, `NOTIFIER_ROOT`, never read Claude credentials, Mac stays green, no Swift toolchain here: CI proves Swift).
- From `.claude.json` read only `cachedUsageUtilization` (`UsageReading.ParseClaudeState` already does); never print or log anything else from it.
- The real `%USERPROFILE%\.claude\settings.json` is changed only after the user agrees in Pinch's own dialog ("Claude 사용량도 볼까요?"), with the §6.4 backup (`SettingsFile.Write` already makes `settings.json.bak-<yyyyMMdd-HHmmss>`). Development runs use `NOTIFIER_CLAUDE_SETTINGS`.
- Windows status line command (spec §8.1 item 3): `~/<helper path relative to %USERPROFILE%, forward slashes> statusline [<base64 of the previous statusLine object>]` when the helper is under the user folder; otherwise the helper path in forward slashes inside double quotes. Runs in Git Bash and PowerShell without quoting the user name.
- `/usage` runs exactly as `UsageCommand` says (arguments, environment, 30 s timeout, `Outcome`), started in Pinch's data folder, at most one at a time, never while the screen is locked or the user has been idle ≥ 300 s (`UsageRefreshPolicy`). Interval preference `UsageRefreshInterval` (60 default, 300, 600, 0 = off).
- Menu text and order follow the Mac `MenuBuilder.populate` (minus updates/uninstall/settings until Plan 4/5): usage section (or "사용량 보기 켜기…" / waiting note), health line, go to newest, dismiss all, sessions, sharing note (Plan 4), snooze ▸, taskbar style ▸ (until Settings exists), quit.
- Pace colours as Plan 2 (`TaskbarTheme.Pace`); the menu follows the Windows *app* theme (`AppsUseLightTheme`), the widget the taskbar theme.

## Review Focus

1. The menu must stay open after a real click on the widget and close on Esc, on a pick, on a click anywhere outside Pinch, and when another app comes to the front. → Task 4 `MenuClosePolicy` tests; user check.
2. A user who already has a status line (any shell command, with quotes, `$`, Korean text): turning usage on keeps it running with the same input and output; turning it off puts it back byte-for-byte. → Task 1 `WindowsStatusLineRoundTripsTheirLine`.
3. User folder with a space or Korean letters, or the helper outside the user folder (dev copy in `%TEMP%` is inside; a custom `NOTIFIER_ROOT` may not be): the installed command still runs in Git Bash and PowerShell. → Task 1 `WindowsCommandUsesTildeOrQuotes`.
4. `/usage` that hangs, prints an error, or isn't installed: the menu shows the orange problem note with its reason, auto refresh backs off (or stops for "unrecognized"), and the app never blocks. → Task 3 `RefreshOutcomeShowsProblem` + runner timeout already tested in Core.
5. Usage numbers that change while the menu is open (a refresh finishing): the open menu updates in place without changing height. → Task 4 (`UsageSection` binds to `UsageMenuState`); user check.

---

### Task 1: The Windows status line command and the helper's settings

**Files:**
- Create: `windows/src/Pinch.Core/Install/WindowsStatusLineCommand.cs`, `windows/src/Pinch.Core/Usage/StatusLineConfigs.cs`, `windows/tests/Pinch.Core.Tests/WindowsStatusLineTests.cs`
- Modify: `testdata/vectors/install.json` (Windows-only status line cases, `"platform": "windows"`, hand-written), `windows/tests/Pinch.Core.Tests/Vectors/InstallVectorTests.cs` (`installStatusLine`/`uninstallStatusLine`/`previousStatusLine` take the form from `platform`)

**Interfaces:**
- `WindowsStatusLineCommand(string userProfile) : IStatusLineCommand`. `Build(helperPath, previous)` → `~/AppData/Local/Pinch/bin/notifier-hook.exe statusline` (+ `" " + base64(UTF-8 previous)` when previous is not null); helper outside `userProfile` → `"C:/…/notifier-hook.exe" statusline …`. `Marker(helperPath)` → the command's program part (the `~/…` form or the quoted form). `IsOurs(command, marker)` → command starts with `marker + " statusline"`. `IsPinch(command)` → contains `notifier-hook.exe statusline` or `notifier-hook.exe" statusline`. `Carried(command)` → the token after `" statusline "` through `StatusLineInstaller.CarriedText`.
- `StatusLineConfigs.For(AppPreferences prefs, Strings strings)` → `StatusLineConfig` (port of `StatusLineSetup.config`: `ShowInTerminal = UsageInTerminal`, `AppendToPrevious = UsageUnderOwnLine`, labels `usage.session`/`usage.weekly`, `SessionWarnAt`/`WeeklyWarnAt` = min of thresholds or null). `StatusLineConfigs.Save(StatusLineConfig, string path)` writes only when different (atomic).

- [ ] **Step 1: Failing tests** in `WindowsStatusLineTests`: `WindowsCommandUsesTildeOrQuotes` (profile `C:\Users\홍 길동`, helper `C:\Users\홍 길동\AppData\Local\Pinch\bin\notifier-hook.exe` → `~/AppData/Local/Pinch/bin/notifier-hook.exe statusline`; helper `D:\Pinch\bin\notifier-hook.exe` → `"D:/Pinch/bin/notifier-hook.exe" statusline`), `WindowsStatusLineRoundTripsTheirLine` (settings with `"statusLine": {"type":"command","command":"bash -c 'echo \"$HOME 한글\"'","padding":2}` → install → `Previous` returns that object text, `PreviousCommand(argument)` returns the command → uninstall gives back the original settings text exactly), `ReinstallKeepsTheOriginalCarried`, `SomeoneElsesLineIsLeftAlone` (uninstall with a foreign status line → unchanged), `ConfigFollowsPreferences` (thresholds `[90, 80]` → `SessionWarnAt` 80; empty → null; Korean labels). Add the same install/uninstall pairs as Windows vectors. Run `dotnet test windows/Pinch.sln -c Release`. Expected: FAIL (type missing).
- [ ] **Step 2:** Implement. Run. Expected: PASS.
- [ ] **Step 3:** `Pinch.App --write-dev-settings` installs the status line with `WindowsStatusLineCommand` (replacing Plan 2's hand-written line). Run `windows/tools/dev-run.ps1 -Fresh`; check the dev settings' `statusLine.command` starts with `~/AppData/Local/Temp/pinch-dev/root/bin/notifier-hook.exe statusline`; pipe a status line JSON into that exact command through `bash -c` and through `powershell -NoProfile -Command`. Expected: both print `Session …` and `usage.json` appears.
- [ ] **Step 4: Commit** `feat(windows): Pinch's status line command for Windows (~ path, carries the user's line), and the helper's settings`

### Task 2: Usage text for the menu

**Files:**
- Create: `windows/src/Pinch.Core/Usage/UsageMenuRows.cs`, `windows/tests/Pinch.Core.Tests/UsageMenuRowsTests.cs`
- Modify: `windows/src/Pinch.Core/Text/UsageText.cs` (`Ago`), `Resources/{en,ko}.lproj/Localizable.strings` (`ago.minutes`, `ago.hours`, `ago.days`: en `%d min ago`/`%d hr ago`/`%d days ago`, ko `%d분 전`/`%d시간 전`/`%d일 전`)

**Interfaces:**
- `UsageMenuRow(UsageWindowKind Kind, string Label, double Fill /*0…1*/, double? PaceMarker /*0…1*/, UsagePaceStatus? Pace, string Percent /*"42%" or "—"*/, string Reset /*"1시간 20분 뒤", "월 오전 9:00", "초기화됨" or ""*/, string? PaceHelp /*"지금 페이스 40% · 2시간 지남"*/)` and `UsageMenuRows.For(UsageReading reading, DateTimeOffset now, Strings s, CultureInfo c)` → two rows (session, weekly) — the Mac `UsageMenuView.row` and `resetText` rules: a window past its reset shows `—`, no fill, no marker, `usage.wasReset`; a missing window shows `—` and an empty reset.
- `UsageText.Ago(DateTimeOffset observed, DateTimeOffset now, Strings s)` → `elapsed.now` under a minute, else the largest whole unit (`ago.*`).
- `UsageMenuRows.Footer(UsageReading reading, DateTimeOffset now, Strings s)` → `usage.from` with `Ago` ("3분 전 기준").

- [ ] **Step 1: Failing tests:** `RowsFollowTheMac` (42% session reset in 80 min with 2 h elapsed → fill 0.42, marker 0.4, pace Near or Comfortable per `UsagePace.Of`, reset `1시간 20분 뒤`, help `지금 페이스 40% · 2시간 지남`), `ResetWindowShowsDash` (`—`, `초기화됨`, no marker), `MissingWindowIsBlank`, `FillCapsAtOne` (130% → 1.0, text `130%`), `AgoUnits` (30 s → `방금`, 3 min → `3분 전`, 2 h → `2시간 전`, 3 days → `3일 전`). Run. Expected: FAIL.
- [ ] **Step 2:** Implement; add string keys. Run. Expected: PASS.
- [ ] **Step 3: Commit** `feat(windows): the menu's usage rows (bar, pace marker, reset, "N분 전 기준") as Core rules`

### Task 3: The usage pipeline in the app

**Files:**
- Create: `windows/src/Pinch.App/Usage/UsageMenuState.cs`, `windows/src/Pinch.App/Usage/UserActivity.cs`, `windows/src/Pinch.App/Usage/StatusLineSetup.cs`, `windows/src/Pinch.App/Usage/UsageOffer.cs`
- Modify: `windows/src/Pinch.App/AppModel.cs`, `windows/src/Pinch.App/Watchers.cs` (`PowerWatcher` also reports lock/unlock), `windows/src/Pinch.App/DevSettings.cs`

**Interfaces:**
- `UsageMenuState` (on the UI thread, `INotifyPropertyChanged`): `UsageReading? Reading`, `bool Refreshing`, `UsageRefreshProblem? Problem` (`Failed`, `NotFound`, `Stopped`), `bool Installed`.
- `UserActivity.IdleSeconds()` via `GetLastInputInfo`; `PowerWatcher.LockedChanged(bool)` via `WTSRegisterSessionNotification` (`WM_WTSSESSION_CHANGE`, `WTS_SESSION_LOCK`/`UNLOCK`).
- `StatusLineSetup(AppPaths paths, string settingsPath, string userProfile)`: `IsInstalled`, `Install(AppPreferences, Strings)` (writes `statusline.json` first, then `StatusLineInstaller.Install` with `WindowsStatusLineCommand` through `SettingsFile`), `Uninstall()` (also deletes `usage.json` and `statusline.json`), `Update(AppPreferences, Strings)`.
- `AppModel` additions (port of the Mac's usage parts): `UsageMenuState UsageMenu`; `bool UsageInstalled` (checked with health); `PollUsage` merges `usage.json` (status line) and `.claude.json` (`ClaudeConfig.StatePath(ClaudeSettingsPath, home, File.Exists)`, checked every 2 s when its write time changes) with `UsageReading.Newest`; clears a failure note when newer numbers arrive (not `Stopped`); calls `RefreshUsage()` when `UsageRefreshPolicy.IsDue(now, Usage?.ObservedAt, NormalizedInterval(prefs.UsageRefreshInterval), idle, locked)`. `RefreshUsage()`: `Begin`, find `claude` (`ClaudeLocator.Find`, remembered while the file exists), run `UsageCommandRunner.RunAsync` off the UI thread in `Paths.Root` with `UsageCommand.EnvironmentFor` (a `.cmd` gets the settings JSON through a temp file in `Paths.Root`), read the state file (once more after 300 ms if unreadable), `Outcome`, back on the UI thread `Finish` and problem (`Unrecognized` → `Stopped`; `Failed` → `NotFound` when no `claude`, else `Failed`), then poll. `TurnOnUsage()`/`TurnOffUsage()` → error text or null. `OfferUsage()` shows `UsageOffer` (a small Pinch window: `usage.offer.title`, `usage.offer.body` with the settings path, buttons `usage.offer.turnOn` / `usage.offer.notNow`; "나중에" sets `UsageOfferDismissed`). `OpenUsagePage()` opens `https://claude.ai/settings/usage` with the default browser.
- Plan 2's "usage on when usage.json exists" ruling ends: usage shows only while installed (Mac).

- [ ] **Step 1: Failing Core test** for the one rule this task adds outside existing Core: `enum UsageRefreshProblem { Failed, NotFound, Stopped }` and `UsageRefreshProblems.From(UsageRefreshOutcome outcome, bool claudeFound)` → `null`/`Failed`/`NotFound`/`Stopped` (`RefreshOutcomeShowsProblem`), in `windows/src/Pinch.Core/Usage/UsageRefresh.cs`. Run. Expected: FAIL.
- [ ] **Step 2:** Implement it and the app pieces. Build; `Pinch.exe --self-test` (add: `StatusLineSetup` round-trips a temp settings file). Expected: `0`.
- [ ] **Step 3:** `dev-run.ps1 -Fresh`, then in the printed `claude --settings` session one prompt. Expected: `usage.json` written, the widget shows both rows. Then with no session: after 60 s idle-free the log shows one `/usage` run and the menu (Task 4) shows "방금 기준". With `claude` renamed away (dev only: `NOTIFIER_CLAUDE=none` env forcing "not found") the problem is `NotFound`.
- [ ] **Step 4: Commit** `feat(windows): usage from the status line, /usage and Claude Code's state file, refreshed on its own like the Mac`

### Task 4: The menu window

**Files:**
- Create: `windows/src/Pinch.App/Menu/MenuWindow.cs`, `windows/src/Pinch.App/Menu/MenuTheme.cs`, `windows/src/Pinch.App/Menu/UsageSection.cs`, `windows/src/Pinch.Core/Menu/MenuClosePolicy.cs`, `windows/tests/Pinch.Core.Tests/MenuClosePolicyTests.cs`
- Modify: `windows/src/Pinch.App/Menu/MenuBuilder.cs` (entries gain the usage section and the Mac items), `windows/src/Pinch.App/Menu/MenuHost.cs` (shows `MenuWindow`; native menu removed), `windows/src/Pinch.App/Shell.cs`

**Interfaces:**
- `MenuEntry` gains `UIElement? Custom` (the usage section) and `string? Shortcut`; `MenuBuilder.Build(AppModel, now)` order per Global Constraints: usage section when installed and a reading exists (`UsageSection`), else when installed the waiting note + problem note + `menu.usageRefresh` (or `usage.refreshing`), else unless dismissed `menu.usageTurnOn` → `OfferUsage`; then `menu.usageDetails` → `OpenUsagePage` when installed; separator; the Plan 2 items.
- `MenuClosePolicy.ShouldClose(TimeSpan sinceOpen, bool buttonDownOutsidePinch, bool otherAppInFront, bool escape)` → bool; ignores "other app in front" for the first 400 ms (the taskbar's focus handoff after the click).
- `MenuWindow : Window` — borderless, `Topmost`, `ShowInTaskbar=false`, tool window, rounded 8, Windows 11 menu look (Segoe UI 12, row height 28, padding 4, hover/selection fill, separators 1 px, submenu chevron `›`, check `✓`, greyed notes, a drop shadow), width 400 like the Mac. Opens above the widget's top-left (or at the pointer for the tray), kept on screen. Keyboard: ↑/↓ select, Enter/Space activate, → / ← open/close a submenu, Esc closes. A submenu is a child `MenuWindow` beside its row, opened on hover (300 ms) or →. Closes all on a pick. Closing per `MenuClosePolicy`, polled every 50 ms (`GetAsyncKeyState` for buttons, `WindowFromPoint` + `GetWindowThreadProcessId` for "outside Pinch", `GetForegroundWindow` owner for "other app").
- `UsageSection(UsageMenuState state, AppModel model)` — the Mac `UsageMenuView`: two rows (label 62, bar flexible: track 6 high radius 3 `ink 13%`, fill pace colour, marker 2×12 `ink 70%` with a tooltip `PaceHelp`, percent 13 semibold in pace text colour right-aligned 42, reset 11.5 secondary right-aligned 86), then one 16-high line: `UsageMenuRows.Footer`, the orange problem note with its `.help` tooltip, and on the right `usage.refresh` button with ⟳ (tooltip `usage.refreshHelp`) or `usage.refreshing`; refreshes its text every 15 s while open and when `UsageMenuState` changes; height constant.

- [ ] **Step 1: Failing tests** `MenuClosePolicyTests`: Esc → close; button down outside → close; other app in front at 200 ms → stay, at 500 ms → close; nothing → stay. Run. Expected: FAIL.
- [ ] **Step 2:** Implement policy, window, theme, usage section, builder and host changes. Build; self-test. Expected: `0`.
- [ ] **Step 3:** `dev-run.ps1` with a status line reading present and `PINCH_SNAPSHOT`: the menu snapshot shows the usage rows with bars, marker, percent, reset, "N분 전 기준" and the refresh button above the rest of the menu, at 400 wide. Compare side by side with the Mac menu layout (spec §5.11 "메뉴").
- [ ] **Step 4: Commit** `feat(windows): the Mac's menu — a Pinch-drawn popup with usage bars, pace marker, refresh and the claude.ai link`

### Task 5: User check, branch review

- [ ] **Step 1:** Push; CI green.
- [ ] **Step 2:** User checks on this PC (Korean list): the menu opens and stays open from the widget (left/right click) and the tray; Esc, a click elsewhere, Alt+Tab close it; keyboard navigation and submenus; usage rows match the widget; refresh button shows "새로고침 중…" then new numbers; "사용량 보기 켜기…" on the real settings asks first, makes a backup, and the user's next `claude` shows usage in the terminal and the widget.
- [ ] **Step 3:** Whole-branch review (fresh reviewer, most capable model); fix; CI green.
- [ ] **Step 4:** Ask whether to fast-forward `master`.
