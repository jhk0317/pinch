# Naming CLI Sessions by Their ai-title Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A session without a `custom-title` is named `folder · aiTitle` from Claude Code's own `ai-title` record (Mac only).

**Architecture:** `Session` keeps an `aiTitle` beside `title`; `TranscriptProbe.aiTitle(tail:)` reads it from the same 64 KB tail as `customTitle`; `SessionStore.displayName` picks title, then `folder · aiTitle`, then today's rule. Shared vectors in `attention.json` pin the rule.

**Tech Stack:** Swift 6, Swift Testing, shared JSON vectors.

**Spec:** docs/superpowers/specs/2026-12-11-ai-title-names-design.md

## Global Constraints

- Branch `session-ai-title` (stacked on `session-kickoff`). No change under `windows/`.
- Record shape: `{"type":"ai-title","aiTitle":"…","sessionId":"…"}`; the last one in the tail whose flattened `aiTitle` is non-blank wins.
- Name order: `custom-title` alone → `"\(folderName) · \(PromptText.cut(aiTitle, to: maxLength))"` → today's folder / `folder · prompt` rule.
- The cut applies only after ` · `, at `maxLength` (bubble: the Settings length; menu: `SessionStore.menuNameLength`, 20).
- With a shared folder, an `ai-title` replaces the prompt; a session without one still shows `folder · prompt`.
- Dev runs: put `NOTIFIER_ROOT` / `NOTIFIER_CLAUDE_SETTINGS` in front of one command only, never `export`; quit only the dev copy you started, by PID.

## Review Focus

- A user message that quotes an `ai-title` record (this very feature's sessions do): must not become the title. → vector `aiTitle: a message that quotes an ai-title record is not one`.
- A rename after the ai-title is in place, or a Desktop session that has both: the `custom-title` wins, without the folder. → vector `names: a custom title wins over an ai-title, whichever came first`.
- A long Korean ai-title in the menu: cut at 20 characters after the folder, ending in "…". → vector `names: an ai-title is cut after the folder`.
- The tail starts mid-record (64 KB cut): a broken `ai-title` line is skipped. → vector `aiTitle: a record cut off by the tail is skipped`.
- A session with no `custom-title` must still pick up its `ai-title`: today's `refreshTitles` `guard`s on `customTitle` and `continue`s. → Task 2 Step 3 and the manual check.

---

### Task 1: The naming rule (core, vectors)

**Files:**
- Modify: `Sources/NotifierCore/Sessions/Session.swift` (property after `title`)
- Modify: `Sources/NotifierCore/Sessions/SessionStore.swift` (`setTitle` area ~190, `displayName` ~206, `TranscriptProbe.customTitle` ~243)
- Modify: `Tests/NotifierCoreTests/VectorTests.swift` (`names` steps ~288, ops ~299)
- Modify: `Tests/NotifierCoreTests/SessionStoreTests.swift` (naming section ~212)
- Modify: `testdata/vectors/attention.json`

**Interfaces:**
- Produces: `Session.aiTitle: String?`; `SessionStore.setAITitle(_ aiTitle: String, for id: String) -> Bool` (`@discardableResult`, `mutating`); `TranscriptProbe.aiTitle(tail: String) -> String?`.

- [ ] **Step 1: Add the vector cases**

With a throwaway Python script in the scratchpad (not the repo), insert into `attention.json` `cases`: the five `names` cases right after the last `names:` case, the six `aiTitle` cases right after the last `customTitle:` case. Events use the existing shape: `{"event": {"cwd": C, "event": "UserPromptSubmit", "origin": {"attended": true, "claude_pid": 100, "entrypoint": "cli"}, "prompt": P, "session_id": S, "ts": 1000, "v": 1}}`, written below as `UPS(S, C, P)`. A new step kind is `{"session": S, "aiTitle": T}`. Tails below are shown unescaped, one line per record, joined with `\n` (`\r\n` where noted), ending in a line break.

`fn: "names"`:

| name | prefs | steps | expected |
|---|---|---|---|
| `names: an ai-title names the session after its folder` | `{}` | `UPS(a, /Users/jinho, look at the harness)`, aiTitle a `openscience 프롬프트 및 하네스 설계 분석` | `{"a": "jinho · openscience 프롬프트 및 하네스 설계 분석"}` |
| `names: an ai-title is cut after the folder` | `{"nameLength": "short"}` | same | `{"a": "jinho · openscience 프롬프트 및 하…"}` |
| `names: a custom title wins over an ai-title, whichever came first` | `{}` | `UPS(a, /a/api, fix login)`, `UPS(b, /b/web, write docs)`, aiTitle a `Fix the login flow`, title a `Login bug`, title b `Docs`, aiTitle b `Write the docs` | `{"a": "Login bug", "b": "Docs"}` |
| `names: with a shared folder, an ai-title takes the prompt's place` | `{}` | `UPS(a, /a/api, fix login)`, `UPS(b, /b/api, write docs)`, aiTitle a `Login bug fix` | `{"a": "api · Login bug fix", "b": "api · write docs"}` |
| `names: an empty ai-title is ignored and a newer one replaces the old` | `{}` | `UPS(a, /a/api, fix login)`, `UPS(b, /b/web, write docs)`, aiTitle a `"  Login \n bug  "`, aiTitle a `" "`, aiTitle b `Old`, aiTitle b `New` | `{"a": "api · Login bug", "b": "web · New"}` |

`fn: "aiTitle"`, input `{"fn": "aiTitle", "tail": …}`:

| name | tail lines | expected |
|---|---|---|
| `aiTitle: the last ai-title record` | `{"type":"ai-title","aiTitle":"Old title","sessionId":"s"}`, `{"type":"user","message":{"role":"user","content":"fix login"}}`, `{"type":"ai-title","aiTitle":"Login bug","sessionId":"s"}`, `{"type":"custom-title","customTitle":"Renamed","sessionId":"s"}`, `{"type":"assistant","message":{"role":"assistant","content":[{"type":"text","text":"Done."}]}}` | `"Login bug"` |
| `aiTitle: no record` | the user line, `{"type":"custom-title","customTitle":"Renamed","sessionId":"s"}`, the assistant line | `null` |
| `aiTitle: an empty title is skipped` | `{"type":"ai-title","aiTitle":"Login bug","sessionId":"s"}`, the user line, `{"type":"ai-title","aiTitle":"  ","sessionId":"s"}` | `"Login bug"` |
| `aiTitle: a record cut off by the tail is skipped` | `pe":"ai-title","aiTitle":"Cut off","sessionId":"s"}`, the user line | `null` |
| `aiTitle: a message that quotes an ai-title record is not one` | `{"type":"ai-title","aiTitle":"Login bug","sessionId":"s"}`, a user line whose `content` is the text `look at {"type":"ai-title","aiTitle":"Fake"}` (JSON-escaped inside the line) | `"Login bug"` |
| `aiTitle: windows line ends` | the user line, `{"type":"ai-title","aiTitle":"Login bug","sessionId":"s"}`, the assistant line, joined with `\r\n` | `"Login bug"` |

- [ ] **Step 2: Teach the vector runner the new step and op**

In `VectorTests.swift`'s `names` op, after the `title` branch: a step with `aiTitle` (String) and `session` calls `store.setAITitle(aiTitle, for: id)`. Add `case "aiTitle": return TranscriptProbe.aiTitle(tail: input["tail"] as? String ?? "") ?? NSNull()` next to `customTitle`.

- [ ] **Step 3: Write the unit test for `setAITitle`'s result**

In `SessionStoreTests.swift`, naming section:

```swift
@Test func setAITitleReportsAChange() {
    var s = SessionStore()
    _ = s.apply(ev("UserPromptSubmit", cwd: "/a/api", prompt: "fix login"), waitingGrace: grace)
    #expect(s.setAITitle("Login bug", for: "s1"))
    #expect(!s.setAITitle(" Login  bug ", for: "s1"))   // same once flattened
    #expect(!s.setAITitle("  ", for: "s1"))
    #expect(!s.setAITitle("Login bug", for: "nobody"))
    #expect(s.displayName(for: "s1") == "api · Login bug")
}
```

- [ ] **Step 4: Run the tests to see them fail**

Run: `swift test --filter 'attentionVectors|setAITitleReportsAChange'`
Expected: does not compile (`setAITitle`, `TranscriptProbe.aiTitle` missing).

- [ ] **Step 5: Implement**

- `Session.aiTitle: String?` after `title`, doc comment: Claude Code's own title for the session (`ai-title`); names it as `folder · aiTitle` when there is no `title`. Synthesized `Codable` decodes old `state.json` without it as `nil`.
- `setAITitle`: same shape as `setTitle` (flatten with `PromptText.flat`, ignore blank, unknown session or same value → `false`).
- `displayName`: after the `title` line, `if let aiTitle = session.aiTitle { return "\(session.folderName) · \(PromptText.cut(aiTitle, to: maxLength))" }`. Update its doc comment to the three-step order.
- `TranscriptProbe.aiTitle(tail:)`: the last record with `type == "ai-title"` and a non-blank flattened `aiTitle`. Share one private helper with `customTitle` (record type, field name) rather than copying the loop.

- [ ] **Step 6: Run the tests to see them pass**

Run: `swift test`
Expected: all pass.

- [ ] **Step 7: Normalize the vector file and read the diff**

Run: `PINCH_UPDATE_VECTORS=1 swift test --filter attentionVectors && git diff --stat testdata/vectors && git diff testdata/vectors | grep '^-' | grep -v '^---' | head`
Expected: only `attention.json` changed, and no removed lines: the rewrite only reformats the inserted cases, it changes no `expected` value.

- [ ] **Step 8: Commit**

```bash
git add Sources/NotifierCore/Sessions Tests/NotifierCoreTests testdata/vectors/attention.json
git commit -m "feat(sessions): a session without a title is named folder · its ai-title (core, vectors)"
```

### Task 2: Read the ai-title in the app; README and notes

**Files:**
- Modify: `Sources/NotifierApp/AppModel.swift:249-258` (`refreshTitles`)
- Modify: `README.md:61-63` (naming paragraph), `README.md:161-163` (what the app reads and keeps)
- Modify: `docs/verification.md:56` and the "Applied in code" list below it
- Modify: `docs/windows-catch-up.md` (new item 7)

**Interfaces:**
- Consumes: `TranscriptProbe.aiTitle(tail:)`, `SessionStore.setAITitle(_:for:)` from Task 1.

- [ ] **Step 1: Read both titles in `refreshTitles`**

Keep the `guard` on path and tail only; then `customTitle` → `setTitle` and `aiTitle` → `setAITitle`, either one that returns `true` sets `renamed`. Update the doc comment (the Desktop app's name, `/rename`, or Claude Code's own title).

- [ ] **Step 2: Build**

Run: `swift build`
Expected: builds without warnings in `AppModel.swift`.

- [ ] **Step 3: Check it in a dev copy**

Build a dev copy with its own bundle id (`BUNDLE_ID_OVERRIDE=…dev ARCHS=arm64 OUT_DIR=<scratchpad>/build scripts/bundle.sh`), launch it with a scratch `NOTIFIER_ROOT` and `NOTIFIER_CLAUDE_SETTINGS` given to that one command (README › Development). Write a scratch transcript with one user line and `{"type":"ai-title","aiTitle":"openscience 프롬프트 및 하네스 설계 분석","sessionId":"s1"}`, then send `UserPromptSubmit` and `Stop` for `s1` with cwd `~` and `{"transcript_path": "<that file>"}` through `scripts/send-test-event.sh` (scratch `NOTIFIER_ROOT` in front of each command). Expected: the bubble reads `jinho · openscience 프롬프트 및 하네스 설계 분석`, and the menu row `jinho · openscience 프롬프트 및 하…`. Then add a `custom-title` line `Renamed`, send `Stop` again: the name becomes `Renamed`. Quit the dev copy by its PID; leave `/Applications/Pinch.app` alone.

- [ ] **Step 4: README**

Naming paragraph (replaces "The name is … tells them apart."):

> The name is the session's title when it has one (the name the Claude desktop app shows, or one you set with `/rename`). Otherwise it is the folder name followed by the title Claude Code gives the session after its first prompt, like `api · Fix the login redirect`. Before that title exists, the folder name alone, and when two such sessions run in the same folder, the start of each one's last prompt tells them apart.

Privacy paragraph: "to find the session's title" → "to find the session's titles"; "It keeps each session's title" → "It keeps each session's titles".

- [ ] **Step 5: `docs/verification.md`**

Replace line 56 with: `{"type":"ai-title","aiTitle":"…"}` lines are Claude Code's own summary. 1.0.2 left them out ("they would rename every CLI session"); since 2026-12-11 a session without a `custom-title` is named `folder · aiTitle` (spec `2026-12-11-ai-title-names-design.md`). Add under "Applied in code": `TranscriptProbe.aiTitle` reads the last non-blank `ai-title` from the same tail at the same times; seen in 40 CLI transcripts, it appears right after the first prompt, has one value per session, and its last copy was at most 31 KB from the end.

- [ ] **Step 6: `docs/windows-catch-up.md` item 7**

```markdown
## 7. A session without a title is named after Claude Code's own title (this branch)

- Seen: a CLI session shows `folder · aiTitle` (e.g. `jinho · openscience 프롬프트 및 하네스 설계 분석`) instead of
  the folder alone; a `custom-title` still wins. Spec: `docs/superpowers/specs/2026-12-11-ai-title-names-design.md`.
- Core: **not done**. Port `Session.aiTitle`, `SessionStore.setAITitle`, the `displayName` order and
  `TranscriptProbe.aiTitle`. The C# suite fails on the `aiTitle` cases and the `names` cases with an `aiTitle` step in
  `attention.json` until then.
- Left in the app: read the `ai-title` with the `custom-title` (item 1), every prune pass.
- Check on Windows: a session is matched to its terminal tab on the uncut name; check a tab is still found when the
  name is `folder · aiTitle`.
```

- [ ] **Step 7: Commit**

```bash
git add Sources/NotifierApp/AppModel.swift README.md docs/verification.md docs/windows-catch-up.md
git commit -m "feat(sessions): read Claude Code's own title for sessions without one (app, README, Windows catch-up)"
```
