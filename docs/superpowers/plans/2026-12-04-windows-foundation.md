# Pinch for Windows — Plan 1: Foundation (probe, core port, shared vectors, helper, CI)

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A Windows build of Pinch's rules and hook helper that provably behaves like the Mac app (same test vectors pass in Swift and C#), plus a probe script the user runs once on their Windows PC to settle the facts the UI plans need.

**Architecture:** The spec splits into several plans; this is the first. Plan 2 (taskbar widget + overlay + menu), Plan 3 (onboarding, settings, uninstall, navigation), Plan 4 (usage UI) and Plan 5 (updates + release) are written after the probe report comes back. Here: `windows/` gets a .NET 10 solution with `Pinch.Core` (a port of `Sources/NotifierCore`'s platform-neutral rules), `Pinch.Hook` (`notifier-hook.exe`, NativeAOT) and xUnit tests. Rules are pinned by JSON vectors in `testdata/vectors/` that a Swift runner and a C# runner both check; Swift is the reference and writes `expected` in update mode.

**Tech Stack:** C# / .NET 10 (net10.0), System.Text.Json source generation, xUnit, NativeAOT (win-x64); Swift Testing for the Swift runner; PowerShell 5.1-compatible probe script; GitHub Actions `windows-latest`.

**Spec:** `docs/superpowers/specs/2026-12-04-windows-port-design.md` (defers to `docs/superpowers/specs/2026-11-29-menubar-clawd-design.md` for everything not Windows-specific).

## Global Constraints

- .NET 10 (LTS); `Pinch.Core` and `Pinch.Hook` target `net10.0` so they build and test on macOS too; Windows-only code is guarded with `OperatingSystem.IsWindows()` / `[SupportedOSPlatform("windows")]`.
- Data folder: `%LOCALAPPDATA%\Pinch\` with `events/`, `state.json`, `usage.json`, `statusline.json`, `bin\notifier-hook.exe`; `NOTIFIER_ROOT` overrides it (same as Mac `AppPaths`).
- The helper finishes in tens of ms and always exits 0, whatever its input (spec §6.1, Mac §6.2).
- Event JSON and file formats keep the Swift field names. Dates inside persisted files use Swift's default `Date` encoding (seconds since 2001-01-01T00:00:00Z); `HookEvent.ts` is Unix seconds. Vectors write every time as Unix seconds.
- Hooks on native Windows use exec form (`command` = helper path, `args`), `async: true`; our entries are found by the helper path (spec §6.3).
- Never read Claude credentials; usage comes only from the status line input.
- Never touch the developer's real `~/.claude/settings.json`; tests use temp files. The probe uses `claude --settings <file>` and never edits the user's settings.
- The probe reports values only for allow-listed environment variables (names only for the rest).
- The Mac app stays green: `swift test` passes after every task.

## Review Focus

1. A Windows user folder with spaces or Korean letters (`C:\Users\홍 길동\…`): installed hook commands, the helper's root resolution and the spool must all work. → tests in Task 6 (install vector with such a path) and Task 7 (`RootFromHelperPathWithSpacesAndHangul`).
2. A `settings.json` saved by Notepad with a UTF-8 BOM and CRLF line endings: install must parse it and write back CRLF, no BOM, other keys and order untouched. → Task 6 `InstallKeepsCrlfAndDropsBom`.
3. The app draining the spool while the helper writes: a half-written file must never be read. → Task 4 `DrainSkipsTemporaryFiles`.
4. A previous status line that hangs or leaves children behind on Windows: the helper returns within the cap and kills the whole tree. → Task 7 `PreviousCommandIsKilledWithItsChildren` (Windows CI only).
5. The helper run with empty, non-JSON or huge stdin, or with an unwritable data folder: exits 0 quickly, writes nothing broken. → Task 7 `HelperSurvivesBadInput`.

---

### Task 1: Windows probe script

**Files:**
- Create: `windows/probe/pinch-probe.ps1`, `windows/probe/probe-hook.ps1`, `windows/probe/README.md`

**Interfaces:**
- Produces: `pinch-probe.ps1 setup` writes `%TEMP%\pinch-probe\settings.json` (+ `settings-wsl.json`) and prints the exact commands to run; `pinch-probe.ps1 report` writes `%USERPROFILE%\Desktop\pinch-probe-report.txt`.

What the probe settles (spec §8, items 1–7):
- `settings.json` registers, for `SessionStart, UserPromptSubmit, PreToolUse, PermissionRequest, Notification, Stop, SessionEnd`: (a) an exec-form hook `powershell.exe` with `args` `[-NoProfile, -ExecutionPolicy, Bypass, -File, <probe-hook.ps1>, exec]`, and (b) a shell-form hook calling the same script with `shell` tag `shellform`; plus a `statusLine` whose command uses `~/AppData/Local/Temp/pinch-probe/…` in forward-slash form.
- `probe-hook.ps1 <tag>` appends one JSON line per call to `%TEMP%\pinch-probe\log.jsonl`: tag, time, stdin (truncated to 4 KB), parent process chain up to 8 levels (name, pid, from `Get-CimInstance Win32_Process`), values of `TERM_PROGRAM, WT_SESSION, WT_PROFILE_ID, TERM, CLAUDECODE, CLAUDE_CODE_ENTRYPOINT, CLAUDE_CODE_SESSION_ATTENDED, VSCODE_PID, VSCODE_GIT_IPC_HANDLE, WSL_DISTRO_NAME, PINCH_WSL_DISTRO, PINCH_WSL_PID, CLAUDE_CODE_GIT_BASH_PATH, SHELL, MSYSTEM` and only the names of all other variables, and how long the hook took to start (from the payload time to now).
- `settings-wsl.json` (for `claude --settings` inside WSL): shell-form hooks `PINCH_WSL_DISTRO="$WSL_DISTRO_NAME" PINCH_WSL_PID="$PPID" WSLENV="PINCH_WSL_DISTRO:PINCH_WSL_PID:$WSLENV" /mnt/c/Windows/System32/WindowsPowerShell/v1.0/powershell.exe -NoProfile -ExecutionPolicy Bypass -File "$(wslpath -w …/probe-hook.ps1)" wsl`.
- `report` adds: Windows version and build, `TaskbarAl` (taskbar alignment), Smart App Control state (`HKLM:\SYSTEM\CurrentControlSet\Control\CI\Policy` `VerifiedAndReputablePolicyState`), Git Bash path if found, Windows Terminal version, `wsl.exe -l -v` (decoded from UTF-16), the user folder (to see spaces/non-ASCII), and the Windows Terminal UI Automation tree (tab names and which is selected) for each WT window via `System.Windows.Automation`.

- [ ] **Step 1: Write both scripts and the README** (README: the 6 steps the user follows: `setup`; run `claude --settings <path>` in Windows Terminal, send "run `echo hi` with the shell" and approve once, let it finish, `/exit`; same in VS Code's terminal; same inside WSL with the WSL settings file if WSL is used; open 2 tabs in WT; `report`; attach the report.)
- [ ] **Step 2: Syntax check** — Run: `pwsh -NoProfile -Command "foreach($f in 'windows/probe/pinch-probe.ps1','windows/probe/probe-hook.ps1'){ $null = [System.Management.Automation.Language.Parser]::ParseFile($f,[ref]$null,[ref]$e); if($e){$e; exit 1} }"` (on the Windows CI job from Task 2 if `pwsh` is missing locally). Expected: no errors.
- [ ] **Step 3: Commit** `feat(windows): probe script that records how Claude Code runs hooks and the status line on the user's PC`

### Task 2: .NET solution, Windows CI job

**Files:**
- Create: `windows/Pinch.sln`, `windows/Directory.Build.props`, `windows/src/Pinch.Core/Pinch.Core.csproj`, `windows/src/Pinch.Hook/Pinch.Hook.csproj`, `windows/src/Pinch.Hook/Program.cs`, `windows/tests/Pinch.Core.Tests/Pinch.Core.Tests.csproj`, `windows/tests/Pinch.Core.Tests/SmokeTests.cs`, `windows/global.json`
- Modify: `.github/workflows/ci.yml` (new job `windows`), `.gitignore` (`windows/**/bin/`, `windows/**/obj/`)

**Interfaces:**
- Produces: `Pinch.Core` (namespace `Pinch.Core`), `Pinch.Hook` (AssemblyName `notifier-hook`, `PublishAot=true`, `InvariantGlobalization=true`), test project referencing both; CI job `windows` on `windows-latest`: `actions/setup-dotnet` 10.0.x, `dotnet test windows/Pinch.sln -c Release`, `dotnet publish windows/src/Pinch.Hook -c Release -r win-x64 -o build/win/hook`, then the probe syntax check from Task 1.
- `Directory.Build.props`: `Nullable=enable`, `TreatWarningsAsErrors=true`, `LangVersion=latest`, `ImplicitUsings=enable`.

- [ ] **Step 1:** Install the .NET 10 SDK for the developer only: `curl -sSL https://dot.net/v1/dotnet-install.sh | bash -s -- --channel 10.0 --install-dir ~/.dotnet` (never the system location); use `~/.dotnet/dotnet` in all later commands. Expected: `~/.dotnet/dotnet --version` prints `10.`.
- [ ] **Step 2: Failing smoke test** `SmokeTests.CoreAssemblyLoads`: `Assert.Equal("Pinch.Core", typeof(Pinch.Core.AppPaths).Assembly.GetName().Name)`. Run `~/.dotnet/dotnet test windows/Pinch.sln`. Expected: build error (no `AppPaths`).
- [ ] **Step 3:** Add the projects and `AppPaths` (Task 4 fills it in; here only `public sealed class AppPaths { public AppPaths(string root) … public string Root { get; } }`). Run tests. Expected: PASS.
- [ ] **Step 4:** Add the CI job; push the branch; `gh run watch` the CI run. Expected: `windows` job green, existing jobs green.
- [ ] **Step 5: Commit** `build(windows): .NET 10 solution (core, helper, tests) and a Windows CI job`

### Task 3: Shared vectors — runners and the usage rules

**Files:**
- Create: `testdata/vectors/README.md`, `testdata/vectors/usage.json`, `testdata/vectors/usage-monitor.json`, `testdata/vectors/statusline.json`, `Tests/NotifierCoreTests/VectorTests.swift`, `Tests/NotifierCoreTests/VectorSupport.swift`, `windows/tests/Pinch.Core.Tests/Vectors/VectorFile.cs`, `windows/tests/Pinch.Core.Tests/Vectors/UsageVectorTests.cs`, `windows/src/Pinch.Core/Time/AppleDate.cs`, `windows/src/Pinch.Core/Usage/Usage.cs`, `windows/src/Pinch.Core/Usage/UsageMonitor.cs`, `windows/src/Pinch.Core/Usage/StatusLine.cs`, `windows/src/Pinch.Core/Json/PinchJsonContext.cs`

**Interfaces:**
- Vector file: `{ "area": "<name>", "cases": [ { "name": "…", "input": { "fn": "<op>", … }, "expected": <json> } ] }`. Times are Unix seconds. Readings are `{ "session": {"usedPercentage": n, "resetsAt": t} | null, "weekly": … | null, "observedAt": t }`.
- Comparison: structural JSON equality, numbers within 1e-9, object key order ignored, except where a case says `"ordered": true` (Task 6).
- Update mode: `PINCH_UPDATE_VECTORS=1 swift test --filter VectorTests` rewrites every case's `expected` from the Swift result (2-space indent, keys sorted). The C# runner never rewrites Mac cases.
- usage ops: `parse {statusLine, now}` → reading | null; `merge {fresh, saved, now}` → reading | null; `current {reading, now}`; `level {percent, thresholds}` → `"normal"|"warning"|"critical"`; `menuBar {reading, session, weekly, mode, now}` → `{weekly, percent, level}` | null; `normalized {values}` → `[int]`.
- usage-monitor ops: `scenario {session: [int], weekly: [int], steps: [ {observe: reading} | {tick: {now, limitBack}} ]}` → `[[notice]]` per step, notice = `{kind, event: {"crossed": {threshold, percent}} | "limitBack", resetsAt: t | null}`; `commands {notices, prefs, now, sharing}` → `[command]` (command JSON shape defined in Task 5 and used here for `notice`/`sound`).
- statusline ops: `render {reading, config, now}` → string | null; `compose {previous, ours, append}` → string; `config {json}` → re-encoded config (null-vs-missing round trip).
- C#: `public sealed record UsageWindow(double UsedPercentage, DateTimeOffset ResetsAt)`, `public sealed record UsageReading(UsageWindow? Session, UsageWindow? Weekly, DateTimeOffset ObservedAt)` with `static UsageReading? Parse(ReadOnlySpan<byte> statusLineInput, DateTimeOffset now)`, `UsageReading Current(DateTimeOffset now)`, `UsageReading? MergedInto(UsageReading? saved, DateTimeOffset now)`; `enum UsageLevel { Normal, Warning, Critical }` + `UsageLevels.Level(double, IReadOnlyList<int>)`; `enum UsageMenuBarMode { Always, WhenWarning, Off }`; `UsageDisplay.MenuBar(...)` → `(bool Weekly, int Percent, UsageLevel Level)?`; `UsageThresholds.Normalized`; `UsageMonitor` (`Observe`, `Tick`, `Commands`) and `UsageNotice`; `StatusLineConfig`, `StatusLineText.Render/Compose` — each the Swift type of the same name in `Sources/NotifierCore/Usage/`, same behavior, PascalCase.

- [ ] **Step 1:** Write `VectorSupport.swift` (load file, compare, update mode) and the usage/usage-monitor/statusline cases in `VectorTests.swift`. Port into the JSON files the inputs of every case in `UsageTests.swift`, `UsageMonitorTests.swift` and the render/compose/config cases of `StatusLineTests.swift` (one vector per existing `@Test`, same name), with `expected: null` placeholders.
- [ ] **Step 2:** Run `PINCH_UPDATE_VECTORS=1 swift test --filter VectorTests`, then `swift test`. Expected: vectors filled in; full suite passes. Inspect the diff of the JSON files: each `expected` matches the assertion of the Swift test it came from (fix the vector input, not the expectation, if not).
- [ ] **Step 3: Failing C# runner** `UsageVectorTests` (xUnit `[Theory]` over the cases of the three files). Run `~/.dotnet/dotnet test`. Expected: FAIL (types missing).
- [ ] **Step 4:** Port the three Swift files to C#. Run. Expected: all usage vectors PASS.
- [ ] **Step 5: Commit** `feat(windows): shared test vectors (Swift writes, both check) and the usage rules in C#`

### Task 4: Events — payload, event, spool, paths

**Files:**
- Create: `testdata/vectors/hook-payload.json`, `windows/src/Pinch.Core/Events/HookEvent.cs`, `windows/src/Pinch.Core/Events/HookPayload.cs`, `windows/src/Pinch.Core/Events/Interactivity.cs`, `windows/src/Pinch.Core/Events/EventSpool.cs`, `windows/tests/Pinch.Core.Tests/Vectors/EventVectorTests.cs`, `windows/tests/Pinch.Core.Tests/EventSpoolTests.cs`
- Modify: `Sources/NotifierCore/Events/HookEvent.swift` (`Origin` + `wtSession`, `wslDistro`, `wslPID`), `Sources/NotifierCore/Events/HookPayload.swift` (read `WT_SESSION`, `PINCH_WSL_DISTRO`, `PINCH_WSL_PID`), `windows/src/Pinch.Core/AppPaths.cs`, `Tests/NotifierCoreTests/VectorTests.swift`

**Interfaces:**
- Origin JSON keys (new, optional, omitted when nil): `wtSession`, `wslDistro`, `wslPID` (int).
- hook-payload op: `make {payload: <json or string>, env: {k: v}, claudePID, tty, now}` → event JSON (Swift `HookEvent` encoding) or `{"error": "notJSON" | "missingField:<name>"}`.
- C#: `HookEvent`, `Origin` (records, Swift field names via `[JsonPropertyName]`), `HookPayload.MakeEvent(ReadOnlySpan<byte> payload, IReadOnlyDictionary<string,string> env, int? claudePid, string? tty, DateTimeOffset now)` throwing `HookPayloadException(string code)`; `Interactivity.IsInteractive(Origin)`; `EventSpool(string directory, int capacity = 2000)` with `Write(HookEvent)` (temp file + atomic rename) and `IReadOnlyList<HookEvent> Drain()`; `AppPaths` with `Root, Events, State, UsageFile, StatusLineConfig, HelperExecutable`, `static AppPaths FromHelper(string helperPath)` (root = helper's grandparent folder), `static AppPaths Default(IReadOnlyDictionary<string,string> env)` (`NOTIFIER_ROOT`, else `%LOCALAPPDATA%\Pinch`).

- [ ] **Step 1:** Vectors from every case in `HookPayloadTests.swift`, `HookEventTests.swift` and the `Interactivity` cases (op `interactive {origin}` → bool), plus two new: Windows Terminal env (`WT_SESSION`) and WSL env (`PINCH_WSL_DISTRO=Ubuntu`, `PINCH_WSL_PID=4242`). Swift: add the three Origin fields and env reads; update mode; `swift test`. Expected: green; the new cases show the new keys.
- [ ] **Step 2: Failing C#** `EventVectorTests`, plus `EventSpoolTests.DrainSkipsTemporaryFiles` (a `*.tmp` and a half-written `*.json` in the folder are left alone, valid events are drained oldest first) and `RoundTripsThroughSpool`. Run. Expected: FAIL.
- [ ] **Step 3:** Port. Run. Expected: PASS; `swift test` still green.
- [ ] **Step 4: Commit** `feat(windows): hook events, spool and paths in C#; Origin learns Windows Terminal and WSL`

### Task 5: Sessions, attention, moods, preferences

**Files:**
- Create: `testdata/vectors/attention.json`, `testdata/vectors/clawd-mood.json`, `windows/src/Pinch.Core/Sessions/Session.cs`, `…/Sessions/SessionStore.cs`, `…/Attention/AttentionCenter.cs`, `…/Attention/ClawdMood.cs`, `…/Attention/Preferences.cs`, `…/Attention/Snapshot.cs`, `…/Support/QuietInstall.cs`, `…/Sounds/SoundCatalog.cs`, `…/Health/Health.cs`, `windows/tests/Pinch.Core.Tests/Vectors/AttentionVectorTests.cs`, `windows/tests/Pinch.Core.Tests/PreferencesTests.cs`, `windows/tests/Pinch.Core.Tests/QuietInstallTests.cs`, `windows/tests/Pinch.Core.Tests/HealthTests.cs`
- Modify: `Tests/NotifierCoreTests/VectorTests.swift`

**Interfaces:**
- attention op `scenario {prefs: <AppPreferences JSON, defaults for missing keys>, steps: [step]}` → one result per step `{effects, commands, badge, menu: [{id, state}]}`. Steps, each with optional `sharing` (bool) and `looking` ([session id]):
  - `{event: <HookEvent JSON>}` → `store.apply(e, waitingGrace: prefs.waitingGrace)`, then `center.handle(effects, prefs, now: e.ts, sharing, isLookingAt)`
  - `{tick: t}` → `center.tick(prefs, now: t, sharing, isLookingAt)`
  - `{acknowledge: id, now: t}` → `center.acknowledge(sessionID:id, prefs, now: t, sharing)`, then `store.acknowledge(id, now: t)` (effects from the store go to `handle`)
  - `{resume: t}` → `center.resume(prefs, now: t, sharing)`
  - `{prune: t, alive: [pid]}` → `store.prune(now: t, isAlive: pid ∈ alive)` → `handle`
  - `{interrupt: id, now: t}` → `store.markInterrupted(id, now: t)` → `handle`
- Effect JSON: `{"raise": {"session": id, "kind": "done"|"waiting", "at": t}}` | `{"retract": id}`. Command JSON: `{"jumpOut": {lines, overflow, sound}}`, `{"update": {lines, overflow, hop, sound}}`, `{"rebounce": {sound}}`, `{"returnToMenuBar": "acknowledged"|"heldBack"|"timedOut"}`, `{"sound": kind}`, `{"notice": {notices, sound}}`; line = `{session, kind, raisedAt: t}`; `sound` null when silent.
- clawd-mood ops: `resting {lines, now}`, `farewell {reason, clicked, anyoneWorking}`, `hat {at, timeZone}` (IANA id; Swift uses `Calendar` with that zone), `gaze {pointerX, spriteMidX}`.
- C#: the Swift types of the same names (`SessionState`, `Session`, `AlertKind`, `StoreEffect`, `SessionStore`, `AttentionLine`, `PresentationCommand` as an abstract record with one subclass per case, `ReturnReason`, `AttentionCenter`, `ClawdMood`, `AppPreferences` (decodes `{}` to defaults; `SoundId` default `SoundCatalog.DefaultId` = `"babble"`), `Snapshot`, `QuietInstall`, `SoundCatalog`, `Health`), `isLookingAt` as `Func<string, bool>`.

- [ ] **Step 1:** Scenario vectors for every `@Test` in `AttentionCenterTests.swift`, `SessionStoreTests.swift` and `ClawdMoodTests.swift` that the step language can express (note in the README any it can't, and keep those as C#-only tests). Update mode; `swift test`. Expected: green.
- [ ] **Step 2: Failing C#** `AttentionVectorTests`; C#-only `PreferencesTests` (port of `PreferencesTests.swift`), `QuietInstallTests`, `HealthTests`, `SnapshotRoundTrips` (uses `Tests/NotifierCoreTests/Fixtures/state-v0.1.0.json`). Run. Expected: FAIL.
- [ ] **Step 3:** Port. Run. Expected: PASS.
- [ ] **Step 4: Commit** `feat(windows): sessions, attention and Clawd's moods in C#, pinned by the same scenarios as the Mac`

### Task 6: settings.json install and uninstall (hooks, status line)

**Files:**
- Create: `testdata/vectors/install.json`, `windows/src/Pinch.Core/Install/SettingsFile.cs`, `…/Install/HookInstaller.cs`, `…/Install/StatusLineInstaller.cs`, `…/Install/Uninstaller.cs`, `…/Install/HookCommand.cs`, `windows/tests/Pinch.Core.Tests/Vectors/InstallVectorTests.cs`, `windows/tests/Pinch.Core.Tests/SettingsFileTests.cs`
- Modify: `Tests/NotifierCoreTests/VectorTests.swift`

**Interfaces:**
- install ops, each with `platform: "mac" | "windows"` and `"ordered": true`: `installHooks {settings: <text> | null, helper}`, `uninstallHooks {settings, helper}`, `hooksInstalled {settings, helper}` → bool, `installStatusLine {settings, helper}` (mac only in this plan), `uninstallStatusLine {settings, marker}`, `previousStatusLine {settings}`. Result: the settings JSON tree, or `{"error": "<code>"}`. Swift runs `mac` cases and writes their `expected`; C# runs both; `windows` expectations are written by hand in the file.
- `HookCommand` (C#): `interface IHookCommand { JsonObject Entry(string evt); bool IsOurs(JsonObject entry); }` with `MacHookCommand(string helperPath)` (the Swift `[ -x … ] && … || true` shape, for parity) and `WindowsHookCommand(string helperPath)` → `{"type":"command","command":"<helper, forward slashes>","args":[],"async":true,"timeout":<same as Mac>}` (+ `"matcher":"*"` for the same events as Mac). The status line's Windows command is decided after the probe (Plan 4); `StatusLineInstaller` takes the command builder as a parameter and otherwise ports every Swift member: `Install`, `Uninstall`, `IsInstalled`, `Previous(JsonObject settings)`, `PreviousCommand(string argument)`.
- `SettingsFile.Read(string path)` → `(JsonObject Root, string NewLine)`: accepts a UTF-8 BOM, remembers `\r\n` vs `\n`; `SettingsFile.Write(string path, JsonObject root, string newLine)`: backup `settings.json.bak-<yyyyMMdd-HHmmss>` first (Mac §6.4), 2-space indent, no BOM, atomic replace. Key order is kept (`System.Text.Json.Nodes` preserves insertion order).

- [ ] **Step 1:** Mac vectors from every case in `InstallerTests.swift`, `StatusLineTests.swift` (install/uninstall parts) and `UninstallerTests.swift`, using `Tests/NotifierCoreTests/Fixtures/settings-user.json` / `settings-broken.json` as inputs; Windows twins of the hook cases, including a helper at `C:/Users/홍 길동/AppData/Local/Pinch/bin/notifier-hook.exe`. Update mode; `swift test`. Expected: green.
- [ ] **Step 2: Failing C#** `InstallVectorTests` and `SettingsFileTests.InstallKeepsCrlfAndDropsBom` (a BOM + CRLF file with a foreign `Stop` hook: after install the bytes start with `{` not `EF BB BF`, every line ends with `\r\n`, the foreign hook and the top-level key order are unchanged) and `BrokenJsonStopsInstall`. Run. Expected: FAIL.
- [ ] **Step 3:** Port. Run. Expected: PASS.
- [ ] **Step 4: Commit** `feat(windows): settings.json install/uninstall in C# with exec-form hooks; same vectors as the Mac`

### Task 7: `notifier-hook.exe`

**Files:**
- Modify: `windows/src/Pinch.Hook/Program.cs`
- Create: `windows/src/Pinch.Hook/HookMode.cs`, `windows/src/Pinch.Hook/StatusLineMode.cs`, `windows/src/Pinch.Hook/ShellRunner.cs`, `windows/src/Pinch.Hook/ProcessAncestry.cs`, `windows/tests/Pinch.Core.Tests/HelperTests.cs`, `windows/tests/Pinch.Hook.IntegrationTests.ps1`
- Modify: `.github/workflows/ci.yml` (run the integration script after publish)

**Interfaces:**
- `notifier-hook.exe` (no args): hook mode — `HookPayload.MakeEvent(stdin, env, claudePid, tty: null, now)` → `EventSpool.Write` into `AppPaths.FromHelper(exe)` (or `NOTIFIER_ROOT`). `claudePid`: `PINCH_WSL_PID` when set (a Linux PID; Plan 3 decides liveness), else the nearest ancestor named `claude.exe`, else the nearest `node.exe` (refined by the probe).
- `notifier-hook.exe statusline [previous]`: port of `runStatusLine` in `Sources/notifier-hook/main.swift` — merge into `usage.json`, run the previous command (`StatusLineInstaller.PreviousCommand(argument)`) through `ShellRunner.Run(string command, byte[] input, TimeSpan cap)` and print `StatusLineText.Compose(...)`.
- `ShellRunner.Run`: Git Bash (`CLAUDE_CODE_GIT_BASH_PATH`, else `%ProgramFiles%\Git\bin\bash.exe` if present) `-c <command>`, else `powershell.exe -NoProfile -Command <command>`; on non-Windows `/bin/sh -c`; stdin = input, stdout captured, stderr discarded; after `cap` kill the whole tree (`Process.Kill(entireProcessTree: true)`) and return what was printed. Cap = 10 s; tests pass a shorter one.
- `ProcessAncestry.Find(int pid, Func<string, bool> isMatch, int maxDepth = 8)` → `int?` via `CreateToolhelp32Snapshot` (`[LibraryImport]`, AOT-safe); returns null off Windows.
- Every path ends in exit code 0; all exceptions swallowed.

- [ ] **Step 1: Failing tests** `HelperTests` (run the helper's entry point in-process with injected stdin/env): `HookModeWritesOneEvent`, `HelperSurvivesBadInput` (empty, `not json`, 5 MB of `a`, root folder read-only → exit 0, no partial file), `StatusLineMergesAndPrintsOurLine`, `StatusLineChainsPreviousCommand` (`echo my-line`), `RootFromHelperPathWithSpacesAndHangul`; Windows-only `PreviousCommandIsKilledWithItsChildren` (previous = `ping -n 30 127.0.0.1`, cap 1 s → returns in < 3 s and no `ping.exe` remains). Run. Expected: FAIL.
- [ ] **Step 2:** Implement. Run `~/.dotnet/dotnet test`. Expected: PASS (Windows-only test skipped on macOS).
- [ ] **Step 3:** `Pinch.Hook.IntegrationTests.ps1`: with `NOTIFIER_ROOT` = temp folder, pipe `Tests/NotifierCoreTests/Fixtures/payload-stop.json` into the published exe 20 times, assert 20 events, exit codes 0, median wall time under 150 ms. Add to the CI job. Push; `gh run watch`. Expected: green on `windows-latest`.
- [ ] **Step 4: Commit** `feat(windows): notifier-hook.exe — hook and status line modes, NativeAOT, exit 0 always`

---

As soon as Task 2's CI has syntax-checked the probe, send the user the probe instructions (`windows/probe/README.md`) so the report comes back while Tasks 3–7 run. After Task 7, write Plan 2 from the report.
