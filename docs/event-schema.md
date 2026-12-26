# Spool event schema v1

This is the contract between the hook helper and the app. A future Windows build
reuses it unchanged; only the helper and the app shell change per OS.

## Transport

- One event per file in `<root>/events/`.
- The file name is `%020lld-%010d-%06d.json` (ts in ns, pid, seq). Sorting names gives the
  write order.
- Writers write `.tmp-<name>` and then `rename` it, so readers never see a partial file.
  Readers ignore names that start with `.` and delete each file after reading it.
- `<root>` is `~/Library/Application Support/<AppName>`. `NOTIFIER_ROOT` overrides it for the app.
  The helper derives `<root>` from its own location, `<root>/bin/notifier-hook`. An installed
  helper (its folder is `bin`) ignores `NOTIFIER_ROOT`: the variable once leaked into a terminal a
  dev test had opened, and a real session's events went to a scratch folder (2026-12-07). Only a
  helper run from outside a data folder (a build folder, in tests and `scripts/send-test-event.sh`) follows it.

## Fields

| Key | Type | From |
|---|---|---|
| `v` | int | always `1` |
| `ts` | double | Unix seconds when the hook ran |
| `event` | string | `hook_event_name` |
| `session_id` | string | `session_id` (required) |
| `cwd` | string? | `cwd` (follows Claude's `cd`) |
| `project_dir` | string? | env `CLAUDE_PROJECT_DIR`: the folder the session started in. Pinch names the session by it, falling back to `cwd` |
| `transcript_path` | string? | `transcript_path` |
| `prompt` | string? | `UserPromptSubmit.prompt`, ≤ 200 characters + `…` |
| `notification_type` | string? | `Notification.notification_type` |
| `message` | string? | `Notification.message`, ≤ 200 characters + `…` |
| `tool_name` | string? | tool events and `PermissionRequest` |
| `source` | string? | `SessionStart.source` |
| `reason` | string? | `SessionEnd.reason` |
| `background_task_count` | int? | length of `Stop.background_tasks` |
| `background_task_ids` | [string]? | the `id` of each `Stop.background_tasks` entry, in order; absent unless every entry has one. The store compares them with the last turn end's (spec §3, 2026-12-07) |
| `session_cron_count` | int? | length of `Stop.session_crons` |
| `agent` | string? | `codex` from `notifier-hook codex`; absent means Claude Code |
| `turn_id` | string? | Codex only: `turn_id`. A hook that arrives within a second after its turn ended is ignored |
| `origin.term_program` | string? | env `TERM_PROGRAM` |
| `origin.iterm_session_id` | string? | env `ITERM_SESSION_ID` (`w0t1p0:<UUID>`) |
| `origin.term_session_id` | string? | env `TERM_SESSION_ID` |
| `origin.bundle_id` | string? | env `__CFBundleIdentifier` |
| `origin.entrypoint` | string? | env `CLAUDE_CODE_ENTRYPOINT` (`cli`, `sdk-cli`, …) |
| `origin.attended` | bool? | env `CLAUDE_CODE_SESSION_ATTENDED` (`1`/`0`) |
| `origin.claude_pid` | int? | env `CLAUDE_PID`, else the nearest `claude` ancestor |
| `origin.tty` | string? | controlling tty of the claude process (`/dev/ttys003`) |
| `origin.via_server` | bool? | Codex only: `true` when a `codex app-server` ran the hook, so the terminal fields are the server's. The app finds the session's own terminal (`CodexTerminal`) |

For Codex, the `CLAUDE_*` variables are ignored (Codex may run inside a Claude Code session),
`origin.claude_pid` is the nearest `codex` ancestor, and `origin.entrypoint` comes from the first line of the
transcript: `codex-cli`, `codex-vscode`, …, or `sdk-codex-exec` for `codex exec`, which never alerts.

Nothing else is copied. `tool_input`, `tool_response` and `last_assistant_message` are dropped
on purpose, so an event stays under 4 KB.
