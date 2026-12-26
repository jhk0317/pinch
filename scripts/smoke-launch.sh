#!/bin/bash
# Starts a copy of an app bundle against a throwaway data folder and settings file, and fails if it
# dies before it has set itself up, or if its updater refuses to start (a broken feed URL or key): a
# framework the loader refuses (a signing mistake) only shows at launch, and notarization doesn't
# catch it. The copy can't check for updates (Sparkle is told not
# to), so the bundle being tested is never touched, and Sparkle is given its first-launch flag so it
# writes nothing to the app's preferences (shared with an installed copy of the same bundle id).
#   scripts/smoke-launch.sh build/Pinch.app
set -euo pipefail
SCRATCH="$(mktemp -d)"
PID=""
trap '[ -n "$PID" ] && kill "$PID" 2>/dev/null; rm -rf "$SCRATCH"' EXIT
/usr/bin/ditto "$1" "$SCRATCH/$(basename "$1")"
APP="$SCRATCH/$(basename "$1")"
EXE="$APP/Contents/MacOS/$(/usr/libexec/PlistBuddy -c 'Print :CFBundleExecutable' "$APP/Contents/Info.plist")"
echo '{}' > "$SCRATCH/settings.json"

NOTIFIER_ROOT="$SCRATCH/root" NOTIFIER_CLAUDE_SETTINGS="$SCRATCH/settings.json" NOTIFIER_CODEX_HOME="$SCRATCH/codex" \
  "$EXE" -SUEnableAutomaticChecks NO -SUAutomaticallyUpdate NO -SUHasLaunchedBefore YES > "$SCRATCH/log" 2>&1 &
PID=$!
disown "$PID"
for _ in $(seq 1 20); do
  if ! kill -0 "$PID" 2>/dev/null; then
    echo "$1 quit while launching:" >&2
    cat "$SCRATCH/log" >&2
    exit 1
  fi
  # The app starts its updater, then copies its hook helper into the data folder.
  if [ -x "$SCRATCH/root/bin/notifier-hook" ]; then
    if grep -q "the updater could not start" "$SCRATCH/log"; then
      cat "$SCRATCH/log" >&2
      exit 1
    fi
    echo "$1 launches"
    exit 0
  fi
  sleep 0.5
done
echo "$1 did not finish launching in 10 seconds" >&2
cat "$SCRATCH/log" >&2
exit 1
