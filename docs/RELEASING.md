# Releasing

Pushing a tag `vX.Y.Z` runs `.github/workflows/release.yml`. The workflow:

1. runs the tests
2. builds a universal app (Apple silicon + Intel)
3. signs it with your Developer ID and wraps it in a DMG
4. notarizes and staples the DMG
5. attaches the DMG and its SHA-256 to a **draft** GitHub release

You review the draft and press *Publish*.

CI (`ci.yml`) runs on every push and pull request. It runs the tests and keeps an unsigned DMG
as a build artifact for 14 days.

## One-time setup (needs the Apple Developer Program)

### 1. Developer ID Application certificate

1. In Xcode, open **Settings → Accounts**, select your team and choose **Manage Certificates…**.
2. Click **+** and choose **Developer ID Application**.
3. In **Keychain Access**, go to **login → My Certificates**. Right-click
   **Developer ID Application: …** and choose **Export…**.
4. Save it as `DeveloperID.p12` and set a password.
5. Copy it as base64: `base64 -i DeveloperID.p12 | pbcopy`.

### 2. App Store Connect API key (for notarization)

1. Go to [App Store Connect](https://appstoreconnect.apple.com) → **Users and Access** →
   **Integrations** → **App Store Connect API** → **Team Keys**.
2. Generate a key with the **Developer** role.
3. Download `AuthKey_XXXXXXXXXX.p8`. Apple lets you download it only once.
4. Note the **Key ID** and the **Issuer ID** shown on that page.
5. Copy the key as base64: `base64 -i AuthKey_XXXXXXXXXX.p8 | pbcopy`.

### 3. Repository secrets

In GitHub, go to **Settings → Secrets and variables → Actions → New repository secret** and add:

| Secret | Value |
|---|---|
| `DEVELOPER_ID_CERT_P12_BASE64` | base64 of `DeveloperID.p12` |
| `DEVELOPER_ID_CERT_PASSWORD` | the `.p12` password |
| `NOTARY_KEY_P8_BASE64` | base64 of `AuthKey_….p8` |
| `NOTARY_KEY_ID` | the Key ID |
| `NOTARY_ISSUER_ID` | the Issuer ID |

Never commit these files. Delete the local `.p12` and `.p8` copies once they are stored safely,
for example in your password manager.

## Cutting a release

```sh
git checkout master && git pull
git tag v0.1.0
git push origin v0.1.0
```

The version in `Config/app.env` is only the local default; the tag decides the released version.
You can also run the workflow by hand from the **Actions** tab (*Release → Run workflow*) with a
version number.

## Building a signed DMG locally

```sh
SIGN_IDENTITY="Developer ID Application: Your Name (TEAMID)" scripts/bundle.sh
SIGN_IDENTITY="Developer ID Application: Your Name (TEAMID)" scripts/make-dmg.sh
NOTARY_KEY_PATH=~/keys/AuthKey_XXXX.p8 NOTARY_KEY_ID=XXXX NOTARY_ISSUER_ID=… scripts/notarize.sh build/Pinch-0.1.0.dmg
```

## Never change

`BUNDLE_ID` (`io.github.jhk0317.pinch`) must stay the same, and so must the signing team.
Changing either makes macOS forget the user's settings and Automation permission.
