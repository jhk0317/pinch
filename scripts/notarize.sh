#!/bin/bash
# Notarizes and staples an app or a DMG with an App Store Connect API key.
#   NOTARY_KEY_PATH=…/AuthKey_XXXX.p8 NOTARY_KEY_ID=XXXX NOTARY_ISSUER_ID=… scripts/notarize.sh build/Pinch.app
#   NOTARY_KEY_PATH=…/AuthKey_XXXX.p8 NOTARY_KEY_ID=XXXX NOTARY_ISSUER_ID=… scripts/notarize.sh build/Pinch-0.1.0.dmg
# An app is sent as a zip (notarytool doesn't take bundles) and the ticket is stapled to the app itself.
set -euo pipefail
TARGET="$1"
: "${NOTARY_KEY_PATH:?}" "${NOTARY_KEY_ID:?}" "${NOTARY_ISSUER_ID:?}"

submit() {
  /usr/bin/xcrun notarytool submit "$1" --key "$NOTARY_KEY_PATH" --key-id "$NOTARY_KEY_ID" \
    --issuer "$NOTARY_ISSUER_ID" --wait --timeout 30m
}

case "$TARGET" in
  *.app)
    ZIP="$(mktemp -d)/$(basename "$TARGET").zip"
    /usr/bin/ditto -c -k --keepParent "$TARGET" "$ZIP"
    submit "$ZIP"
    rm -f "$ZIP"
    /usr/bin/xcrun stapler staple "$TARGET"
    /usr/bin/xcrun stapler validate "$TARGET"
    /usr/sbin/spctl --assess --type execute -vv "$TARGET"
    ;;
  *.dmg)
    submit "$TARGET"
    /usr/bin/xcrun stapler staple "$TARGET"
    /usr/bin/xcrun stapler validate "$TARGET"
    /usr/sbin/spctl --assess --type open --context context:primary-signature -vv "$TARGET"
    ;;
  *)
    echo "usage: $0 <app or dmg>" >&2
    exit 2
    ;;
esac
