# Start the next session when one resets (design)

Approved by the maintainer on 2026-12-11.

## Why

Claude's 5-hour session starts with the first message after a reset. When nobody sends one right away, the
next reset comes later than it could have. Pinch already knows when the session resets, so it can send a tiny
message the moment it does: the next 5 hours start at once and the reset after them comes sooner.

## What

- Settings › Usage: **Start the next session right away** ("초기화되면 새 세션 바로 시작"), **on by default**,
  with a caption saying what is sent.
- A minute after the 5-hour session Pinch last saw has ended, when no newer one is known, Pinch runs the
  user's own `claude` once with Haiku and a one-word prompt. The minute is because the end is known to the
  second at best, and a message before the real reset lands in the ending session and starts nothing. The
  end is remembered even after `/usage` stops reporting the ended session (it shows none once it ended).
  Then it runs `/usage` (about a minute later, so Claude Code saves fresh numbers) to learn when the new
  session ends, and does it again at that reset.
- **Always**: also while nobody is at the Mac, the screen is locked or off. A sleeping Mac can't send; it
  sends right after waking.
- Only while Pinch tracks usage (the status line is installed): that is where it learns the reset times.

### When it does not send

- The setting is off, usage tracking is off, or `/usage` showed an account without a plan (API key).
- No session window was ever seen (API key accounts have none).
- The week is at 100% and hasn't reset (the message would be refused).
- It already sent for this ended session: the session's end is not after the last send, and less than
  5 hours have passed since it (the fallback when the `/usage` check after a send didn't bring the new window).
- A send failed (offline, logged out, timed out): it waits 1, 2, 4 … minutes after each failure, at most 30.
- One is already running.

### How it sends

`claude -p hi --model haiku --tools "" --system-prompt "Reply with one word." --no-session-persistence
--strict-mcp-config --settings {"disableAllHooks":true,"autoMemoryEnabled":false}`, with no prompt history
and no auto-update (`CLAUDE_CODE_SKIP_PROMPT_HISTORY=1`, `DISABLE_AUTOUPDATER=1`) and Claude Code's config
folder when it isn't the default: the same isolation as `/usage`, minus the guard model. Exit code 0 means
sent; the answer is ignored. Timeout 60 s.

`--safe-mode` would also skip CLAUDE.md, but older Claude Code versions don't know it and every send would
fail; not used.

## Approaches

- **The user's own `claude` (chosen).** It already runs for `/usage`, uses the user's login, and keeps
  Pinch's promise never to read Claude credentials.
- Calling the API directly: needs the Claude login, which the README promises Pinch never reads.
- Opening a terminal to run it: visible and noisy.

## README

The usage section says `/usage` "sends nothing to a model". That stays true of `/usage`; a new paragraph
says what the session start sends, when, that it uses a little of the plan, and where to turn it off. The
`/usage` run right after a send happens even while the screen is locked or nobody is at the Mac.

## Windows

This branch is Mac only. The rule is in NotifierCore with shared vectors (`kickoff`, `kickoffCommand` in
`testdata/vectors/usage.json`); the C# suite fails on them until the Windows port catches up, which is the
reminder. `docs/windows-catch-up.md` lists everything Mac-only since 1.0.1 for the Windows session, which
also does the release.

## Left to the builder

Names in code, the exact caption, where the toggle sits in Settings › Usage.
