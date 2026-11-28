#!/bin/bash
# Builds build/$APP_NAME.app from the SwiftPM products and signs it.
#   scripts/bundle.sh                         ad-hoc signature (local use)
#   SIGN_IDENTITY="Developer ID Application: …" scripts/bundle.sh
set -euo pipefail
cd "$(dirname "$0")/.."
source Config/app.env

swift build -c release --product NotifierApp >/dev/null
swift build -c release --product notifier-hook >/dev/null
BIN="$(swift build -c release --show-bin-path)"

APP="build/$APP_NAME.app"
rm -rf "$APP"
mkdir -p "$APP/Contents/MacOS" "$APP/Contents/Helpers" "$APP/Contents/Resources"
cp "$BIN/NotifierApp" "$APP/Contents/MacOS/$APP_NAME"
cp "$BIN/notifier-hook" "$APP/Contents/Helpers/notifier-hook"
cp -R Resources/Skins Resources/Sounds Resources/*.lproj "$APP/Contents/Resources/"
sed -e "s/__APP_NAME__/$APP_NAME/g" -e "s/__BUNDLE_ID__/$BUNDLE_ID/g" -e "s/__VERSION__/$VERSION/g" \
  Resources/Info.plist.template > "$APP/Contents/Info.plist"
/usr/bin/plutil -lint "$APP/Contents/Info.plist" >/dev/null

IDENTITY="${SIGN_IDENTITY:--}"
TIMESTAMP="--timestamp=none"
[ "$IDENTITY" != "-" ] && TIMESTAMP="--timestamp"
/usr/bin/codesign --force --options runtime $TIMESTAMP -s "$IDENTITY" "$APP/Contents/Helpers/notifier-hook"
/usr/bin/codesign --force --options runtime $TIMESTAMP --entitlements Resources/Notifier.entitlements -s "$IDENTITY" "$APP"
/usr/bin/codesign --verify --deep --strict "$APP"
echo "$APP"
