# Naming CLI sessions by Claude Code's own title (design, 2026-12-11)

## Why

The maintainer runs Claude Code in a terminal from `~`, and Pinch names that session `jinho`: the folder name, with
nothing about the work. 1.0.2 names a session by its title, but only by a `custom-title` record, which the Claude
desktop app and `/rename` write. A terminal session never gets one on its own. Of the maintainer's 45 most recent
transcripts, 1 has a `custom-title` and 44 have an `ai-title` (`{"type":"ai-title","aiTitle":"…"}`), Claude Code's own
summary of the session. 1.0.2 left `ai-title` out because it "would rename every CLI session"
(`docs/verification.md`); the maintainer now wants the CLI session's name to say what it is working on.

## What

A session's name, in order:

1. Its `custom-title`, alone, as today (Desktop title, `/rename`).
2. Otherwise, with an `ai-title`: `folder · aiTitle`, e.g. `jinho · openscience 프롬프트 및 하네스 설계 분석`.
3. Otherwise, as today: the folder name, plus the start of the last prompt when another session shares the folder.

The folder name stays, so a CLI session is still recognisable by its project. The cut (Settings › Alerts › Session
name length in the bubble, 20 characters in the menu) applies to the part after `·`, as it does to the prompt today.

When two sessions share a folder, the `ai-title` takes the prompt's place (the maintainer's call was the rule; this
detail is Claude's call): the prompt changes with every turn, the `ai-title` does not, so each session keeps one name.

## Seen in transcripts (2026-12-11, 40 CLI sessions with an `ai-title`)

- The first `ai-title` appears right after the first prompt (about 20–30 lines in). Before it, rule 3 names the session.
- Every session had a single distinct `aiTitle`; it is written again after each turn, and the last one was at most
  31 KB from the end of the file, inside the 64 KB tail Pinch already reads for `custom-title`.
- So the name describes the session's first task. A session that changes topic keeps it; `/rename` overrides it.
- Navigation on the Mac finds the terminal by tty, iTerm by session id, not by name: a longer name changes nothing there.

## Approaches

- **Keep the `ai-title` beside the `custom-title` (picked).** `Session.aiTitle`, `TranscriptProbe.aiTitle(tail:)`,
  `SessionStore.setAITitle`; `refreshTitles` reads both from the same tail; `displayName` applies the order above.
  Each record keeps its own meaning, and a `custom-title` that arrives later wins without bookkeeping.
- One probe returning "the best title" with a kind: fewer fields, but the store would have to know which kind it holds
  to decide between `title` and `folder · title`. Rejected as more tangled for no gain.
- Treating the `ai-title` as the last prompt: it would only show when sessions share a folder, and a new prompt would
  overwrite it. Rejected.

## Scope

- Mac core (`Session`, `SessionStore`, `TranscriptProbe`), `AppModel.refreshTitles`, vectors (`attention.json` names
  cases with an `aiTitle` step; `aiTitle` probe cases), README's naming paragraph, `docs/verification.md`.
- Not here: Windows (`windows/` untouched). `docs/windows-catch-up.md` gets the item; the branch's C# suite fails on
  the new vectors until the port. Windows matches a session to its terminal tab on the uncut name, so the port must
  check that a longer name still finds the tab.
- No new setting: everyone with CLI sessions sees the longer name. `/rename` remains the way to pick one's own.
