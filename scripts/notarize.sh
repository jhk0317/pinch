#!/bin/bash
# Notarizes and staples a DMG with an App Store Connect API key.
#   NOTARY_KEY_PATH=…/AuthKey_XXXX.p8 NOTARY_KEY_ID=XXXX NOTARY_ISSUER_ID=… scripts/notarize.sh build/Pinch-0.1.0.dmg
set -euo pipefail
DMG="$1"
: "${NOTARY_KEY_PATH:?}" "${NOTARY_KEY_ID:?}" "${NOTARY_ISSUER_ID:?}"
/usr/bin/xcrun notarytool submit "$DMG" --key "$NOTARY_KEY_PATH" --key-id "$NOTARY_KEY_ID" \
  --issuer "$NOTARY_ISSUER_ID" --wait --timeout 30m
/usr/bin/xcrun stapler staple "$DMG"
/usr/bin/xcrun stapler validate "$DMG"
/usr/sbin/spctl --assess --type open --context context:primary-signature -vv "$DMG"
