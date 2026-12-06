# Background Wait Alerts Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A session whose turn ends with a never-ending background task (a dev server) gets its "done" alert. Today it sits in "background wait" forever.

**Architecture:** The helper passes the ids of the running background tasks, not only their count. The store remembers the ids running at a session's last turn end. A `Stop` whose tasks were all running at the last turn end is done. A background wait with no event for 2 minutes is settled as done by the app's tick, quietly at launch. The rule lives in `NotifierCore`, is mirrored in `windows/src/Pinch.Core`, and is pinned by the shared vectors in `testdata/vectors` (Swift writes them; C# checks them).

**Tech Stack:** Swift 6, Swift Testing, C# (.NET 10, xUnit), shared JSON vectors.

**Spec:** `docs/superpowers/specs/2026-11-29-menubar-clawd-design.md` §3, "끝나지 않는 작업" (2026-12-07). Payload shape: `docs/verification.md` Q6 (`background_tasks` = array of `{id, type, status, description, command}`).

## Global Constraints

- Event field `background_task_ids`: array of strings, the `id` of each `background_tasks` entry, in order. `null`/absent when `background_tasks` is not an array or any entry has no string `id`. `background_task_count` stays as it is.
- Session field `backgroundTaskIDs: [String]?` (C# `BackgroundTaskIds`, JSON `backgroundTaskIDs`): the ids at the session's last `Stop`. Absent in old state files, which must still load.
- Settle delay: 120 s with no event (`lastEventAt`).
- At launch the settle runs with `quiet: !afterUpdate`, like the launch drain.
- Mac and C# give the same vector results. `swift test` and `dotnet test windows/Pinch.sln` both green.

## Review Focus

1. A test run in the background longer than 2 minutes: Pinch alerts "done" at 2 minutes; when Claude resumes, the line goes away silently (existing rule). → vector case in Task 2.
2. A turn that starts a new task while an old one runs (`{S}` → `{S,T}`): waits; after `T` ends and Claude resumes, the `Stop` with `{S}` alerts. → vector case in Task 2.
3. Old events without ids (older helper) and old state files without the session field: wait as before, the 2-minute rule still applies; state still loads. → vector case in Task 2; existing `state-v0.1.0.json` tests.
4. A `/loop` session (`session_crons`) with a carried-over server: stays "looping", no alert. → vector case in Task 2.
5. Many sessions restored in background wait at launch: they turn done quietly (badge, no jump storm). → vector case with `quiet` in Task 2; wiring read in Task 3.

---

### Task 1: The event carries the background task ids

**Files:**
- Modify: `Sources/NotifierCore/Events/HookEvent.swift`, `Sources/NotifierCore/Events/HookPayload.swift`
- Modify: `windows/src/Pinch.Core/Events/HookEvent.cs`, `windows/src/Pinch.Core/Events/HookPayload.cs`
- Test: `testdata/vectors/hook-payload.json` (new `make` cases), then `PINCH_UPDATE_VECTORS=1` for existing expectations
- Modify: `docs/event-schema.md` (new row)

**Interfaces:**
- Produces: `HookEvent.backgroundTaskIDs: [String]?` (CodingKey `background_task_ids`; init parameter `backgroundTaskIDs: [String]? = nil` after `backgroundTaskCount`); C# `HookEvent.BackgroundTaskIds` (`IReadOnlyList<string>?`, JSON `background_task_ids`).

- [ ] **Step 1: Failing vector cases** in `hook-payload.json`: `make` of a `Stop` payload with `background_tasks: [{"id":"bash_1","type":"shell","status":"running","description":"dev server","command":"npm run dev"}, {"id":"agent_2","type":"agent","status":"running"}]` → event has `background_task_count: 2`, `background_task_ids: ["bash_1","agent_2"]`; one with an entry lacking `id` → count 1, no `background_task_ids`.
- [ ] **Step 2:** `swift test --filter hookPayloadVectors`. Expected: FAIL on the two new cases.
- [ ] **Step 3: Implement** in Swift; `PINCH_UPDATE_VECTORS=1 swift test --filter Vector`; read `git diff testdata/vectors` (existing `Stop` cases gain `background_task_ids: []`, nothing else changes).
- [ ] **Step 4:** `swift test`. Expected: PASS. `dotnet test windows/Pinch.sln -c Release`. Expected: FAIL on the hook-payload vectors.
- [ ] **Step 5: Implement** in C#; `dotnet test`. Expected: PASS. Event-schema row.
- [ ] **Step 6: Commit** `feat(hook): events carry the ids of the running background tasks (Mac and C#)`

### Task 2: Store rule: carried-over tasks are done, a quiet wait settles after 2 minutes

**Files:**
- Modify: `Sources/NotifierCore/Sessions/Session.swift` (field), `Sources/NotifierCore/Sessions/SessionStore.swift` (`Stop`, new method)
- Modify: `windows/src/Pinch.Core/Sessions/Session.cs`, `windows/src/Pinch.Core/Sessions/SessionStore.cs`
- Test: `testdata/vectors/attention.json` (new scenarios), runners `Tests/NotifierCoreTests/VectorTests.swift` and `windows/tests/Pinch.Core.Tests/Vectors/AttentionVectorTests.cs` (new step `{"settleBackground": t, "quiet": bool}`)

**Interfaces:**
- Consumes: `HookEvent.backgroundTaskIDs` (Task 1).
- Produces: `SessionStore.settleBackgroundWaits(now: Date, after: TimeInterval = 120) -> [StoreEffect]` (each settled session: state `done`, `stateSince = now`, effect `.raise(sessionID:, kind: .done, at: now)`); C# `SettleBackgroundWaits(DateTimeOffset now, double after = 120)`.

- [ ] **Step 1: Failing scenarios** (prefs as in neighboring cases; times in Unix seconds):
  - `store: Stop with only last turn's background tasks alerts` — `UserPromptSubmit` 1000; `Stop` 1010 ids `["S"]` → backgroundWait, no command; `UserPromptSubmit` 1100; `Stop` 1110 ids `["S"]` → done, `jumpOut`.
  - `store: a background task started this turn still waits` — as above, second `Stop` ids `["S","T"]` → backgroundWait; self-resume `UserPromptSubmit` (`<task-notification>` prompt) 1200; `Stop` 1210 ids `["S"]` → done, `jumpOut`.
  - `store: Stop with a task count but no ids waits` — `Stop` count 1, no ids, twice → backgroundWait both times.
  - `store: a quiet background wait alerts after 2 minutes` — `Stop` 1010 ids `["T"]`; `settleBackground` 1129 → nothing; `settleBackground` 1130 → done, `jumpOut`; `PostToolUse` 1140 → working, line removed silently.
  - `store: a background wait settled at launch is quiet` — `settleBackground` 1500 with `quiet: true` → done, badge 1, no `jumpOut`.
  - `store: a loop with a carried-over task keeps looping` — `Stop` ids `["S"]` crons 1, then again → looping, no command.
- [ ] **Step 2:** `swift test --filter attentionVectors`. Expected: FAIL (unknown step, wrong states).
- [ ] **Step 3: Implement** in Swift: on `Stop`, keep the previous ids, store the new ones, and treat a non-empty set that is a subset of the previous one as no background task. Add `settleBackgroundWaits` (uses `lastEventAt`). Runner step `settleBackground`. `PINCH_UPDATE_VECTORS=1 swift test --filter Vector`; read the diff: only the new cases change.
- [ ] **Step 4:** `swift test`. Expected: PASS. `dotnet test`. Expected: FAIL on the new scenarios.
- [ ] **Step 5: Implement** in C# (rule, method, runner step). `dotnet test`. Expected: PASS.
- [ ] **Step 6: Commit** `fix(sessions): a turn that ends with only the background tasks of the last turn (a dev server) alerts as done, and a background wait quiet for 2 minutes alerts too (Mac and C#)`

### Task 3: Wire the settle into the app

**Files:**
- Modify: `Sources/NotifierApp/AppModel.swift` (`tick`, launch sequence)
- Modify: `docs/superpowers/handoffs/2026-12-06-windows.md` (one line: the Windows app calls `SettleBackgroundWaits` the same way)

- [ ] **Step 1:** In `tick`, every second: `commands += attention.handle(store.settleBackgroundWaits(now: now), prefs:, now:, sharing:, isLookingAt: lookingAt)` before `attention.tick`. At launch, right after the launch `drain(quiet:)`: the same with `quiet: !afterUpdate`, through `present`.
- [ ] **Step 2:** `swift build` (no new warnings), `swift test`. Expected: PASS.
- [ ] **Step 3:** Test copy: send `UserPromptSubmit`+`Stop` with `background_tasks` `[{"id":"S"}]`, then `UserPromptSubmit`+`Stop` with the same → the second jumps out. Then `UserPromptSubmit`+`Stop` with `[{"id":"S"},{"id":"T"}]` → background wait; about 2 minutes later it jumps out. Events through the test copy's own helper, terminal variables removed.
- [ ] **Step 4:** Handoff line.
- [ ] **Step 5: Commit** `fix(app): the tick settles background waits quiet for 2 minutes into done alerts; at launch they settle without a jump`
