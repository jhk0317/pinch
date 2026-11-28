#!/bin/bash
# Dev helper: pipes a fake Claude Code hook payload through the built helper.
#   NOTIFIER_ROOT=/tmp/pinch-dev scripts/send-test-event.sh Stop s1 ~/Desktop/eeg-pipeline ['{"background_tasks":[{"id":"x"}]}']
# The optional JSON object is merged over the defaults.
set -euo pipefail
cd "$(dirname "$0")/.."
EVENT="$1"; SESSION="${2:-s1}"; CWD="${3:-$PWD}"; EXTRA="${4:-}"; [ -n "$EXTRA" ] || EXTRA="{}"
: "${NOTIFIER_ROOT:?set NOTIFIER_ROOT to the dev data root}"
HOOK="$(swift build -c release --show-bin-path)/notifier-hook"
[ -x "$HOOK" ] || swift build -c release --product notifier-hook >/dev/null
/usr/bin/python3 -I -c '
import json, sys
event, session, cwd, extra = sys.argv[1:5]
payload = {"session_id": session, "hook_event_name": event, "cwd": cwd,
           "prompt": "test prompt for " + session, "background_tasks": [], "session_crons": []}
payload.update(json.loads(extra))
print(json.dumps(payload))
' "$EVENT" "$SESSION" "$CWD" "$EXTRA" | NOTIFIER_ROOT="$NOTIFIER_ROOT" "$HOOK"
