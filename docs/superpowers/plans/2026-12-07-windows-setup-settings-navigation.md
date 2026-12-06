# Pinch for Windows — Plan 4: first run, settings, navigation, quiet rules, uninstall

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Everything else the Mac 0.4.4 app does, made for Windows: Pinch installs its helper and hooks after the user agrees in a first-run window (Windows and each WSL distro), has the Mac's five-tab Settings window, takes you to the session's window when you click it (Windows Terminal, VS Code, WSL, console), keeps quiet when you are already looking at the session or the screen is mirrored/presenting, has the global shortcut, refuses a second copy, starts at login, and uninstalls cleanly.

**Architecture:** Rules that can be decided without a screen go into `Pinch.Core` with tests (navigation targets, Windows Terminal tab matching, "looking at", shortcut mapping, uninstall plan, WSL hook entries, login item value, instance lock); the app layer uses Win32/UI Automation and WPF windows built in code like Plan 2/3. Exact Mac behaviour, string keys, defaults and order are in the inventory, which every task reads.

**Tech Stack:** C# / .NET 10, WPF, Win32 (`RegisterHotKey`, `QueryDisplayConfig`, `SHQueryUserNotificationState`, `EnumWindows`, `SetForegroundWindow`/`AllowSetForegroundWindow`), UI Automation, registry (`HKCU\...\Run`, `HKCU\Environment`), `wsl.exe`, xUnit.

**Spec:** `docs/superpowers/specs/2026-12-04-windows-port-design.md` §5.3, §5.4, §5.6, §6.3, §6.4, §8.1; Mac spec `docs/superpowers/specs/2026-11-29-menubar-clawd-design.md` §5.4, §5.5.1, §5.7; **inventory (authoritative detail for every task): `docs/superpowers/plans/2026-12-07-windows-mac-parity-inventory.md`**.

## Global Constraints

- Plans 1–3 Global Constraints hold. Mac 0.4.4 behaviour is the reference; strings come from `Resources/{en,ko}.lproj/Localizable.strings` (Windows-only keys added to both); captions removed in 0.4.4 are not ported.
- The real `%USERPROFILE%\.claude\settings.json` (and WSL distros' files) change only from the first-run "Install" button or Settings' Install/Remove/usage toggle, always with the `SettingsFile` backup, add-only, keeping key order and line endings, UTF-8 without BOM. Development and QA use `NOTIFIER_CLAUDE_SETTINGS` and `NOTIFIER_ROOT`; no task writes the developer's real files.
- Settings file precedence: `NOTIFIER_CLAUDE_SETTINGS` > preference `claudeSettingsPath` > `CLAUDE_CONFIG_DIR` (process env, else `HKCU\Environment`) + `\settings.json` > `%USERPROFILE%\.claude\settings.json`.
- Navigation and focus changes happen only on a click on Pinch or the shortcut (Windows' foreground rule); "quiet because looking" only when certain (spec §5.3 table); otherwise alert.
- Shortcuts (Windows labels, same `hotKey` key): `ControlOptionSpace` → Ctrl+Alt+Space, `ControlOptionJ` → Ctrl+Alt+J (default), `CommandShiftJ` → Ctrl+Shift+J, `Off`.
- Screen-share quiet = Duplicate display (QueryDisplayConfig topology clone) or presentation mode (`QUNS_PRESENTATION_MODE`); not `QUNS_BUSY`, not Do Not Disturb.
- About / metadata sentence: "© 2026 Jinho Kim. MIT License. Not affiliated with Anthropic." (never "Unofficial").
- Windows are Pinch-owned WPF windows: come to the front when opened from the menu, Esc and the close box close them, Ctrl+C/V/X/A/Z work in text fields (Mac 0.4.2 fix).

## Review Focus

1. A user with a custom `CLAUDE_CONFIG_DIR` set only in the user environment (not in Pinch's process): first run must find and use it. → Task 2 `SettingsPathPrefersUserEnvironment`.
2. Two Windows Terminal windows, several tabs titled "Windows PowerShell" and two Claude Code tabs: clicking a session raises a WT window and selects a tab only on a single title match; quiet only when certain. → Task 1 `TabMatchSelectsOnlyOnSingleMatch`, `LookingAtOnlyWhenCertain`.
3. WSL with Windows interop turned off, or `claude` missing in a distro: the distro is listed as not installable with the reason; nothing is written. → Task 6 test `InteropOffSkipsDistro`.
4. Uninstall when one settings file is broken JSON: stop before removing anything else and say which file (Mac rule). → Task 1 `UninstallStopsOnHookFailure`.
5. A second `Pinch.exe` started (double-click twice, login item + manual): it shows "already running" and exits without touching the spool. → Task 2 `SecondLockFails`.

---

### Task 1: Core rules — navigation, tab match, looking-at, shortcuts, uninstall plan, login item, WSL entries

**Files:** Create under `windows/src/Pinch.Core/`: `Navigation/NavigationTarget.cs`, `Navigation/TerminalTabs.cs`, `Navigation/FocusRules.cs`, `Attention/HotKeys.cs`, `Install/UninstallPlan.cs`, `Install/WslHookCommand.cs`, `Support/LoginItemValue.cs`, `Support/InstanceLock.cs`; tests `windows/tests/Pinch.Core.Tests/NavigationTests.cs`, `HotKeyTests.cs`, `UninstallPlanTests.cs`, `WslHookTests.cs`, `InstanceLockTests.cs`.

**Interfaces:**
- `NavigationTarget.Resolve(Origin origin, string? cwd)` → `abstract record NavigationTarget` with `WindowsTerminal(string WtSession)`, `VsCode(string Folder)`, `Wsl(string Distro, string? WtSession)`, `Console(int ClaudePid)`, `App(int ClaudePid)`, `None`; order: WSL distro → WT_SESSION → `TERM_PROGRAM=vscode` (or entrypoint `claude-vscode`) → claude PID present → None.
- `TerminalTabs.Pick(IReadOnlyList<TabInfo> tabs, string sessionName)` → `TabInfo?` (exactly one tab whose title contains the session's display name or, failing that, exactly one tab whose title starts with "✳"/a spinner glyph and contains "Claude Code"; else null). `TabInfo(int Window, int Index, string Title, bool Selected)`.
- `FocusRules.IsLookingAt(NavigationTarget target, FocusState focus, int claudeSessionsInWindowsTerminal)` → bool: false when `focus.IdleSeconds >= 60`; WindowsTerminal: foreground is a WT window whose selected tab is that session per `TerminalTabs.Pick` on that window, or it is the only Claude Code session in WT and a Claude-titled tab is selected in the foreground window; Console: its console window is foreground; VS Code, WSL, App, None: false. `FocusState(double IdleSeconds, string? ForegroundProcess, IReadOnlyList<TabInfo> ForegroundTabs, int? ForegroundConsolePid)`.
- `HotKeys.For(HotKeyChoice)` → `(uint Modifiers, uint VirtualKey, string Label)?` per Global Constraints (MOD_CONTROL 2, MOD_ALT 1, MOD_SHIFT 4, MOD_NOREPEAT 0x4000; VK_SPACE 0x20, 'J' 0x4A); null for Off.
- `UninstallPlan.SettingsFiles(string chosen, string standard, bool testOverride, IEnumerable<string> wslFiles)` (chosen first, deduped case-insensitively; test override = only it) and `UninstallPlan.Steps` = `[Hooks, LoginItem, Preferences, Data, App]` with `Run(IUninstallActions)` → `UninstallReport(IReadOnlyList<string> Backups, string? FailedFile, string? FailedMessage, IReadOnlyList<UninstallStep> Problems)`: a hook/status-line failure stops everything else; later steps each run even if one fails (Mac `Uninstaller.run`).
- `WslHookCommand(string distro, string helperWindowsPath)`: `Entry(evt)` shell-form `PINCH_WSL_DISTRO="$WSL_DISTRO_NAME" PINCH_WSL_PID="$PPID" WSLENV="PINCH_WSL_DISTRO:PINCH_WSL_PID:$WSLENV" '/mnt/c/…/notifier-hook.exe'` (spec §6.3, probe §8.1 item 4), `async: true`, same events/matchers as `HookInstaller`; `IsOurs` by the `/mnt/…/notifier-hook.exe` path; status line form likewise with ` statusline <base64>`.
- `LoginItemValue.For(string exePath)` → `"\"<exe>\" --login"`; `LoginItemValue.IsOurs(string? value, string exePath)`.
- `InstanceLock.Acquire(string lockFile)` → `InstanceLock?` (exclusive `FileStream` `FileShare.None`, kept open; null when another holder has it); `Dispose` releases.

- [ ] **Step 1: Failing tests** (one per Interfaces bullet, plus Review Focus 2/4/5): `ResolvesEachTerminal`, `TabMatchSelectsOnlyOnSingleMatch`, `LookingAtOnlyWhenCertain`, `IdleUserIsNeverLooking`, `ShortcutsMapToWindowsKeys`, `UninstallFilesChosenFirstNoDuplicates`, `UninstallStopsOnHookFailure`, `LaterStepsRunAfterAFailure`, `WslEntryCarriesDistroAndPid`, `WslEntriesAreRecognisedAndRemoved`, `LoginValueQuotesThePath`, `SecondLockFails` (two acquires on one temp file: second null; after dispose, acquire succeeds). Run `dotnet test windows/Pinch.sln -c Release`. Expected: FAIL (types missing).
- [ ] **Step 2:** Implement. Run. Expected: PASS.
- [ ] **Step 3: Commit** `feat(windows): Core rules for navigation, Windows Terminal tabs, looking-at, shortcuts, uninstall, login item, WSL hooks, instance lock`

### Task 2: App plumbing — helper install, hook setup, instance lock, login item, shortcut, screen-share quiet, health self-test

**Files:** Create `windows/src/Pinch.App/Setup/HookSetup.cs`, `Setup/ClaudeSettingsLocator.cs`, `Setup/LoginItem.cs`, `Setup/GlobalHotKey.cs`, `Setup/ScreenShareDetector.cs`, `Setup/HelperSelfTest.cs`; modify `App.xaml.cs`, `AppModel.cs`, `Watchers.cs` (`ClaudeSettings.Path` precedence), `Menu/MenuBuilder.cs` (sharing note, health row opens Settings once Task 4 exists — until then a no-op hook `AppModel.OpenSettings(int? tab)`).

**Interfaces (inventory §3, §6, §7, §8):** `HookSetup(AppPaths paths, string settingsPath)`: `RefreshHelper()` (copy `notifier-hook.exe` from the app folder to `paths.HelperExecutable` only when missing or SHA-256 differs; temp file + `File.Move(overwrite)`; a locked target is retried 3× then skipped with a log line), `IsInstalled`, `Install()` → backup path or null, `Uninstall()`, `UpgradeIfNeeded()`, `Message(Exception)` (`error.invalidJSON`/`error.shape`/`error.generic`). `ClaudeSettingsLocator.Path(env, prefs)` per Global Constraints (reads `HKCU\Environment\CLAUDE_CONFIG_DIR`). `LoginItem.IsEnabled/Enable/Disable` (`HKCU\Software\Microsoft\Windows\CurrentVersion\Run\Pinch` with `LoginItemValue`). `GlobalHotKey.Register(HotKeyChoice)` → bool (`RegisterHotKey` on the PowerWatcher-style message window; `WM_HOTKEY` → `AppModel.JumpToNewest`); `AppModel.HotKeyAvailable`. `ScreenShareDetector.IsActive()` (Global Constraints) replacing `AppModel.Sharing`; when sharing starts while Clawd is out → `ReturnToMenuBar(HeldBack)` comes from `AttentionCenter` already; when it ends with pending alerts → one jump (`Resume`). `HelperSelfTest.Run(paths)` (Mac §8: stdin `{"session_id":"__selftest__","hook_event_name":"SessionStart","source":"selftest"}`, env `CLAUDE_CODE_ENTRYPOINT=sdk-selftest`, passes when that event arrives in the spool within 4 s). App start order (Mac): instance lock (second copy: message `alert.alreadyRunning`, exit) → model → hot key → `RefreshHelper` → `UpgradeIfNeeded` → onboarding if not done (Task 5) → quiet drain → tick. `HooksBroken = OnboardingDone && Health != Ok` (Mac gate restored).

- [ ] **Step 1: Failing Core-side tests** for what this task adds to Core: `SettingsPathPrefersUserEnvironment` (env override > pref > user-env CLAUDE_CONFIG_DIR > default, via a `ClaudeSettingsPaths.Choose(string? overridePath, string? pref, string? processConfigDir, string? userConfigDir, string home)` in `windows/src/Pinch.Core/Usage/UsageRefresh.cs` next to `ClaudeConfig`), `HelperCopyIsNeededOnlyWhenDifferent` (`HelperFiles.NeedsCopy(byte[] source, byte[]? target)`). Run. Expected: FAIL.
- [ ] **Step 2:** Implement Core bits and the app plumbing. Build; self-test (add: `HookSetup` install/uninstall round trip on a temp settings file + temp root; `InstanceLock` second acquire fails). Expected: `0`.
- [ ] **Step 3:** `dev-run.ps1 -Fresh`: log shows the helper copied (or "up to date"), the shortcut registered (`Ctrl+Alt+J`), sharing false; starting a second dev copy with the same `NOTIFIER_ROOT` shows the already-running message and exits (exit code logged).
- [ ] **Step 4: Commit** `feat(windows): helper install and hook setup, one copy at a time, open at login, the shortcut, quiet while mirroring or presenting, the helper self-test`

### Task 3: Going to the session, and staying quiet when you're looking

**Files:** Create `windows/src/Pinch.App/Navigation/SessionNavigator.cs`, `Navigation/FocusReader.cs`, `Navigation/WindowsTerminalTabs.cs` (UI Automation), `Navigation/ProcessWindows.cs`; modify `AppModel.cs` (`Acknowledge` → `Activate(sessionId)`: navigate then acknowledge, the Mac's `activate`; `IsLookingAt` real; `JumpToNewest` navigates).

**Interfaces:** `SessionNavigator.Reveal(Session session)` per `NavigationTarget`: WindowsTerminal → `WindowsTerminalTabs.Read()` (all WT windows' tabs via UIA, Plan 2's probe knowledge §8.1 item 6), `TerminalTabs.Pick`, select that tab (UIA `SelectionItemPattern.Select`) and bring its window to the front; else bring the most recent WT window forward. VsCode → the `Code.exe` window whose title contains the folder name, else start `code "<folder>"` only if `code` is on PATH. Wsl → the WT window (via `WtSession` as above) else the ancestor window. Console → the console window of the claude PID (`AttachConsole`-free: `EnumWindows` + `GetWindowThreadProcessId` over the PID's ancestors). App → the first top-level window of the nearest ancestor with one. `AllowSetForegroundWindow(ASFW_ANY)` before, `SetForegroundWindow` + `ShowWindow(SW_RESTORE)` if minimised. `FocusReader.Read(bool needTerminalState)` once per tick: idle seconds always; UIA tabs only when alerts are pending, idle < 60 and the foreground is WindowsTerminal.exe; a read slower than 0.5 s starts a 15 s backoff (Mac `FocusReader`).

- [ ] **Step 1:** Implement (rules are Task 1's tests). Build; self-test.
- [ ] **Step 2:** With the dev copy and two `claude --settings` sessions in two Windows Terminal tabs (one finished): log lines show the target resolved and the tab picked by `Activate`; a session in the selected, foreground tab with the user active stays quiet (log "looking at"). (The user repeats this by hand in Task 7.)
- [ ] **Step 3: Commit** `feat(windows): clicking a session takes you to its Windows Terminal tab, VS Code, WSL or console window; quiet only when you're surely looking at it`

### Task 4: The Settings window

**Files:** Create `windows/src/Pinch.App/Settings/SettingsWindow.cs`, `Settings/GeneralTab.cs`, `AlertsTab.cs`, `UsageTab.cs`, `SoundTab.cs`, `AboutTab.cs`, `Settings/ThresholdEditor.cs`, `Settings/SoundPicker.cs` (shared with onboarding); modify `MenuBuilder.cs` (`menu.settings`, health row → General tab, usage offer → Usage tab), `AppModel.OpenSettings(int? tab)`, dev aid `NOTIFIER_OPEN=settings[:n]`, strings (Windows-only keys: shortcut labels/note, sharing caption about meeting apps, installed-environments labels, taskbar style).

**Interfaces:** Five tabs, controls, keys, defaults, validation and side effects exactly as inventory §1 (minus Mac-only: input-source note → Windows note only if needed; skin folder opens in Explorer). Windows additions: General lists installed environments (Windows + each WSL distro, Task 6 fills it; until then Windows only); Usage tab has "작업표시줄 표시: 자세히/간단히" bound to `WindowsPreferences.TaskbarStyle` (the menu's temporary taskbar-style submenu is removed); About shows version, the About sentence, coffee link, updates section (hidden until Plan 5's updater exists), Advanced (test alert, character folder, uninstall). Window: one instance, comes to the front, Esc/close box close it, standard text editing keys, tab index remembered while open, height fits the screen (`WindowFit`-like) then scrolls, width 480 DIP content.

- [ ] **Step 1: Failing Core test** `ThresholdInputParses` for `UsageThresholds.Parse(string text)` → `int?` (trim, optional trailing "%", 1…100) in Core. Run. Expected: FAIL.
- [ ] **Step 2:** Implement. Build; self-test (builds the window hidden on each tab).
- [ ] **Step 3:** `dev-run.ps1` with `NOTIFIER_OPEN=settings:N` and `PINCH_SNAPSHOT` for N = 0…4: snapshots show each tab with the inventory's controls; changing a setting in the dev copy's `preferences.json` reflects on reopen; Install/Remove in General act on the dev settings file only.
- [ ] **Step 4: Commit** `feat(windows): the Settings window — General, Alerts, Usage, Sound, About like the Mac, with the Windows taskbar style and environments`

### Task 5: First run

**Files:** Create `windows/src/Pinch.App/Onboarding/OnboardingWindow.cs`; modify `AppModel.cs` (`ShowOnboarding`, start order), strings (Windows step 4 body without Automation, tray-icon hint, environment list).

**Interfaces:** Four steps per inventory §2 with the Windows differences (§2 last bullets): step 1 lists environments (Windows default/custom settings path with the CLAUDE_CONFIG_DIR note; WSL distros from Task 6 with checkboxes, interop/`claude` missing shown and disabled), usage checkbox default on, Install = `HookSetup.Install` (+ WSL installs) + helper self-test + usage; step 2 sound picker; step 3 sharing modes; step 4 signal wait (120 s hint), "open at login" default on, test alert, tray hint line on Windows 11, Done sets `OnboardingDone`. Shown at every launch until Done.

- [ ] **Step 1:** Implement. Build; self-test (builds each step hidden).
- [ ] **Step 2:** `dev-run.ps1 -Fresh` with `onboardingDone` false: snapshots of the four steps; Install writes only the dev settings file (hooks + status line, backup made); the signal step turns green after a `claude --settings` prompt or a piped `SessionStart` event.
- [ ] **Step 3: Commit** `feat(windows): first run — install with consent (Windows and WSL), pick a sound, sharing, try it`

### Task 6: WSL install and uninstall

**Files:** Create `windows/src/Pinch.App/Setup/WslEnvironments.cs`; modify `HookSetup.cs` (per-environment), `Settings/GeneralTab.cs`, `Onboarding/OnboardingWindow.cs`, `AppModel.cs` (`ConfirmUninstall`, `Uninstall`), `MenuBuilder.cs` (`menu.uninstall`), strings (`uninstall.problem.*` Windows wording, no `automation`).

**Interfaces:** `WslEnvironments.List()` → `(string Distro, bool Interop, bool HasClaude, string SettingsUncPath)` via `wsl.exe -l -q` (UTF-16 output), per distro `wsl.exe -d <d> -- sh -lc 'command -v claude; cat /proc/sys/fs/binfmt_misc/WSLInterop'` (5 s timeout); settings at `\\wsl.localhost\<distro>\home\<user>\.claude\settings.json` (user from `wsl -d <d> -- sh -lc 'echo $HOME'`). Install/uninstall per distro with `WslHookCommand` through `SettingsFile`. `Uninstall` per inventory §4 with `UninstallPlan` (all installed environments; Windows "Installed apps" entry: run the installer's uninstaller with `/SILENT` when present — Plan 5 — else delete the app folder on exit), confirmation and report windows with the Mac texts.

- [ ] **Step 1: Failing Core test** `InteropOffSkipsDistro` (a `WslStatus.Installable(bool interop, bool hasClaude)` → `(bool, string? reasonKey)`). Run. Expected: FAIL.
- [ ] **Step 2:** Implement. Build; self-test.
- [ ] **Step 3:** On this PC (Ubuntu-22.04 present): `WslEnvironments.List()` (dev aid `Pinch.exe --wsl-info`) prints the distro, interop and claude state. Install into a **temporary copy** of the distro's settings (dev aid points the UNC path at a temp file under `%TEMP%\pinch-dev`) and uninstall: hooks and status line round-trip byte-for-byte. Uninstall flow on the dev copy (`NOTIFIER_ROOT`/`NOTIFIER_CLAUDE_SETTINGS`): dev settings restored, dev data folder gone, the Run key value of the dev copy removed (dev aid uses value name `Pinch (dev)`).
- [ ] **Step 4: Commit** `feat(windows): install into WSL distros too, and uninstall from everywhere like the Mac`

### Task 7: User check, branch review

- [ ] **Step 1:** Push; CI green.
- [ ] **Step 2:** Morning check list for the user (Korean, in order): first run with the dev copy; Settings tabs; clicking a session goes to its Windows Terminal tab; the shortcut; quiet while looking; mirror display (Win+P Duplicate) quiets; second copy refused; open at login toggle; uninstall on the dev copy. Then, only when the user says so, real install through the first run.
- [ ] **Step 3:** Whole-branch review (most capable model); fix; CI green.
