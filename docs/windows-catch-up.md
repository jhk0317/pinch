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
