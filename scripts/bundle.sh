#!/bin/bash
# Builds $OUT_DIR/$APP_NAME.app (universal: Apple silicon + Intel) and signs it.
#   scripts/bundle.sh                                   ad-hoc signature (local use, CI)
#   SIGN_IDENTITY="Developer ID Application: …" scripts/bundle.sh   release signature
#   OUT_DIR=build/release scripts/bundle.sh             build somewhere else
#   ARCHS="arm64" scripts/bundle.sh                     faster single-arch build
set -euo pipefail
cd "$(dirname "$0")/.."
source Config/app.env
BUNDLE_ID="${BUNDLE_ID_OVERRIDE:-$BUNDLE_ID}"
VERSION="${VERSION_OVERRIDE:-$VERSION}"
OUT_DIR="${OUT_DIR:-build}"
ARCHS="${ARCHS:-arm64 x86_64}"

ARCH_FLAGS=()
for arch in $ARCHS; do ARCH_FLAGS+=(--arch "$arch"); done
swift build -c release "${ARCH_FLAGS[@]}" --product NotifierApp >/dev/null
swift build -c release "${ARCH_FLAGS[@]}" --product notifier-hook >/dev/null
BIN="$(swift build -c release "${ARCH_FLAGS[@]}" --show-bin-path)"

APP="$OUT_DIR/$APP_NAME.app"
rm -rf "$APP"
mkdir -p "$APP/Contents/MacOS" "$APP/Contents/Helpers" "$APP/Contents/Resources"
cp "$BIN/NotifierApp" "$APP/Contents/MacOS/$APP_NAME"
cp "$BIN/notifier-hook" "$APP/Contents/Helpers/notifier-hook"
cp -R Resources/Skins Resources/Sounds Resources/*.lproj Resources/AppIcon.icns "$APP/Contents/Resources/"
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
