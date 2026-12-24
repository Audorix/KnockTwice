# Release the mobile app to the stores

How to sign the [mobile app](mobile.md) and deliver it to testers through Google Play and
TestFlight. The GitHub Actions workflow **Mobile release**
([`mobile-release.yml`](../.github/workflows/mobile-release.yml)) builds, signs and uploads both
platforms. It runs only when someone starts it, and only uploads to testing: a person promotes a
build to the public stores in the Play Console and App Store Connect.

The signing keys are stored as secrets of the GitHub environment `mobile-release`, never in the
repository.

## Set up once

### GitHub

In the repository, **Settings → Environments → New environment**, named `mobile-release`. Limit
**Deployment branches** to `master` and, if you like, add required reviewers. Add the secrets
below to this environment.

### Android

1. Create the upload key and keep a copy, with its passwords, somewhere safe outside the repository:

   ```powershell
   keytool -genkeypair -keystore C:\secrets\knocktwice-upload.jks -alias upload -keyalg RSA -keysize 4096 -validity 10000
   ```

2. In the [Play Console](https://play.google.com/console), create the app **Knock Twice** and keep
   **Play App Signing** on. Google then holds the key that signs what people install, and a lost
   upload key can be replaced. A developer account costs a one-time fee, and Google verifies who
   you are first.
3. For uploads from the workflow: in the Google Cloud console, turn on the **Google Play Android
   Developer API** and create a service account with a JSON key. In the Play Console, under
   **Users and permissions**, invite its email address with the permission to release to testing
   tracks for this app only.
4. Google Play learns the package name from the first bundle, which has to be uploaded by hand:
   run the workflow with **Upload** off, download the `knocktwice-android-aab` artifact and add it
   to a release under **Testing → Internal testing**.

| Secret | Contents |
| --- | --- |
| `ANDROID_KEYSTORE_BASE64` | The keystore file in Base64 |
| `ANDROID_KEYSTORE_PASSWORD`, `ANDROID_KEY_ALIAS`, `ANDROID_KEY_PASSWORD` | As entered in step 1 |
| `ANDROID_GOOGLE_SERVICES_JSON` | `google-services.json` ([push notifications](mobile.md#set-up-push-notifications)). Optional: without it the build has no push |
| `PLAY_SERVICE_ACCOUNT_JSON` | The service account's JSON key (only for uploads) |

This copies a file as Base64, ready to paste as a secret:

```powershell
[Convert]::ToBase64String([IO.File]::ReadAllBytes('C:\secrets\knocktwice-upload.jks')) | Set-Clipboard
```

### iOS

Needs a paid [Apple Developer Program](https://developer.apple.com/programs/) membership.

1. Under **Certificates, Identifiers & Profiles**, register the identifier `com.audorix.knocktwice`
   with **Push Notifications** turned on.
2. Create an **Apple Distribution** certificate and export it with its private key as a `.p12` file
   with a password.
3. Create an **App Store Connect** distribution profile for that identifier and certificate. Use a
   plain name (letters, digits, spaces). The workflow reads the name and team from the profile.
4. In [App Store Connect](https://appstoreconnect.apple.com/), create the app. Under **Users and
   Access → Integrations**, create an API key with the **App Manager** role.

| Secret | Contents |
| --- | --- |
| `IOS_CERTIFICATE_BASE64`, `IOS_CERTIFICATE_PASSWORD` | The `.p12` file in Base64, and its password |
| `IOS_PROFILE_BASE64` | The `.mobileprovision` file in Base64 |
| `APP_STORE_CONNECT_KEY` | The text of the `.p8` API key (only for uploads) |
| `APP_STORE_CONNECT_KEY_ID`, `APP_STORE_CONNECT_ISSUER_ID` | Shown next to the key |

The certificate and the profile expire after a year. Renew both and replace the secrets.

## Make a build

**Actions → Mobile release → Run workflow.** Choose the platform and whether to upload. The signed
files are kept as artifacts for 30 days either way.

- The **version** (`1.3.0`) is in `mobile/app.config.ts` and `mobile/package.json`; a test checks
  that they agree. The **build number** is the workflow's run number, so every run has a new one.
  Use **Re-run failed jobs** when one platform failed. Start a new run after a build was uploaded.
- Until Google has reviewed the app for the first time, it accepts only **draft** releases: finish
  them in the Play Console. After that, choose **completed** and testers get the build directly.
- TestFlight shows a build after Apple has processed it. Internal testers can install it then;
  external testers wait for a beta review.

A signed bundle can also be built on your computer. Without the key, `bundleRelease` stops instead
of making a bundle the store would refuse:

```powershell
cd mobile
$env:KNOCKTWICE_STORE_BUILD = '1'
$env:KNOCKTWICE_BUILD_NUMBER = '2'
$env:KNOCKTWICE_GOOGLE_SERVICES_FILE = 'C:\secrets\google-services.json'
$env:KNOCKTWICE_KEYSTORE_FILE = 'C:\secrets\knocktwice-upload.jks'
$env:KNOCKTWICE_KEY_ALIAS = 'upload'
$env:KNOCKTWICE_KEYSTORE_PASSWORD = '<password>'
$env:KNOCKTWICE_KEY_PASSWORD = '<password>'
npx expo prebuild --platform android --clean
cd android
.\gradlew bundleRelease
```

`KNOCKTWICE_STORE_BUILD=1` refuses the settings meant for development: plain `http://` servers and
the APNs sandbox.

## What to tell the stores

Facts about the app for the Data safety form (Google) and App Privacy (Apple). Check them against
the forms' current questions; the answers are yours to give.

- The app talks to the server the person enters, and to no server of Audorix unless Audorix runs
  that one. It has no advertising, analytics or crash reporting.
- To that server it sends: the email address and password at sign-in, messages, drafts, searches,
  the photos and files the person picks, the time zone (with quiet hours) and the push token.
- Push notifications pass through Google (FCM) or Apple (APNs), with the message text unless
  **Show message text** is off.
- Connections are encrypted (HTTPS). Drafts and unsent messages stay in the app's own storage, are
  left out of Google's backup and are deleted at sign-out.
- Encryption: only HTTPS and the system's own, declared in the build as exempt.
- Permissions: notifications, and on Android 12 and earlier access to photos when sending one. No
  camera, microphone, location or contacts.
- Accounts are created on the server's website, not in the app. People delete their account there,
  in their account settings.

Both stores also need a privacy policy at a public address, a support address, screenshots, and
an explanation for reviewers with a working server and a test account, because the app does
nothing without a server.

## Before a public release

Testing tracks can start without these. The public stores cannot:

- [ ] **Block and report in the app.** Apple (guideline 1.2) and Google (user-generated content
      policy) expect apps where people write to each other to offer blocking a person and
      reporting content. The server has blocking and the web app offers it; the mobile app does
      not yet. Knock Twice has no reporting.
- [ ] Privacy policy published and linked in both stores.
- [ ] A review server with a test account and example conversations, kept running.

## Release checklist

**Before the build**

- [ ] CI is green on `master`, and `CHANGELOG.md` describes the release.
- [ ] The version in `mobile/app.config.ts` and `mobile/package.json` is raised if the last one is
      already public.
- [ ] The server version the app needs is released, or the app works with the previous one.
- [ ] The certificate and profile for iOS have not expired.

**On the test build, on a real Android phone and a real iPhone**

- [ ] Fresh install: enter the server address, sign in, sign out, sign in again.
- [ ] Update over the previous build: still signed in, drafts still there.
- [ ] Send and receive messages, a photo and a file; open a thread; react; pin.
- [ ] Turn on airplane mode, send a message, turn it off: the message arrives once.
- [ ] A message deleted elsewhere, and a conversation you were removed from, disappear from the
      app, its search and its pins.
- [ ] With the app closed, a message arrives as a notification; tapping it opens the conversation.
      Nothing arrives during quiet hours or after signing out.
- [ ] A plain `http://` address is refused.
- [ ] English and Spanish; light and dark; large text; a tablet.

**Publish**

- [ ] Store listing, screenshots and privacy answers still match the app.
- [ ] Promote the tested build in the Play Console, as a staged rollout, and submit the same build
      in App Store Connect.
- [ ] Tag the commit it was built from, and write down the build number.
- [ ] Watch Android vitals and TestFlight or App Store crash reports for a few days before
      completing the rollout.
