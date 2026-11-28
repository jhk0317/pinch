# Verification log (spec §8)

Claude Code 2.1.332, macOS 27. The spike hook (`tools/spike/`) was installed in this
repo's `.claude/settings.local.json` (project-local), so `~/.claude/settings.json`
was never touched during the spike.

## Agent-run results (2026-11-29)

| Question | Finding | Decision |
|---|---|---|
| Q2 non-interactive | `claude -p`: env `CLAUDE_CODE_ENTRYPOINT=sdk-cli`, `CLAUDE_CODE_SESSION_ATTENDED=0`; transcript `entrypoint` = `sdk-cli`. Interactive iTerm session: `cli` / `1`. | `Interactivity.isInteractive` = entrypoint does not start with `sdk` **and** attended ≠ `0`. Add `Origin.attended: Bool?` (from `CLAUDE_CODE_SESSION_ATTENDED`). |
| Q3 claude pid | The hook's direct parent is the `claude` process, and `CLAUDE_PID` env equals it. | Use `CLAUDE_PID` env; fall back to `ProcessInspector.claudeAncestor`. |
| Q6 background | `Stop.background_tasks` is an array of `{id, type:"shell", status:"running", description, command}` while a background shell runs; `[]` otherwise. `session_crons` is an array (`[]` when none). | Count = array length (as planned). |
| Self-resume | When a background task finishes, Claude resumes via a `UserPromptSubmit` whose `prompt` starts with `<task-notification>`, then a later `Stop` with `background_tasks: []`. | Treat such prompts as self-resume: go `working` + retract, but do not overwrite `lastPrompt`. |
| Payload keys | Common: `session_id, transcript_path, cwd, hook_event_name, permission_mode, prompt_id, effort`. `Stop`: `background_tasks, session_crons, stop_hook_active, last_assistant_message`. `SessionStart.source` = `startup`. `SessionEnd.reason` = `other` for `-p`. | Matches the docs. |
| Live reload | Project-local hooks were picked up by an already-running session without restart. | — |

## User-run results

Pending: iTerm approve/deny/Esc/background/`/loop`, VS Code, Claude desktop app, Terminal.app.
