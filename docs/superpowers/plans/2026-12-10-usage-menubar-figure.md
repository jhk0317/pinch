# Usage Figure Next to Clawd Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Let the user pick which usage figure shows next to Clawd in the menu bar: Session, Weekly, More urgent (today's rule, default) or Both.

**Architecture:** A new `UsageMenuBarFigure` preference beside `UsageMenuBarMode`. `UsageDisplay.menuBarItems` (Swift and C# core, same shared vectors) returns the figures to show, in order; the Mac status item draws them. `UsageDisplay.menuBar` stays for the Windows taskbar.

**Tech Stack:** Swift 6 / AppKit / SwiftUI (Mac), C# .NET 10 (Windows core), shared JSON vectors.

**Spec:** `docs/superpowers/specs/2026-12-10-usage-menubar-figure-design.md`

## Global Constraints

- Choices and raw values: `session`, `weekly`, `worse`, `both`; default `worse`.
- Preferences key `usageMenuBarFigure`; a settings file without it decodes to `worse`.
- Labels — en: "Usage shown": "Session", "Weekly", "More urgent", "Both"; ko: "표시할 사용량": "세션", "주간", "더 급한 쪽", "둘 다".
- Both: `45% · 주 85%`, separator ` · ` in the secondary label color, each figure in its own pace color.
- The Windows app keeps today's rule (`UsageDisplay.menuBar`); no Windows UI in this change.

## Review Focus

- Both, with "When yellow or red", when only the week is yellow: only `주 85%` shows (no stray separator).
- Session chosen but the session window has reset or is missing: nothing shows (not the week).
- More urgent: identical output to `menuBar` for every existing `menuBar` vector.
- Clawd out (hidden): both figures go clear and the item keeps its width.
- Accessibility label reads every figure shown.

---

### Task 1: Core rule and preference (Swift + C#, shared vectors)

**Files:**
- Modify: `Sources/NotifierCore/Usage/Usage.swift`, `Sources/NotifierCore/Attention/Preferences.swift`
- Modify: `windows/src/Pinch.Core/Usage/Usage.cs`, `windows/src/Pinch.Core/Attention/Preferences.cs`
- Test: `testdata/vectors/usage.json`, `Tests/NotifierCoreTests/VectorTests.swift`, `Tests/NotifierCoreTests/PreferencesTests.swift`, `windows/tests/Pinch.Core.Tests/Vectors/UsageVectorTests.cs`, `windows/tests/Pinch.Core.Tests/PreferencesTests.cs`

**Interfaces:**
- Produces: `public enum UsageMenuBarFigure: String, Codable, Sendable, CaseIterable { case session, weekly, worse, both }`;
  `public typealias UsageMenuBarItem = (weekly: Bool, percent: Int, pace: UsagePaceStatus)`;
  `UsageDisplay.menuBarItems(_ reading: UsageReading?, mode: UsageMenuBarMode, figure: UsageMenuBarFigure, now: Date) -> [UsageMenuBarItem]` (session first; empty when nothing shows);
  `AppPreferences.usageMenuBarFigure: UsageMenuBarFigure = .worse`.
  C#: `enum UsageMenuBarFigure { Session, Weekly, Worse, Both }` (CamelEnum), `UsageDisplay.MenuBarItems(UsageReading?, UsageMenuBarMode, UsageMenuBarFigure, DateTimeOffset) -> IReadOnlyList<(bool Weekly, int Percent, UsagePaceStatus Pace)>`, `AppPreferences.UsageMenuBarFigure`.

- [ ] **Step 1: Vectors.** Add `fn: "menuBarItems"` cases (input as `menuBar` plus `figure`; expected a list of `{weekly, percent, pace}`):
  session-calm + week-over at `always` → session `[s]`, weekly `[w]`, worse `[w]`, both `[s, w]`;
  same at `whenWarning` → session `[]`, weekly `[w]`, worse `[w]`, both `[w]`;
  session reset (resetsAt ≤ now) + week calm, `always` → session `[]`, worse `[w]`, both `[w]`;
  no weekly window, `always` → weekly `[]`, both `[s]`; `off` → `[]` for every figure.
  Add a Swift test that runs every existing `menuBar` vector through `menuBarItems(figure: .worse)` and expects the same single entry (or `[]` for null).
- [ ] **Step 2: Preference tests.** Swift `usageSettingsDefaultForPeopleUpdatingFromOlderVersions` also expects `p.usageMenuBarFigure == .worse`; `usageSettingsRoundTrip` sets `.both` and expects it back. Same two in C#.
- [ ] **Step 3: Run** `swift test` and `dotnet test windows/tests/Pinch.Core.Tests` → the new cases fail (missing symbols / unknown fn), nothing else new.
- [ ] **Step 4: Implement** the enum, preference (decodeIfPresent default), and `menuBarItems`: `worse` = `menuBar`'s result as a list; `session`/`weekly` = that window's entry if it has a pace; `both` = each window's entry; then with `whenWarning` keep only entries with pace ≥ `.near`. Same in C#. Vector dispatch for `menuBarItems` in both test suites.
- [ ] **Step 5: Run** both suites → all pass (C#: only the 5 known macOS-only failures).
- [ ] **Step 6: Commit** `feat(usage): choose the figure next to Clawd (core, vectors)`.

### Task 2: Mac menu bar and Settings

**Files:**
- Modify: `Sources/NotifierApp/StatusItemController.swift`, `Sources/NotifierApp/AppModel.swift:408`, `Sources/NotifierApp/Settings/UsageSettings.swift`, `Resources/{en,ko}.lproj/Localizable.strings`, `README.md`

**Interfaces:**
- Consumes: `UsageDisplay.menuBarItems`, `AppPreferences.usageMenuBarFigure`.
- Produces: `StatusItemController.setUsage(_ items: [UsageMenuBarItem])`.

- [ ] **Step 1:** `setUsage` takes `[UsageMenuBarItem]` (empty = image only); `updateTitle` joins the figures with ` · ` (secondary color; clear while hidden), each in `UsageMenuView.textNSColor(pace)`; `usageDescription` reads every figure. AppModel passes `menuBarItems(..., figure: preferences.usageMenuBarFigure, ...)`.
- [ ] **Step 2:** Settings › Usage › Display: picker `settings.usage.menuBarFigure` with the four choices (`settings.usage.menuBarFigure.session|weekly|worse|both`), under "Next to Clawd", disabled while that is Off. Strings per Global Constraints. README's usage paragraph mentions it.
- [ ] **Step 3:** `swift build` clean; run a QA copy (scratch data folder, separate bundle id) with a usage reading where the week is over its pace, switch the picker through all four, read the status item title from the debug log or accessibility label.
- [ ] **Step 4: Commit** `feat(usage): Settings › Usage shown picks Session, Weekly, More urgent or Both`.
