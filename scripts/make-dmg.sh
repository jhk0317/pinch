#!/bin/bash
# Packs $OUT_DIR/$APP_NAME.app into $OUT_DIR/$APP_NAME-$VERSION.dmg (drag-to-Applications layout)
# and signs the DMG when SIGN_IDENTITY is set. Run scripts/bundle.sh first.
set -euo pipefail
cd "$(dirname "$0")/.."
source Config/app.env
VERSION="${VERSION_OVERRIDE:-$VERSION}"
OUT_DIR="${OUT_DIR:-build}"
APP="$OUT_DIR/$APP_NAME.app"
DMG="$OUT_DIR/$APP_NAME-$VERSION.dmg"
[ -d "$APP" ] || { echo "missing $APP: run scripts/bundle.sh first" >&2; exit 1; }

STAGING="$(mktemp -d)"
trap 'rm -rf "$STAGING"' EXIT
cp -R "$APP" "$STAGING/"
ln -s /Applications "$STAGING/Applications"
rm -f "$DMG"
/usr/bin/hdiutil create -volname "$APP_NAME" -srcfolder "$STAGING" -fs HFS+ -format UDZO -ov "$DMG" >/dev/null

if [ -n "${SIGN_IDENTITY:-}" ] && [ "$SIGN_IDENTITY" != "-" ]; then
  /usr/bin/codesign --force --timestamp -s "$SIGN_IDENTITY" "$DMG"
fi
echo "$DMG"
