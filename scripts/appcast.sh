#!/bin/bash
# Writes $OUT_DIR/appcast.xml, the update feed Sparkle reads (spec §5.10), for
# $OUT_DIR/$APP_NAME-$VERSION.dmg. The DMG and the feed are signed with the EdDSA private key from
# SPARKLE_PRIVATE_KEY, passed on standard input so it never touches the disk. Refuses a key whose
# public half is not SUPublicEDKey: installed copies would reject everything it signs.
#   SPARKLE_PRIVATE_KEY=… scripts/appcast.sh                        after scripts/make-dmg.sh (+ notarize)
#   DOWNLOAD_URL_PREFIX=http://127.0.0.1:8000/ SPARKLE_PUBLIC_KEY_OVERRIDE=… SPARKLE_PRIVATE_KEY=… scripts/appcast.sh
#                                                                   a local test feed
#   WINDOWS_INSTALLER=build/win/Pinch-$VERSION-setup.exe SPARKLE_PRIVATE_KEY=… scripts/appcast.sh
#                                                                   also offer the Windows installer (Windows spec §5.8)
# With WINDOWS_INSTALLER (a path relative to the repository, like OUT_DIR), the installer is signed with the same key
# and gets its own item with sparkle:os="windows" after the macOS item (scripts/appcast-add-windows.py); the Mac's
# Sparkle skips that item, Pinch for Windows takes only it. The feed is then signed again and verified.
set -euo pipefail
cd "$(dirname "$0")/.."
source Config/app.env
VERSION="${VERSION_OVERRIDE:-$VERSION}"
OUT_DIR="$(cd "${OUT_DIR:-build}" && pwd)"
SPARKLE_PUBLIC_KEY="${SPARKLE_PUBLIC_KEY_OVERRIDE:-$SPARKLE_PUBLIC_KEY}"
DMG="$OUT_DIR/$APP_NAME-$VERSION.dmg"
REPO_URL="${FEED_URL%/releases/*}"
PREFIX="${DOWNLOAD_URL_PREFIX:-$REPO_URL/releases/download/v$VERSION/}"
: "${SPARKLE_PRIVATE_KEY:?set SPARKLE_PRIVATE_KEY to the EdDSA private key (docs/RELEASING.md)}"
[ -f "$DMG" ] || { echo "missing $DMG: run scripts/make-dmg.sh first" >&2; exit 1; }
WINDOWS_INSTALLER="${WINDOWS_INSTALLER:-}"
if [ -n "$WINDOWS_INSTALLER" ]; then
  [ -f "$WINDOWS_INSTALLER" ] || { echo "missing $WINDOWS_INSTALLER" >&2; exit 1; }
  if [ "$(basename "$WINDOWS_INSTALLER")" != "$APP_NAME-$VERSION-setup.exe" ]; then
    echo "WINDOWS_INSTALLER must be $APP_NAME-$VERSION-setup.exe, got $(basename "$WINDOWS_INSTALLER")" >&2
    exit 1
  fi
fi

if [ "$(printf '%s' "$SPARKLE_PRIVATE_KEY" | swift tools/sparkle/key.swift)" != "$SPARKLE_PUBLIC_KEY" ]; then
  echo "SPARKLE_PRIVATE_KEY does not match SPARKLE_PUBLIC_KEY ($SPARKLE_PUBLIC_KEY)" >&2
  exit 1
fi

TOOLS=".build/artifacts/sparkle/Sparkle/bin"
[ -x "$TOOLS/generate_appcast" ] || swift package resolve >/dev/null

# One update per feed: Sparkle only needs the newest, and old DMGs stay on their release pages.
WORK="$(mktemp -d)"
trap 'rm -rf "$WORK"' EXIT
cp "$DMG" "$WORK/"
rm -f "$OUT_DIR/appcast.xml"
printf '%s' "$SPARKLE_PRIVATE_KEY" | "$TOOLS/generate_appcast" --ed-key-file - \
  --download-url-prefix "$PREFIX" --link "$REPO_URL" --full-release-notes-url "$REPO_URL/releases" \
  --maximum-deltas 0 --disable-signing-warning -o "$OUT_DIR/appcast.xml" "$WORK" >/dev/null

# The feed must offer this DMG, signed, at the URL it will be published at.
FEED="$OUT_DIR/appcast.xml"
grep -q "<sparkle:version>$VERSION</sparkle:version>" "$FEED"
grep -q "url=\"$PREFIX$APP_NAME-$VERSION.dmg\"" "$FEED"
grep -q 'sparkle:edSignature=' "$FEED"
grep -q 'sparkle-signatures' "$FEED"

if [ -n "$WINDOWS_INSTALLER" ]; then
  cp "$FEED" "$WORK/mac-only.xml"
  # sign_update prints: sparkle:edSignature="…" length="…"
  SIGNED="$(printf '%s' "$SPARKLE_PRIVATE_KEY" | "$TOOLS/sign_update" --ed-key-file - "$WINDOWS_INSTALLER")"
  SIGNATURE="$(printf '%s' "$SIGNED" | sed -n 's/.*sparkle:edSignature="\([^"]*\)".*/\1/p')"
  LENGTH="$(printf '%s' "$SIGNED" | sed -n 's/.* length="\([0-9]*\)".*/\1/p')"
  if [ -z "$SIGNATURE" ] || [ "$LENGTH" != "$(wc -c < "$WINDOWS_INSTALLER" | tr -d ' ')" ]; then
    echo "sign_update gave no signature or the wrong length for $WINDOWS_INSTALLER" >&2
    exit 1
  fi
  python3 scripts/appcast-add-windows.py "$FEED" "$VERSION" "$PREFIX$APP_NAME-$VERSION-setup.exe" "$LENGTH" "$SIGNATURE" \
    "$(LC_ALL=C date -u '+%a, %d %b %Y %H:%M:%S +0000')"
  # The feed's signature covers everything before it, so it is made again (stdin: the key, as above).
  printf '%s' "$SPARKLE_PRIVATE_KEY" | "$TOOLS/sign_update" --ed-key-file - --disable-signing-warning "$FEED" >/dev/null
  printf '%s' "$SPARKLE_PRIVATE_KEY" | "$TOOLS/sign_update" --verify --ed-key-file - "$FEED" >/dev/null

  # The macOS item is first and exactly what generate_appcast wrote; the Windows item follows, signed.
  HEAD_LINES=$(( $(grep -n '</channel>' "$WORK/mac-only.xml" | cut -d: -f1) - 1 ))
  cmp -s <(head -n "$HEAD_LINES" "$WORK/mac-only.xml") <(head -n "$HEAD_LINES" "$FEED") \
    || { echo "the macOS part of $FEED changed" >&2; exit 1; }
  [ "$(grep -c '<item>' "$FEED")" = 2 ]
  [ "$(grep -n 'sparkle:os="windows"' "$FEED" | cut -d: -f1)" -gt "$HEAD_LINES" ]
  grep -q "url=\"$PREFIX$APP_NAME-$VERSION-setup.exe\" length=\"$LENGTH\" type=\"application/octet-stream\" sparkle:os=\"windows\" sparkle:edSignature=\"$SIGNATURE\"" "$FEED"
  grep -q 'sparkle-signatures' "$FEED"
fi
echo "$FEED"
