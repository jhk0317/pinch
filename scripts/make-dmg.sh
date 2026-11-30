#!/bin/bash
# Packs $OUT_DIR/$APP_NAME.app into $OUT_DIR/$APP_NAME-$VERSION.dmg: the drag-to-Applications window
# with Clawd's background (Resources/DMG/background.tiff, drawn by tools/dmg/make-background.swift),
# laid out by dmgbuild (scripts/dmg-settings.py). Signs the DMG when SIGN_IDENTITY is set.
# Run scripts/bundle.sh first.
set -euo pipefail
cd "$(dirname "$0")/.."
source Config/app.env
VERSION="${VERSION_OVERRIDE:-$VERSION}"
OUT_DIR="${OUT_DIR:-build}"
APP="$OUT_DIR/$APP_NAME.app"
DMG="$OUT_DIR/$APP_NAME-$VERSION.dmg"
[ -d "$APP" ] || { echo "missing $APP: run scripts/bundle.sh first" >&2; exit 1; }

# dmgbuild, pinned and hash-checked, in a private venv made with the system Python (not Homebrew's
# or Anaconda's). Reinstalled whenever tools/dmg/requirements.txt changes.
VENV="build/.venv-dmg"
if ! cmp -s tools/dmg/requirements.txt "$VENV/requirements.txt" 2>/dev/null; then
  rm -rf "$VENV"
  /usr/bin/python3 -m venv "$VENV"
  "$VENV/bin/pip" install --quiet --disable-pip-version-check --require-hashes --no-deps -r tools/dmg/requirements.txt
  cp tools/dmg/requirements.txt "$VENV/requirements.txt"
fi

rm -f "$DMG"
"$VENV/bin/dmgbuild" -s scripts/dmg-settings.py -D app="$APP" "$APP_NAME" "$DMG" >/dev/null \
  2> >(grep -v 'is deprecated' >&2)

if [ -n "${SIGN_IDENTITY:-}" ] && [ "$SIGN_IDENTITY" != "-" ]; then
  /usr/bin/codesign --force --timestamp -s "$SIGN_IDENTITY" "$DMG"
fi
echo "$DMG"
