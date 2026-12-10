# Choosing the usage figure next to Clawd (design, 2026-12-10)

## Why

The menu bar shows the session (5-hour) percentage next to Clawd, and switches to the week's (`주 85%`) when the week
is further along its pace than the session (`UsageDisplay.menuBar`). The maintainer doesn't want Pinch to switch on its
own: they want to pick what shows.

## What

A new picker in Settings › Usage › Display, under "Next to Clawd": **Usage shown** (`표시할 사용량`).

| Choice | Menu bar |
|---|---|
| Session (`세션`) | `45%` |
| Weekly (`주간`) | `주 85%` |
| More urgent (`더 급한 쪽`), the default | today's rule: the session, or the week when it is further along its pace |
| Both (`둘 다`) | `45% · 주 85%`, each figure in its own pace color |

All four were the maintainer's pick. The default stays "More urgent", so nothing changes for anyone who doesn't touch it.

## Rules

- "When yellow or red" applies to each figure shown: with Session, the figure shows only while the session is yellow or
  red; with Both, only the windows that are yellow or red show (the week alone when only the week is). "More urgent"
  behaves as today.
- A window with no reading, or one that has reset, doesn't show. With Session or Weekly that leaves nothing; "More
  urgent" still falls back to the window there is, as today.
- "Off" hides everything, as today; the new picker is disabled then.
- While Clawd is out, the text turns clear and keeps its width (as today), for both figures.

## Approaches

- **A new choice next to the existing mode (picked).** `UsageMenuBarFigure` (`session`, `weekly`, `worse`, `both`)
  beside `UsageMenuBarMode`. `UsageDisplay.menuBarItems` returns the figures to show, in order (session first);
  `menuBar` stays as the "More urgent" rule for the Windows taskbar until Windows gets the picker.
- Folding it into `UsageMenuBarMode` (always-session, always-weekly, …): the two questions (when to show, which) would
  multiply into one long list. Rejected.
- Only Session/Weekly/More urgent: smaller, but the maintainer wanted Both too.

## Builder's calls

- Preferences key `usageMenuBarFigure`, decoded with a default, so older settings files still load.
- Shared vectors (`testdata/vectors/usage.json`, fn `menuBarItems`) cover every choice; Swift and the C# core both pass
  them. The Windows app keeps today's rule and gets the picker with the next Windows release (`WINDOWS_RELEASE` is off).
- English labels: "Usage shown": Session, Weekly, More urgent, Both. The separator in Both is ` · ` in the secondary
  label color.
- README's usage section mentions the picker.
