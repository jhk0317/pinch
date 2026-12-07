# Pinch for Windows — Plan 5: installer, updates, release

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** `Pinch-<version>-setup.exe` installs Pinch for the current user without admin rights, updates itself from the same feed as the Mac (Sparkle format, EdDSA-signed), and the release workflow puts the installer and its SHA-256 on the GitHub release next to the DMG — once the user turns Windows releases on.

**Architecture:** Inno Setup builds a per-user installer from a self-contained `win-x64` publish of `Pinch.App` plus `notifier-hook.exe` and the WAV sounds. The app updates with NetSparkleUpdater (reads Sparkle appcasts; checks the enclosure's `sparkle:edSignature` with the Mac's public key; picks items with `sparkle:os="windows"`). In `release.yml` a Windows job builds the installer and hands it to the macOS job, which signs it with Sparkle's `sign_update`, adds a Windows `<item>` to the feed `generate_appcast` made, re-signs the feed with `sign_update`, verifies it, and publishes. The Mac's Sparkle skips the Windows item (spec §5.8, checked in Sparkle 2.10.1's `SUAppcastDriver`).

**Tech Stack:** Inno Setup 6, NetSparkleUpdater, .NET 10 self-contained publish, GitHub Actions (`windows-latest`, `macos-15`), Sparkle 2.10.1 tools.

**Spec:** `docs/superpowers/specs/2026-12-04-windows-port-design.md` §5.8, §6.7; Mac spec §5.10; `docs/RELEASING.md`; `scripts/appcast.sh`; `.github/workflows/release.yml`.

## Global Constraints

- Plans 1–4 constraints hold. The EdDSA key and feed URL never change (`Config/app.env` `SPARKLE_PUBLIC_KEY`, `FEED_URL`); the private key exists only as the `SPARKLE_PRIVATE_KEY` secret, passed on stdin, never printed or written to disk.
- Windows ships in a release only from the first version the user has checked (spec §6.7): `Config/app.env` gets `WINDOWS_RELEASE=false`; the release workflow builds and attaches Windows files only when it is `true`. CI builds the installer on every push regardless.
- Install location `%LOCALAPPDATA%\Programs\Pinch\` (no admin); fixed Inno `AppId` (never change it); silent overwrite install (`/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /CLOSEAPPLICATIONS`); uninstall runs `Pinch.exe --uninstall-quiet` first (removes hooks and status line from every installed environment and the login item, like the Mac's uninstall minus the app, which the uninstaller removes) and keeps the user's settings backups.
- Installer and exe metadata: product "Pinch", version from `Config/app.env` `VERSION`, copyright "© 2026 Jinho Kim. MIT License. Not affiliated with Anthropic.".
- Updates follow `QuietInstall` (Core) and the Mac's menu items (`menu.updateAvailable`, `menu.restartToUpdate`, `menu.checkForUpdates`) and Settings › About › Updates (both toggles default on). A private repository's feed can't be read without credentials: the updater then reports nothing and never retries faster than its schedule.
- No Authenticode secret exists: signing with it is skipped unless `WINDOWS_CERT_PFX_BASE64` and `WINDOWS_CERT_PASSWORD` are set (then `signtool` signs the exe and the installer).

## Review Focus

1. An update while Pinch is busy (Clawd out, alerts pending): installs only when `QuietInstall` says so; the restarted app brings unchecked alerts back (Mac §5.10). → Task 2 test `UpdateWaitsForQuiet`.
2. A tampered or unsigned installer in the feed: NetSparkle refuses it. → Task 2 test `BadSignatureIsRejected` (local feed + throwaway key).
3. The Mac's Sparkle must keep ignoring the Windows item and the re-signed feed must verify. → Task 3 CI step `sign_update --verify build/appcast.xml` + a check that the macOS item is first and unchanged.
4. Upgrade over a running Pinch: the installer closes it, replaces files, restarts it; hooks keep working because they point at `%LOCALAPPDATA%\Pinch\bin\notifier-hook.exe`, which the app refreshes. → Task 1 CI step (install, run, reinstall a newer build, run).
5. Uninstall from Windows "Installed apps": hooks and status line removed from every environment, backups kept, data folder removed. → Task 1 CI step on a temp settings file (`NOTIFIER_CLAUDE_SETTINGS` set for the CI user).

---

### Task 1: Installer

**Files:** Create `windows/installer/Pinch.iss`, `windows/tools/build-installer.ps1`; modify `windows/src/Pinch.App/Pinch.App.csproj` (version, company, copyright, icon from `Resources/AppIcon` converted to `.ico` at build by `build-installer.ps1` or a committed `windows/installer/Pinch.ico`), `App.xaml.cs` (`--uninstall-quiet`), `.github/workflows/ci.yml` (`windows` job: build installer, silent install to a temp dir, run `--self-test` from there, reinstall, silent uninstall, check files and the temp settings).

**Interfaces:** `build-installer.ps1 [-Version <v>] [-Output build/win/installer]` → renders sounds if missing, `dotnet publish windows/src/Pinch.App -c Release -r win-x64 --self-contained -p:PublishSingleFile=false -o build/win/publish`, publishes the hook into the same folder, runs `ISCC.exe` (Inno Setup 6; `choco install innosetup -y` in CI if missing) → `build/win/installer/Pinch-<v>-setup.exe` and `.sha256`. `Pinch.exe --uninstall-quiet` → exit 0 after `UninstallPlan` without the App step and without dialogs (log only).

- [ ] **Step 1:** Write the script and `.iss`; build locally only if Inno Setup is present (`Get-Command ISCC.exe`), else rely on CI. Expected: installer file + sha256.
- [ ] **Step 2:** CI steps; push; `gh run watch`. Expected: windows job green with the install/run/reinstall/uninstall checks.
- [ ] **Step 3: Commit** `build(windows): per-user installer (Inno Setup), silent install/upgrade/uninstall checked in CI`

### Task 2: Updates in the app

**Files:** Create `windows/src/Pinch.App/Updates/Updater.cs`, `windows/src/Pinch.Core/Updates/UpdateFeed.cs`, `windows/tests/Pinch.Core.Tests/UpdateFeedTests.cs`; modify `Settings/AboutTab.cs` (updates section), `Menu/MenuBuilder.cs`, `AppModel.cs` (tick → `Updater.InstallIfQuiet`), `Pinch.App.csproj` (NetSparkleUpdater package, `Config/app.env` values embedded as an `AssemblyMetadata` or a generated class).

**Interfaces:** `UpdateFeed.PickWindowsItem(string appcastXml, string currentVersion)` → `(string Version, string Url, string EdSignature, long Length)?` (items whose enclosure has `sparkle:os="windows"`, newest `sparkle:version` above current); `UpdateFeed.VerifySignature(byte[] file, string edSignature, string publicKeyBase64)` → bool (Ed25519). `Updater` (wraps NetSparkleUpdater with `SecurityMode.OnlyVerifySoftwareDownloads`, Ed25519 checker with `SPARKLE_PUBLIC_KEY`, feed `FEED_URL`): `CheckNow()`, automatic checks (Mac default schedule), `WaitingUpdate`, `ReadyVersion`, `InstallIfQuiet(double idleSeconds, bool hasPendingWork, bool blocked, DateTimeOffset now)` (`QuietInstall`), `InstallNowFromMenu()` (runs the installer with the silent flags and `/RESTARTAPPLICATIONS`, marks relaunch so alerts come back: Mac `Updater.takeRelaunchMark`).

- [ ] **Step 1: Failing tests:** `PicksTheWindowsItem` (a feed with a macOS item and a Windows item → the Windows one), `IgnoresOlderOrEqual`, `BadSignatureIsRejected` / `GoodSignatureIsAccepted` (throwaway Ed25519 key generated in the test), `UpdateWaitsForQuiet` (uses `QuietInstall`). Run. Expected: FAIL.
- [ ] **Step 2:** Implement. Run. Expected: PASS. Build; self-test.
- [ ] **Step 3:** Local feed check: serve a throwaway-key-signed feed + installer from `%TEMP%` with `python -m http.server`; a dev copy with `PINCH_FEED_URL` and `PINCH_PUBLIC_KEY` overrides shows `menu.updateAvailable`; a tampered installer is refused.
- [ ] **Step 4: Commit** `feat(windows): updates from the Mac's feed (Windows items, EdDSA-checked), installed when quiet`

### Task 3: Release workflow

**Files:** Modify `.github/workflows/release.yml` (new `windows` job after `check`, gated by `WINDOWS_RELEASE`; macOS job `needs: [check, windows]` and downloads its artifact when enabled), `scripts/appcast.sh` (optional `WINDOWS_INSTALLER=<path>`: `sign_update` the exe, append the Windows `<item>` with `sparkle:os="windows"`, `sparkle:version`, `sparkle:shortVersionString`, enclosure url/length/type `application/octet-stream`/edSignature, then `sign_update` the feed and `sign_update --verify` it), `Config/app.env` (`WINDOWS_RELEASE=false`), `docs/RELEASING.md` (Windows section).

- [ ] **Step 1:** Implement. Dry-run `scripts/appcast.sh`'s new XML insertion as a pure step: a `windows/tools/appcast-add-item.py` (or `.ps1`) that takes the feed, the item fields and writes the feed — tested on a sample feed in CI (`ubuntu-latest` step) without keys.
- [ ] **Step 2:** Push; CI green (release.yml runs only on a VERSION change on master, so it is not triggered here; the item insertion is tested by the CI step).
- [ ] **Step 3: Commit** `ci(release): build, sign and publish the Windows installer with the Mac's feed (off until WINDOWS_RELEASE=true)`

### Task 4: README and final QA

**Files:** Modify `README.md` (Windows install, SmartScreen, WSL note, gh release download while the repo is private), `docs/superpowers/handoffs/2026-12-06-windows.md` (state after Plans 3–5).

- [ ] **Step 1:** Write; push; CI green.
- [ ] **Step 2:** Whole-branch review (most capable model); fix; CI green.
- [ ] **Step 3:** Morning summary for the user: what to check, and the two decisions only they can make (merge to master; `WINDOWS_RELEASE=true` + VERSION bump to release).
