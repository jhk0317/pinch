# Releasing

Releases are cut by bumping the version. When `VERSION` in `Config/app.env` changes on `master`,
`.github/workflows/release.yml`:

1. checks that `vVERSION` has no release yet (otherwise it stops there)
2. runs the tests
3. builds a universal app (Apple silicon + Intel) and signs it with your Developer ID
4. notarizes and staples the app, so it opens offline once it is out of the DMG
5. wraps it in the DMG, then notarizes and staples the DMG
6. publishes GitHub release `vVERSION` with the DMG and its SHA-256

CI (`ci.yml`) runs on every push and pull request. It runs the tests and keeps an unsigned DMG
as a build artifact for 14 days.

The actions both workflows use are pinned to commits, because the release job can read the signing
secrets. To update one, look up the new tag's commit with
`git ls-remote --tags https://github.com/<owner>/<action>` and replace the hash and its comment.

## One-time setup (needs the Apple Developer Program)

### 1. Developer ID Application certificate

Only the team's Account Holder can create this certificate.

1. In Xcode, open **Settings → Accounts**, select your team and choose **Manage Certificates…**.
2. Click **+** and choose **Developer ID Application**.
3. In **Keychain Access**, go to **login → My Certificates**. Right-click
   **Developer ID Application: …** and choose **Export…**.
4. Save it as `DeveloperID.p12` and set a password.
5. Copy it as base64: `base64 -i DeveloperID.p12 | pbcopy`.

### 2. App Store Connect API key (for notarization)

1. Go to [App Store Connect](https://appstoreconnect.apple.com) → **Users and Access** →
   **Integrations** → **App Store Connect API** → **Team Keys**.
   The first time, the Account Holder has to click **Request Access** and accept the terms.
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

Never commit these files and never paste them anywhere else, including chats. Delete the local
`.p12` and `.p8` copies once they are stored safely, for example in your password manager. If one
leaks, revoke the certificate in the Apple Developer site and the key in App Store Connect.

Once the repository is public, move the five secrets into an environment (**Settings →
Environments → New environment**, name it `release`, add yourself as a required reviewer and allow
only `master`), then add `environment: release` to the `release` job. Every release then waits for
your approval before it can read them. Private repositories need a paid GitHub plan for this.

## Cutting a release

1. Set `VERSION` in `Config/app.env` to the new version, for example `0.2.0`.
2. Merge that change to `master`.

The release appears under **Releases** a few minutes later; notarization usually takes the
longest. To retry a failed run, open **Actions → Release → Run workflow** on `master`.

## Building a signed DMG locally

```sh
SIGN_IDENTITY="Developer ID Application: Your Name (TEAMID)" scripts/bundle.sh
export NOTARY_KEY_PATH=~/keys/AuthKey_XXXX.p8 NOTARY_KEY_ID=XXXX NOTARY_ISSUER_ID=…
scripts/notarize.sh build/Pinch.app             # notarize and staple the app first
SIGN_IDENTITY="Developer ID Application: Your Name (TEAMID)" scripts/make-dmg.sh
scripts/notarize.sh build/Pinch-0.1.0.dmg
```

## Never change

`BUNDLE_ID` (`io.github.jhk0317.pinch`) must stay the same, and so must the signing team.
Changing either makes macOS forget the user's settings and Automation permission.
