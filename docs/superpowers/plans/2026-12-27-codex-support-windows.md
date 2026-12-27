# Codex Support for Windows: Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** the Windows app does for Codex what the Mac app has done since 1.1.0.

**Spec:** `docs/superpowers/specs/2026-12-27-codex-support-design.md`. Swift is the reference; this plan holds only what differs on Windows.

**Architecture:** as on the Mac: each event and session carries its tool, one `AttentionCenter` and one overlay stage per
tool, one shared bubble, one taskbar widget with one or two characters.

## What differs on Windows

- **The hook command**, final once released (Codex asks for trust again when it changes):
  `cmd /c if exist "<helper>" "<helper>" codex`, the helper's path with forward slashes. Codex runs hooks through a shell
  that differs per PC (PowerShell 7 seen). Checked in cmd, Windows PowerShell 5.1 and PowerShell 7 with spaces, Hangul,
  `&`, `'` and `%` in the path: runs the helper, and does nothing, exit 0, when it is gone. A `$` in the path stops it in
  PowerShell (no event, no error).
- **The session's process** is the nearest `codex.exe` above the helper. Its command line, folder and environment are read
  from its process parameters (`ProcessDetails`), which is also how a shared server is told apart and a session's own
  terminal is found. There is no tty: a session found in a terminal no longer says `via_server`.
- **The shared server** runs the npm CLI's sessions, as on the Mac (seen live, `docs/verification.md`). The copy in the VS
  Code extension can't start it ("no complete local package").
- **Finding `codex`:** PATH, `%LOCALAPPDATA%\Programs\OpenAI\Codex\bin` (OpenAI's installer), npm, then the newest copy in
  the VS Code extension.
- **Settings:** "Manage…" opens in place instead of a sheet; the WSL environments stay, only on a PC that has a distro.
- **Windows Terminal tabs** are found by title, which Codex sets differently from Claude Code (Task 2).
- **WSL:** Codex inside a distro isn't connected in this version.

## Global Constraints

- No tool in an event, session or preference means Claude; files from earlier versions load unchanged.
- `SessionEnd` is not async; `SessionEnd` and `Interrupt` have timeout 3, the others 10.
- Pinch never edits `config.toml`, never reads `auth.json`, never trusts its own hooks.
- A Claude-only user sees no difference. All text comes from the shared `en` and `ko` strings.

## Tasks

- [x] **1. Core rules.** Port `Agent`, `CodexTranscript`, `CodexIndex`, `CodexConfig`, the Codex parts of `HookEvent`, `HookPayload`,
  `HookInstaller`, `HealthCheck`, `Session`, `SessionStore`, `AppPreferences`, `Snapshot`, and `MenuBarPlan`. Tests: `CodexTests.swift` in C#.
- [x] **2. The right terminal.** `ProcessDetails`, `CodexTerminal`, `NavigationTarget`, tab titles, the helper's `codex` mode.
- [x] **3. Usage and trust.** `CodexServer`, `CodexLocator`.
- [x] **4. The app's model.** Two attention centers, health, drain, tick, titles, usage, uninstall.
- [x] **5. Taskbar widget and overlay.** One or two characters; both out at once with one bubble (`TaskbarGeometry` pairs).
- [x] **6. Menu, Settings, first run.**
- [x] **7. Live check** with a real `codex.exe`, a scratch `CODEX_HOME` and a mock model: turn end, approval, Esc, `exec`, trust, both tools at once.
- [x] **8. Documents:** README, `docs/event-schema.md`, `docs/verification.md`, `docs/windows-catch-up.md`.
