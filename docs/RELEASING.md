# Releasing

Releases are cut by bumping the version. When `VERSION` in `Config/app.env` changes on `master`,
`.github/workflows/release.yml`:

1. checks that `vVERSION` has no release yet (otherwise it stops there)
2. runs the tests
3. builds a universal app (Apple silicon + Intel), signs it with your Developer ID and launches it
   once (`scripts/smoke-launch.sh`), because notarization would pass an app that can't load Sparkle
4. notarizes and staples the app, so it opens offline once it is out of the DMG
5. wraps it in the DMG, then notarizes and staples the DMG
6. signs the DMG with the update key and writes `appcast.xml` (`scripts/appcast.sh`)
7. publishes GitHub release `vVERSION` with the DMG, its SHA-256 and `appcast.xml`

Once `WINDOWS_RELEASE=true` (below, "Windows"), the release also builds the Windows installer, adds it to the
same `appcast.xml` and attaches it.

Installed copies read `releases/latest/download/appcast.xml` once a day, so a release reaches them on
its own (spec §5.10). While a downloaded update waits for a quiet moment to install, a copy checks
for nothing newer. The feed only works while the repository is public.

CI (`ci.yml`) runs on every push and pull request. It runs the tests, launches the app once, and
keeps an unsigned DMG as a build artifact for 14 days.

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

### 3. Update signing key (Sparkle)

Every update is signed with an EdDSA key, and installed copies only accept updates signed by the key
whose public half is `SPARKLE_PUBLIC_KEY` in `Config/app.env`. It was made once with Sparkle's
`generate_keys` (in `.build/artifacts/sparkle/Sparkle/bin` after `swift build`), which keeps the
private key in your login keychain and can export it:

```sh
.build/artifacts/sparkle/Sparkle/bin/generate_keys -p                     # prints the public key
.build/artifacts/sparkle/Sparkle/bin/generate_keys -x sparkle-private-key.txt  # exports the private key
pbcopy < sparkle-private-key.txt
```

Paste it into the secret, then copy something else so the key doesn't stay on the clipboard (or
sync to your other devices). Keep a copy of the exported file in your password manager, then delete
it.

If the key is lost, installed copies can still be moved to a new one by a release signed with the
same Developer ID and the new key (Sparkle calls this key rotation; never change the key and the
certificate at once). It is slow: Pinch requires a signed feed, so installed copies ignore a feed
signed with the new key until it has failed validation for 20 days, and that update shows no release
notes.

### 4. Repository secrets

In GitHub, go to **Settings → Secrets and variables → Actions → New repository secret** and add:

| Secret | Value |
|---|---|
| `DEVELOPER_ID_CERT_P12_BASE64` | base64 of `DeveloperID.p12` |
| `DEVELOPER_ID_CERT_PASSWORD` | the `.p12` password |
| `NOTARY_KEY_P8_BASE64` | base64 of `AuthKey_….p8` |
| `NOTARY_KEY_ID` | the Key ID |
| `NOTARY_ISSUER_ID` | the Issuer ID |
| `SPARKLE_PRIVATE_KEY` | the exported update key (one line of base64) |

Never commit these files and never paste them anywhere else, including chats. Delete the local
`.p12`, `.p8` and update key copies once they are stored safely, for example in your password
manager. If one leaks, revoke the certificate in the Apple Developer site and the key in App Store
Connect; for the update key, release a version signed with a new one (key rotation, above).

Once the repository is public, move the six secrets into an environment (**Settings →
Environments → New environment**, name it `release`, add yourself as a required reviewer and allow
only `master`), then add `environment: release` to the `release` job (and to the `windows` job if you added the Authenticode
secrets, below). Every release then waits for
your approval before it can read them. Private repositories need a paid GitHub plan for this.

## Cutting a release

1. Set `VERSION` in `Config/app.env` to the new version, for example `0.2.0`.
2. Merge that change to `master`.

The release appears under **Releases** a few minutes later; notarization usually takes the
longest. To retry a failed run, open **Actions → Release → Run workflow** on `master`.

## Windows

Pinch for Windows ships from the same release and the same feed as the Mac, but only once you turn it on. While
`WINDOWS_RELEASE=false` in `Config/app.env` (the default), a release is exactly the Mac's. CI still builds, installs,
upgrades and uninstalls the Windows installer on every push.

To ship Windows, test a CI-built installer (the `windows-installer-…` artifact of a CI run) on a real PC, then set
`WINDOWS_RELEASE=true` in the same change that bumps `VERSION`. From that release on:

1. a `windows` job (`windows-latest`) runs the Windows tests, publishes `Pinch.exe` and `notifier-hook.exe`, signs
   them with Authenticode if the certificate secrets exist (below), builds `Pinch-VERSION-setup.exe` with Inno Setup
   (`windows/tools/build-installer.ps1`), signs it too, writes its SHA-256, checks that the installer says it is
   `VERSION`, and installs, upgrades and uninstalls it once in temp folders (`windows/tools/check-installer.ps1`)
2. the macOS job waits for it (a failed `windows` job stops the whole release), downloads the installer and checks
   its SHA-256
3. `scripts/appcast.sh` (with `WINDOWS_INSTALLER`) signs the installer with the same update key, adds an `<item>`
   for it after the DMG's with `sparkle:os="windows"` (`scripts/appcast-add-windows.py`), signs the feed again and
   verifies it with `sign_update --verify`. The DMG's item stays first and exactly as `generate_appcast` wrote it;
   the Mac's Sparkle skips the Windows item, and Pinch for Windows takes only it
4. the release gets `Pinch-VERSION-setup.exe` and its `.sha256` next to the DMG

Pinch for Windows installs an update only if the installer is signed with the update key, its own version is the
feed's and newer than the running copy. Like the Mac's, the feed only works while the repository is public: a
private repository's `releases/latest/download/appcast.xml` needs credentials, so installed copies find nothing (and
don't check more often because of it).

### Authenticode (optional)

Without a code-signing certificate the installer ships unsigned, and Windows SmartScreen says "Windows protected your
PC" the first time it runs: users choose **More info → Run anyway** (the release notes say so). Updates are not
affected: they are checked with the update key, and an installer Pinch downloads itself carries no download mark,
so SmartScreen doesn't look at it. To sign, add a code-signing certificate as two more repository secrets:

| Secret | Value |
|---|---|
| `WINDOWS_CERT_PFX_BASE64` | base64 of the certificate and its private key as `.pfx` (`[Convert]::ToBase64String([IO.File]::ReadAllBytes('cert.pfx')) \| Set-Clipboard`) |
| `WINDOWS_CERT_PASSWORD` | the `.pfx` password |

The `windows` job then signs `Pinch.exe`, `notifier-hook.exe` and the installer with `signtool` (SHA-256, timestamped
by DigiCert) and checks the signatures. A new certificate still builds SmartScreen reputation slowly; an EV
certificate or Azure Trusted Signing gets it sooner but needs other signing steps. A certificate on a hardware token
can't be exported as `.pfx` and doesn't work here.

## Building a signed DMG locally

```sh
SIGN_IDENTITY="Developer ID Application: Your Name (TEAMID)" scripts/bundle.sh
export NOTARY_KEY_PATH=~/keys/AuthKey_XXXX.p8 NOTARY_KEY_ID=XXXX NOTARY_ISSUER_ID=…
scripts/notarize.sh build/Pinch.app             # notarize and staple the app first
SIGN_IDENTITY="Developer ID Application: Your Name (TEAMID)" scripts/make-dmg.sh
scripts/notarize.sh build/Pinch-0.1.0.dmg
SPARKLE_PRIVATE_KEY="$(cat sparkle-private-key.txt)" scripts/appcast.sh   # build/appcast.xml
```

## Testing an update locally

Only a signed build with the release bundle id reads the real feed; dev copies (another bundle id)
and ad-hoc builds have no updater, so they never replace themselves with a release. To try the whole
update path, build an older and a newer copy that read a local feed signed with a throwaway key (add
`SIGN_IDENTITY` to all three build commands to test with a Team ID and the hardened runtime, as
releases run):

```sh
read PRIV PUB < <(swift tools/sparkle/key.swift new)
TEST=(BUNDLE_ID_OVERRIDE=io.github.jhk0317.pinch.updtest FEED_URL_OVERRIDE=http://127.0.0.1:8765/appcast.xml SPARKLE_PUBLIC_KEY_OVERRIDE=$PUB ARCHS=arm64)
env "${TEST[@]}" OUT_DIR=/tmp/upd/old VERSION_OVERRIDE=0.0.1 scripts/bundle.sh
env "${TEST[@]}" OUT_DIR=/tmp/upd/new scripts/bundle.sh && OUT_DIR=/tmp/upd/new scripts/make-dmg.sh
OUT_DIR=/tmp/upd/new DOWNLOAD_URL_PREFIX=http://127.0.0.1:8765/ SPARKLE_PUBLIC_KEY_OVERRIDE=$PUB SPARKLE_PRIVATE_KEY=$PRIV scripts/appcast.sh
(cd /tmp/upd/new && python3 -m http.server 8765 --bind 127.0.0.1) &
open -n /tmp/upd/old/Pinch.app --env NOTIFIER_ROOT=/tmp/upd/root --env NOTIFIER_CLAUDE_SETTINGS=/tmp/upd/settings.json
```

The old copy downloads the update right after launch (`log show --predicate 'subsystem == "notifier"'
--info` says it is ready), offers **Restart to Update** in its menu, and installs it when it quits.
Restarting (from the menu, or on its own while you are away) relaunches it without the `NOTIFIER_*`
variables, so it then uses the data folder named after its `CFBundleName`. Before testing a restart,
rename both copies (`PlistBuddy -c "Set :CFBundleName PinchUpdTest"`, then sign the app again) so
that folder isn't the real Pinch's, and remove `~/Library/Application Support/PinchUpdTest` afterwards.

## Never change

`BUNDLE_ID` (`io.github.jhk0317.pinch`) must stay the same, and so must the signing team.
Changing either makes macOS forget the user's settings and Automation permission.

`SPARKLE_PUBLIC_KEY` and `FEED_URL` must stay the same too: installed copies only look at that feed
and only trust that key. Change the key only by key rotation (above).
