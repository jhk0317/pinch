# Windows catch-up

What the Mac app gained since 1.0.1, and where it is in the Windows app. `Config/app.env` keeps
`WINDOWS_RELEASE=true` only while the Windows app has everything the release ships, checked on Windows.

The Swift code is the reference (`testdata/vectors/README.md`).

## In the Windows app since 1.0.5 (PR #7)

1. **Sessions are named by their title** (Mac 1.0.2, issue #4): the last `custom-title` line of the transcript,
   read every prune pass (`AppModel.RefreshTitles`); a session is matched to its terminal tab on the uncut name.
   WSL sessions still keep their folder name.
2. **Settings › Alerts › Session name length** (Mac 1.0.2); the menu always uses the short length (1.0.3).
3. **A long name keeps the bubble beside Clawd** (Mac 1.0.3): `TaskbarGeometry.BubbleOrigin`/`MaxBubbleWidth`
   with 800 px of room on each side, `BubbleText.Fitted`.
4. **Clawd's jump starts where Clawd sits** (Mac 1.0.4): the Windows jump already starts from Clawd's own slot.
5. **Settings › Usage › Usage shown** (Mac 1.0.4): the taskbar uses `UsageDisplay.MenuBarItems`.

## Start the next session right away (Mac: branch `session-kickoff`)

- Core: `windows/src/Pinch.Core/Usage/SessionKickoff.cs` (`SessionKickoffPolicy`, `SessionKickoffCommand`),
  `AppPreferences.StartNextSession` (default true), `UsageCommandRunner.RunAsync(arguments:)`. The `kickoff` and
  `kickoffCommand` vectors in `usage.json` pass.
- App: `AppModel.PollUsage` checks every tick (also while idle or locked), `StartNextSession` sends, and `/usage`
  runs 65 s after a send. Settings › Usage has the toggle and caption, disabled while usage tracking is off.
  Through an npm `claude.cmd` the settings JSON goes through a file, as for `/usage`.
- Checked on Windows: `--tools ""` reaches `claude.exe` as an empty argument through .NET's `ArgumentList`
  (a real send answered in one word, exit 0), and a development copy whose saved session had ended sent once on
  its first tick, then refreshed `/usage`.
- Not checked yet: a send while the screen is locked, and after the PC wakes from sleep.

## A session without a title is named after Claude Code's own title (this branch)

- Seen: a CLI session shows `folder · aiTitle` (e.g. `jinho · openscience 프롬프트 및 하네스 설계 분석`) instead of
  the folder alone; a `custom-title` still wins. Spec: `docs/superpowers/specs/2026-12-11-ai-title-names-design.md`.
- Core: **not done**. Port `Session.aiTitle`, `SessionStore.setAITitle`, the `displayName` order and
  `TranscriptProbe.aiTitle`. The C# suite fails on the `aiTitle` cases and the `names` cases with an `aiTitle` step in
  `attention.json` until then.
- Left in the app: read the `ai-title` with the `custom-title` (item 1), every prune pass. In the menu, cut a name
  to end before the state column (Mac: `MenuRowText.fittedName`, used in `MenuBuilder.row`); the core function
  needs porting too.
- Check on Windows: a session is matched to its terminal tab on the uncut name; check a tab is still found when the
  name is `folder · aiTitle`.
