# Knock Twice mobile app

The Android and iOS app lives in [`mobile/`](../mobile). It is a React Native app built with
[Expo](https://docs.expo.dev/) (SDK 58), separate from the web app, and talks to the same API.
Knock Twice is self-hosted, so the app asks for the server address on first start
(`chat.example.com` becomes `https://chat.example.com`) and checks that a Knock Twice server
answers there before showing sign-in.

What the first version does (Release 3, Phase 63):

- Server address, then sign-in with email and password. Google and Microsoft sign-in, sign-up and
  password reset stay on the web for now.
- The conversation list with unread counts, kept current by realtime updates; pull to refresh.
- A conversation: history with older pages, live messages, edits and deletions, marking as read,
  and a composer that sends each message once (a client message id per message; a failed send
  shows "Not sent. Tap to try again." and retries with the same id).
- A banner while live updates are reconnecting or offline; after a reconnect, the screen reloads
  what it shows.
- Translation (Phase 89): hold a message to translate it, or tap 🌐 to have the chat translated; **Show original** is on
  every translation, and the language is in the settings. Threads too.
- English and Spanish (from the device language); error messages are the web app's translations.
- The copyright notice the license requires, on every screen (hidden when the server has a
  branding removal key).

Files, threads, reactions and pins (Phase 72):

- Photos show in the conversation. Tapping a photo or file downloads it with your session into the
  app's cache and opens the system's **Open with** sheet, to view it in another app or save it.
- The **+** button next to the composer sends photos and videos (the system photo picker, so no
  photo permission prompt on Android 13 and later) or any file. The installation's size and count
  limits are checked first. When the server scans uploads, the file shows "Checking the file…"
  until it is ready; tap a file to remove it before sending.
- Touch and hold a message for its actions: the six quick reactions, **Reply in thread**, and, for
  those allowed to pin (either person in a direct chat, owners and administrators elsewhere),
  **Pin for everyone** for the message and each of its files. Reaction chips under a message add or
  remove your reaction; changes from others arrive live.
- A thread opens on its own screen with the first message, its replies, **Follow**/**Unfollow**,
  and a composer with **Also send to the conversation**.
- **Pins** in a conversation's header lists pinned messages and files, with unpin for those allowed.

The app asks for no camera or microphone permission.

Your own archive (Phase 77): **Archive** at the top of a conversation takes it off your list, for you
only. **Archive (n)** at the end of the list opens the archive; **Unarchive** in the conversation puts
it back, and so does a new message unless you muted the conversation.

Search, Activity, drafts and outbox (Phase 73):

- **New chat** and **Contacts** (beside the search field) list your contacts and colleagues. Tap one to write to them.
  The search field there also finds people by exact email address, and **Requests** has the contact requests for you and
  those you sent (Phase 130).
- **Search** (the field above the chat list) finds messages and file names in every conversation
  you are in, as on the web: type two characters or more; every word counts and may be the start of
  a word. **All**, **Messages** and **Files** narrow the results, which load more as you scroll.
  Tapping a result opens the conversation at that message, highlighted, or the thread when the
  reply was not also sent to the conversation.
- **Activity** has three tabs: **Mentions** (messages that mention you, with unread ones marked),
  **Unread** (conversations with unread messages, with **Mark as read** and **Mark all as read**)
  and **Needs my reply** (direct messages, mentions and replies you have not answered, with
  **Done, no reply needed**). The lists update live.
- **Drafts.** What you type in a conversation or thread is saved on the phone at once and on the
  server shortly after (when offline, once the connection is back or the app starts again), like
  the web app's drafts, so it is still there after closing the app and shows on your other
  devices. A draft cleared or sent while offline does not come back from the server's older copy. The newer of the two wins when they differ. The chat list shows
  "Draft:" with the text.
- **Outbox.** A message sent without a connection stays on the phone ("Waiting for the
  connection") and goes out by itself when the connection is back, when the app returns to the
  foreground or starts again. It keeps its client message id, so the server stores it once. A
  message the server refused (for example, a closed conversation) shows "Not sent"; tap it to try
  again or delete it. The chat list shows how many messages are waiting.
- Drafts and unsent messages are kept in one file per server and account in the app's documents
  folder, and deleted when you sign out.

Notifications and settings (Phase 74):

- **Notifications.** After signing in, the app asks for permission to show notifications and
  registers the phone with the server. While the app is closed or in the background, new
  messages, mentions, support cases assigned to you and reminders arrive as notifications, with the
  same rules as in the browser: only while you are not connected, without the message text when
  **Show message text** is off, and not during quiet hours. Tapping one opens the conversation, the
  message or the thread. A conversation's notifications replace each other instead of piling up.
- **Settings** (top right of the chat list) has **Notifications on this phone**, **Show message
  text**, **Quiet hours** (from and to, in the phone's time zone; saved on the server, so they also
  apply to the browser) and **Sign out**. Signing out stops notifications to the phone.
- When notifications cannot work, Settings says why: switched off for the app in the phone's
  settings (with a button to open them), the server has no credentials for this kind of phone, or
  the app was built without a Firebase configuration.

### Set up push notifications

Each server sends to phones directly, with its own credentials: Firebase Cloud Messaging (FCM)
for Android and the Apple Push Notification service (APNs) for iOS. The app and the server must
use the same Firebase project and Apple team. Without credentials the server sends nothing to
phones of that kind, and everything else works as before.

**Android (Firebase Cloud Messaging)**

1. In the [Firebase console](https://console.firebase.google.com/), create a project (Analytics
   is not needed) and add an Android app with the package name `com.audorix.knocktwice`.
2. Download `google-services.json`. Keep it out of the repository. Build the app with it:

   ```powershell
   $env:KNOCKTWICE_GOOGLE_SERVICES_FILE = 'C:\secrets\google-services.json'
   npx expo prebuild --platform android --clean
   ```

   Without this variable the app builds and runs, and Settings says notifications are not
   available in this version.
3. In **Project settings → Service accounts**, generate a new private key (a JSON file). Give it to
   the server as `Notifications:Fcm:ServiceAccountFile` (a path the server can read) or the
   contents as `Notifications:Fcm:ServiceAccountJson` (environment variable
   `Notifications__Fcm__ServiceAccountJson`). It is a secret.

**iOS (APNs)**

1. In the Apple Developer account, **Certificates, Identifiers & Profiles → Keys**, create a key
   with the Apple Push Notifications service enabled. Download the `.p8` file (only once) and note
   its Key ID and your Team ID.
2. Turn on the Push Notifications capability for the identifier `com.audorix.knocktwice`.
3. Configure the server: `Notifications:Apns:KeyFile` (or the key's text in `Notifications:Apns:Key`),
   `Notifications:Apns:KeyId` and `Notifications:Apns:TeamId`. Apps installed from Xcode use the
   sandbox: build them with `KNOCKTWICE_APNS_ENV=development` and set `Notifications:Apns:Sandbox`
   to `true` on the server they use.

`GET /api/v1/notifications/devices` lists the platforms a server can push to. See
[configuration](development/configuration.md#notifications-phase-15) for every setting.

## How it connects

The app uses the same cookie session and antiforgery token as the web app. The platform keeps the
session cookie, so a person stays signed in until they sign out or the session expires. Realtime
uses the `/hubs/chat` SignalR hub; native apps send no `Origin` header, which the hub accepts. The
server needs no changes or extra configuration for the app.

Android refuses plain `http://` servers. Use an HTTPS address, or build with
`KNOCKTWICE_ALLOW_HTTP=1` for local development (see below).

## Develop

Requirements: Node.js 22.13 or later, JDK 17 or 21, and the Android SDK (Android Studio, or the
command-line tools with `ANDROID_HOME` set). iOS builds need a Mac with Xcode.

```powershell
cd mobile
npm install
npm run typecheck
npm test
```

On Windows, React Native's C++ build needs paths longer than 260 characters. Turn on long paths
once (as administrator) and use CMake 3.31 or later, whose ninja supports them:

```powershell
reg add HKLM\SYSTEM\CurrentControlSet\Control\FileSystem /v LongPathsEnabled /t REG_DWORD /d 1 /f
```

Install `cmake/3.31.6` with the SDK manager and add
`cmake.dir=C:/Users/<you>/AppData/Local/Android/Sdk/cmake/3.31.6` to
`mobile/android/local.properties` after each `prebuild --clean`. Without it the build stops with
"Filename longer than 260 characters". macOS and Linux need neither.

Phones in the emulator receive FCM notifications only with a Google Play system image and a
build made with `KNOCKTWICE_GOOGLE_SERVICES_FILE` (see above).

Run it against a server on your computer, in the Android emulator or on a phone on the same network:

```powershell
$env:KNOCKTWICE_ALLOW_HTTP = '1'
npx expo prebuild --platform android --clean
npx expo run:android
```

In the emulator, your computer is `10.0.2.2`: with the API on port 5088, enter
`http://10.0.2.2:5088` as the server address. On a phone, use your computer's LAN address.

`android/` and `ios/` are generated from [`mobile/app.config.ts`](../mobile/app.config.ts) by
`npx expo prebuild` and are not committed. Change native settings there, never in the generated
folders.

## Build an APK

```powershell
cd mobile
npx expo prebuild --platform android --clean
cd android
.\gradlew assembleRelease
```

The APK is `mobile/android/app/build/outputs/apk/release/app-release.apk`. Without your own
upload key it is signed with the debug key: fine for testing (install it with
`adb install` or by opening it on the phone), not for the Play Store. For a signed store build, see
[Release the mobile app](mobile-release.md). CI builds the same APK and
keeps it as the `knocktwice-android-apk` artifact for 14 days.

## iOS

CI builds the iOS app for the simulator, unsigned, on macOS. To run it on a device or publish it,
build on a Mac with an Apple developer account (`npx expo run:ios --device`). The **Mobile
release** workflow signs it and uploads it to TestFlight: see
[Release the mobile app](mobile-release.md).

## Identifiers

- Android package and iOS bundle identifier: `com.audorix.knocktwice`.
- Deep link scheme: `knocktwice://`.
- App version: `1.3.0` (`version` in `app.config.ts` and `package.json`). The build number comes from
  `KNOCKTWICE_BUILD_NUMBER`.
