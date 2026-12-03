#!/bin/bash
# Builds $OUT_DIR/$APP_NAME.app (universal: Apple silicon + Intel) and signs it.
#   scripts/bundle.sh                                   ad-hoc signature (local use, CI)
#   SIGN_IDENTITY="Developer ID Application: …" scripts/bundle.sh   release signature
#   OUT_DIR=build/release scripts/bundle.sh             build somewhere else
#   ARCHS="arm64" scripts/bundle.sh                     faster single-arch build
# Only a signed build with the release bundle id gets the update feed. Any other build (a dev copy
# with BUNDLE_ID_OVERRIDE, or an ad-hoc build from source) has no updater, so it never replaces itself
# with a release, unless FEED_URL_OVERRIDE gives it a test feed (SPARKLE_PUBLIC_KEY_OVERRIDE goes with it).
set -euo pipefail
cd "$(dirname "$0")/.."
source Config/app.env
RELEASE_BUNDLE_ID="$BUNDLE_ID"
BUNDLE_ID="${BUNDLE_ID_OVERRIDE:-$BUNDLE_ID}"
FEED_URL="${FEED_URL_OVERRIDE:-$FEED_URL}"
SPARKLE_PUBLIC_KEY="${SPARKLE_PUBLIC_KEY_OVERRIDE:-$SPARKLE_PUBLIC_KEY}"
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
mkdir -p "$APP/Contents/MacOS" "$APP/Contents/Helpers" "$APP/Contents/Resources" "$APP/Contents/Frameworks"
cp "$BIN/NotifierApp" "$APP/Contents/MacOS/$APP_NAME"
# Sparkle loads from the app's Frameworks folder. Rpaths into this machine's Xcode are dropped: nothing
# on a user's Mac lives there (every other library comes from /usr/lib/swift).
/usr/bin/install_name_tool -add_rpath @executable_path/../Frameworks "$APP/Contents/MacOS/$APP_NAME"
/usr/bin/otool -l "$APP/Contents/MacOS/$APP_NAME" | awk '$1 == "path" && $2 ~ /^\/Applications\// {print $2}' | sort -u |
  while read -r rpath; do /usr/bin/install_name_tool -delete_rpath "$rpath" "$APP/Contents/MacOS/$APP_NAME"; done
# Sparkle, copied with ditto so the framework's symlinks survive. Its XPC services are for sandboxed
# apps only, and the headers are for building against it.
SPARKLE="$APP/Contents/Frameworks/Sparkle.framework"
/usr/bin/ditto "$BIN/Sparkle.framework" "$SPARKLE"
rm -rf "$SPARKLE"/{XPCServices,Headers,PrivateHeaders,Modules} "$SPARKLE"/Versions/B/{XPCServices,Headers,PrivateHeaders,Modules}
cp "$BIN/notifier-hook" "$APP/Contents/Helpers/notifier-hook"
cp -R Resources/Skins Resources/Sounds Resources/*.lproj Resources/AppIcon.icns "$APP/Contents/Resources/"
sed -e "s/__APP_NAME__/$APP_NAME/g" -e "s/__BUNDLE_ID__/$BUNDLE_ID/g" -e "s/__VERSION__/$VERSION/g" \
  -e "s|__FEED_URL__|$FEED_URL|g" -e "s|__SPARKLE_PUBLIC_KEY__|$SPARKLE_PUBLIC_KEY|g" \
  Resources/Info.plist.template > "$APP/Contents/Info.plist"
/usr/bin/plutil -lint "$APP/Contents/Info.plist" >/dev/null
[ -n "$FEED_URL" ] && [ -n "$SPARKLE_PUBLIC_KEY" ] || { echo "FEED_URL and SPARKLE_PUBLIC_KEY must be set in Config/app.env" >&2; exit 1; }
if [ -z "${FEED_URL_OVERRIDE:-}" ] && { [ "$BUNDLE_ID" != "$RELEASE_BUNDLE_ID" ] || [ "${SIGN_IDENTITY:--}" = "-" ]; }; then
  /usr/libexec/PlistBuddy -c "Delete :SUFeedURL" "$APP/Contents/Info.plist"
fi

# The hardened runtime (required for notarization) only goes with a real identity: its library
# validation refuses to load Sparkle into an ad-hoc signed app, which has no Team ID.
IDENTITY="${SIGN_IDENTITY:--}"
FLAGS=(--force --timestamp=none)
[ "$IDENTITY" != "-" ] && FLAGS=(--force --timestamp --options runtime)
# Inside out: Sparkle's helpers, the framework, our hook helper, then the app.
for code in "$SPARKLE/Versions/B/Autoupdate" "$SPARKLE/Versions/B/Updater.app" "$SPARKLE" "$APP/Contents/Helpers/notifier-hook"; do
  /usr/bin/codesign "${FLAGS[@]}" -s "$IDENTITY" "$code"
done
/usr/bin/codesign "${FLAGS[@]}" --entitlements Resources/Notifier.entitlements -s "$IDENTITY" "$APP"
/usr/bin/codesign --verify --deep --strict "$APP"
echo "$APP"
