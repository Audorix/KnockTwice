# Changelog

All notable changes to Knock Twice (code base: Audorix.ChatX) are documented here. The format
follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and versions follow
[Semantic Versioning](https://semver.org/): from 1.0 on, breaking changes only in major versions.

## [Unreleased]

### Fixed

- **Old files are deleted where they are stored.** After an installation changed its storage provider without
  moving the files, message retention, deleting an organization and removing demo data looked for older
  files in the new storage only and left them in the old one.
- **Storage migration to S3.** Copy jobs to S3-compatible storage failed for every file: the
  upload disposed the stream whose checksum the copy verifies afterwards. Copies to Local and Azure
  Blob were not affected.
- **Storage switch kept on track.** While a cutover or rollback verified the copied files, the
  background worker could take it for an interrupted switch and reset the job. The provider
  setting still changed, but uploads were not paused for the restart and the switch could no longer
  be rolled back from the job. A running switch is now left alone.
- **Interrupted copy jobs resume within minutes.** After the API stopped during a copy, the job
  waited up to 30 minutes before continuing. Leases are now 2 minutes and renewed while a file is
  copied, so a long file is not taken over by another worker.
- **Removed guests stay out.** Removing a guest from an organization did not end their channel
  memberships, so a later invitation to one channel gave them back the others. Guests whose access
  had ended or was switched off could also still get email notifications with message text.

### Changed

- **The switch "Always translate support messages" is gone (Phase 90).** It was saved in the browser. Agents use
  **Translate this chat for me** in a case, or their organization has cases translated both ways.
- **All members may translate in organizations with AI (Phase 89).** The permission `messages.translate` is only needed
  for personal chats now. Messages can be translated into 40 listed languages; API clients get `language_invalid` for
  others, and the reason `ai_not_allowed` instead of 403 when they ask whether a chat can be translated.
- **AI translation is off for organizations until an owner switches it on (Phase 88).** It stops after the upgrade in
  channels, organization groups and support cases. Personal chats go on as before. To let organizations use the
  installation's provider, switch on `AI:OfferToOrganizations`. The error codes `translation_provider_…` and
  `translation_response_invalid` are replaced by `ai_…` codes ([record](docs/releases/phase-88-ai-providers.md)).
- **Deleted messages are erased after 30 days instead of at once (Phase 78).** They are hidden from
  everyone immediately, but their text and files stay stored for the restore window and count towards
  the storage quota. Set `Retention:DeletedMessageDays` to 0 to erase at once as before.
- **Guests are invited to partner rooms only (Phase 76).** On upgrade, every channel with a guest or
  an open guest invitation becomes a partner room, and therefore **private**: its members and guests
  stay, but other people in the workspace no longer find it. API clients that invite guests to an
  ordinary channel now get `partner_room_required`.

### Added

- **Start conversations in the mobile app (Phase 130).** A contacts screen lists contacts and colleagues, finds people by
  name or exact email address, and sends and answers contact requests. A tap opens the direct chat. New contact
  requests now show as a count on Contacts, on the web too, and send a notification to phones and browsers while the
  person is away. Quiet hours apply, and asking again within a day does not notify again.
- **Voice notes as text (Phase 92).** People can have a voice note or a short audio file turned into text, on the web and in
  the mobile app. The text appears under it for everybody who can read the message, and is deleted with the message. Off
  until an owner allows it. See the [Phase 92 record](docs/releases/phase-92-voice-note-transcripts.md).
- **Speech to text (Phase 91).** Organizations can connect a provider that turns recordings into text, also a server of
  their own, with a monthly limit in minutes. Owners try it with a short recording in the settings. Work
  for AI providers now goes through a queue with retries and cancelling. Off until an owner switches it on. See the
  [Phase 91 record](docs/releases/phase-91-speech-to-text-and-ai-jobs.md).
- **Support cases in two languages (Phase 90).** Agents read cases in their own language. A reply is translated into the
  customer's language and sent only after the agent has checked it. Customers see that an answer was translated; what the
  agent wrote stays with the team. Off until an owner switches it on, after a quality check. See the
  [Phase 90 record](docs/releases/phase-90-multilingual-support-cases.md).
- **Read chats in your language (Phase 89).** Translate a single message or switch on a whole chat for yourself, in chats
  and threads, on the web and in the mobile app. The original is one click away with **Show original**. The language is
  a setting of your account. Mentions stay unchanged, like code and links
  ([record](docs/releases/phase-89-translation-across-apps.md)).
- **AI providers per organization (Phase 88).** Owners decide whether messages may be translated with AI, and by whom:
  Claude, another service with an OpenAI-compatible interface, or the installation's provider if it is offered. The
  settings show who receives the text, usage, and a monthly limit with emails at 80% and 100%. Code and links are not
  sent and stay unchanged. Not yet tried with real provider accounts ([record](docs/releases/phase-88-ai-providers.md)).
- **Backup status and restore checks (Phase 87).** A backup script reports its result with `report-backup`; the
  administration shows the last good backup, and administrators get one email when backups fail or stop
  (`Backup:MaxAge`, 2 days by default). `verify-restore` checks a restored copy without changing it: the database, who
  has access, stored secrets, and every file's size and SHA-256. `report-restore` records the result
  ([record](docs/releases/phase-87-recovery-tools.md)).
- **Zendesk tickets for support cases (Phase 86).** An agent can create a Zendesk ticket from a case or link an existing
  one, and sees its number and status beside the conversation. Owners and administrators connect the organization once
  and choose which fields may be sent. The agent checks the text first; private notes and the conversation are never
  added. A request without an answer is repeated without creating a second ticket. Not yet tried with a real Zendesk
  account ([record](docs/releases/phase-86-ticketing.md)).
- **Service accounts and webhooks (Phase 85).** Other systems can read an organization's support cases with a key of
  their own, and get signed events when a case is created, assigned or changed, or gets a message. Events carry IDs
  and states only. Failed deliveries are repeated for 3 days; a history of 30 days shows them and can send them again.
  See [the record](docs/releases/phase-85-integrations.md).
- **Move documents to a company drive and back (Phase 84).** Owners and administrators of an organization can
  move its existing documents to where its new ones go. The settings show number, size and provider limits
  before the start, and the progress. Each original is deleted once its copy is checked and in use. Chatting
  goes on meanwhile. Not yet checked with a real Microsoft tenant or Google Workspace.
- **Save a copy of a linked document in the chat (Phase 84).** Whoever linked a document from OneDrive,
  SharePoint or Google Drive can save a copy for everyone in the conversation. The original stays where it is.
- **Documents on company drives (Phase 83, pilot).** Owners and administrators of an organization can keep new
  documents from its conversations in their own SharePoint library or Google shared drive. Conversation
  access still decides who can open them in Knock Twice. Pictures, audio and video stay in the
  installation's storage. Backups of the installation do not contain these documents. Not yet checked with
  a real Microsoft tenant or Google Workspace.
- **Link Google Drive documents (Phase 82).** Organizations can also enter an OAuth client of their Google
  Workspace. Members then link documents from shared drives and My Drive, with their own account and
  the same rules as for OneDrive and SharePoint. Both drives can be used side by side. Not yet checked with
  a real Google Workspace.
- **Link OneDrive and SharePoint documents (Phase 81).** Once an organization has entered its Microsoft
  app registration, members connect their own Microsoft account and choose documents to link in its
  conversations. The message shows name and type. The document stays at Microsoft, and linking gives
  nobody access to it. Not yet checked with a real Microsoft tenant.
- **Import from Slack (Phase 80).** Organization owners upload the ZIP file of a Slack workspace, read a
  report of what would be imported and what is left out, and bring in the chosen channels as new
  channels. Authors are matched to members by email address; others keep their old name. Every imported
  message is marked. A stopped import continues where it was, without duplicates.
- **Export a conversation (Phase 79).** Owners and administrators of groups and channels, either person
  in a direct chat, and support staff who manage a website conversation can export it as a ZIP with a
  readable page, JSON and, if chosen, the files. They can choose a period. Everyone in the
  conversation sees that it was exported. Only the person who made the export can download it, for 7
  days. See the [Phase 79 record](docs/releases/phase-79-conversation-exports.md).
- **Restore deleted messages (Phase 78).** Whoever deleted a message can bring it back for 30 days,
  with its files: **Restore** on the deleted message, or **Recently deleted** in the conversation's
  menu. **Delete for good** erases it at once. Administrators set the window from 0 to 365 days.
- **Your own archive (Phase 77).** Put a direct chat, group or channel in your archive to take it off
  your list, on the web and in the mobile app. Only you see it, and you can undo it at any time. A new
  message brings the chat back, unless you muted it; at "only mentions", a mention does.
- **Partner rooms (Phase 76).** A private channel for working with clients and suppliers, labelled
  for everyone in it on the web and in the mobile app. It has a host, and its managers invite, extend
  and remove guests themselves. Access is given per room for 7, 30, 90 or 365 days and ends on its
  own; the room's page shows who is in until when, open invitations, and what guests can see. New
  endpoints under `/api/v1/channels/{id}`: `PUT /host`, `PUT /guests/{userId}`,
  `GET /guests/invitations`. Database migration `AddPartnerRooms`.
- **Store builds of the mobile app (Phase 75).** A **Mobile release** workflow, started by hand,
  builds and signs the Android app bundle and the iOS app and can upload them to a Google Play
  testing track and TestFlight. Keys stay in a protected GitHub environment. An app bundle without
  the upload key, or a store build with development settings, is refused. The Android app no longer
  asks to draw over other apps and keeps drafts and unsent messages out of Google's backup. Setup,
  privacy answers and the release checklist: `docs/mobile-release.md`.
- **Push notifications in the mobile app (Phase 74).** After signing in, the phone registers with
  the server, which sends new messages, mentions, assigned support cases and reminders through
  Firebase Cloud Messaging (Android) or APNs (iOS) while the app is closed, with the same rules as
  browser push: only while you are not connected, message text only when previews are on, nothing
  during quiet hours. Tapping a notification opens the conversation, message or thread. A new
  **Settings** screen has notifications on this phone, message previews, quiet hours and sign out.
  The app closes its live connection in the background so notifications are sent. Each server
  uses its own Firebase and Apple credentials (`Notifications:Fcm`, `Notifications:Apns`); without
  them nothing is sent to phones. New endpoints: `GET` and `POST /api/v1/notifications/devices`,
  `POST /api/v1/notifications/devices/remove`. Database migration `AddNativePushDevices`.
- **Search, Activity, drafts and outbox in the mobile app (Phase 73).** **Search** finds messages
  and file names across your conversations, with All, Messages and Files, the matching words
  marked, and a tap that opens the message in its conversation (or its thread). **Activity** has
  three tabs: Mentions, Unread (with mark as read) and Needs my reply (with "Done, no reply
  needed"), updated live. What you type is kept on the phone and on the server, so it survives
  closing the app and shows on your other devices; the chat list shows it as a draft. A message
  sent without a connection waits on the phone and goes out, once, when the connection is back,
  the app returns to the foreground or restarts; a message the server refused can be tried again
  or deleted. Signing out removes the drafts and unsent messages from the phone.
- **Files, threads, reactions and pins in the mobile app (Phase 72).** Photos show in the
  conversation and any file opens in another app on the phone or can be saved. The **+** button
  sends photos, videos and files (a scanned upload waits until the scan finishes). Touch and hold a
  message to react, reply in its thread or pin it (or its files) for everyone; reaction chips
  change your reaction, and a thread has its own screen with following and "Also send to the
  conversation". A **Pins** screen lists pinned messages and files. The app asks for no camera or
  microphone permission.
- **Mobile app for Android and iOS (Phase 63).** A React Native app in `mobile/` (Expo SDK 58)
  connects to any Knock Twice server: enter its address, sign in with email and password, see your
  conversations with unread counts and chat live. Messages are sent once even when retried, a
  banner shows while live updates reconnect, and texts follow the device language (English or
  Spanish). CI checks it and builds an Android APK and an unsigned iOS simulator build. See
  [the mobile guide](docs/mobile.md). No server changes are needed.
- **Pinned files (Phase 71).** A file can be pinned for everyone in the conversation from the
  Shared files tab or the media viewer, under the same rules as pinned messages: either person in a
  direct chat, owners and administrators in groups and channels. Pinned files appear in the Pins
  panel beside pinned messages, with Download and a link back to the message; message and file pins
  together are limited to 50 per conversation. A pin goes away with its message or file, and only
  ready files of messages the person can read are shown. New table `file_pins` (migration
  `AddFilePins`).
- **Release 3 gate checks.** New integration tests confirm that deleted messages leave search
  (text and file names), the gallery, downloads and pins, and that people removed from a
  conversation no longer find or see its content.
- **Saved searches (Phase 70).** On the Search page, **Save search** keeps the current words,
  filters, result tab and order under a name; saved searches appear as chips that run them again,
  on any device, and show which one is on screen. Saving under a name already in use replaces that
  search after saying so; removing one asks first. Each person keeps up to 30. They hold no results,
  so a saved search only ever finds what the person can read at that moment, and they are removed
  with the account. New table `saved_searches` (migration `AddSavedSearches`).
- **Voice notes (Phase 69).** The microphone button in the chat composer records a voice note (up
  to 5 minutes; the browser asks for microphone permission the first time). Stop shows a player to
  listen back, with **Send voice note**, **Record again** and **Discard**; nothing is uploaded
  before Send. Voice notes are ordinary audio files (WebM, Ogg or M4A, whichever the browser
  records), checked like any other upload and listed under Media in the gallery. The new `weba`
  type (WebM audio) is allowed by default; installations that set `Attachments:AllowedExtensions`
  must add it for Chrome and Edge. Players now show the length of recorded WebM audio.
- **Conversation gallery (Phase 68).** The **Shared files** tab has **All**, **Media** and
  **Files** filters. Media is a grid of image previews, video first frames and audio tiles; opening
  one shows it full size with Previous and Next (also the arrow keys), Download and **Show in chat**,
  which scrolls to the message and highlights it, or opens the thread for a thread reply. The list
  view shows image thumbnails and the same Show in chat button. Files of deleted messages leave the
  gallery.
- **Audio and video (Phase 67).** MP3, M4A, Ogg/Opus, WAV, MP4, WebM and QuickTime files can be
  shared (checked by their content, like other files) and play inside chats, support and private
  chats, with Download always beside the player; when the browser cannot play a format, a note
  says so. Downloads answer byte ranges on local, S3 and Azure Blob storage, so players can seek
  and only the requested part is read. Installations that set `Attachments:AllowedExtensions`
  explicitly must add these types. The website chat shows them as files to download.
- **Quiet hours and support assignment alerts (Phase 66).** Under **Profile → Notifications**,
  quiet hours (22:00–07:00 by default, off until turned on) silence desktop and push notifications
  in your time zone; unread-message emails wait until they end, and badges still update. Support
  staff get a separate alert when routing or a colleague assigns them a website chat: in the app,
  and by push when Knock Twice is closed. Taking a case yourself does not alert you, and the alert
  can be turned off.
- **Unread and Needs my reply in Activity (Phase 65).** **Unread** lists conversations with unread
  messages, with **Mark as read** for one or all. **Needs my reply** lists conversations where
  someone wrote to you directly, mentioned you by name or replied to you (in the last 30 days) and
  you have not written since; **Done, no reply needed** clears one until the next message. Website
  chats stay on the support page. New endpoints `GET /api/v1/activity/needs-reply` and
  `PUT /api/v1/conversations/{id}/reply-done`; a migration adds `reply_done_sequence` to
  `conversation_participants`.
- **Nothing typed or sent is lost to a bad connection (Phase 64).** Drafts are also kept in the
  browser, so text typed while the server cannot be reached survives a reload; this covers chats,
  support replies and notes, and the website chat. A message that cannot be sent waits in the
  conversation ("Not sent yet") and goes out on its own when the conversation opens again or the
  connection comes back, with the same client message id, so it is stored once. A message the
  server refuses shows **Retry** and **Discard**. The support page and the website chat reuse the
  client message id when the same message is sent again after a failure. Signing out removes the
  browser's drafts and unsent messages.
- **Install Knock Twice as an app (Phase 63).** The web app has a manifest and icons, so phones and
  desktop browsers can add it to the home screen or app list; **Profile > Notifications** offers
  **Install Knock Twice** where the browser allows it and explains Add to Home Screen on iPhone and
  iPad. Push notifications use the PNG icon.
- **Copy link to a message (Phase 63).** A message's **More** menu copies a link that opens the
  conversation at that message.
- **Branding removal key.** A key from Audorix lifts the license's notice condition for the
  domains it names. Paste it in **Administration > Branding** (or set `Branding:RemovalKey`);
  the copyright notice is then hidden in the footer, under signed-in pages and in the website chat. The key
  is checked offline, refused unless it is genuine, unexpired and covers the public address, and
  adding or removing it is audited. See [Branding removal](docs/branding-removal.md).

### Changed

- **License: MIT with an attribution condition.** Anyone running Knock Twice must keep the notice
  "Copyright 2026 KnockTwice by audorix.com", linked to audorix.com, visible on every page. The web
  app shows it on every page: the signed-out footer, a strip under signed-in pages (above the tab
  bar on phones), the setup wizard and the open website chat. Releases up to 1.2.1 stay plain MIT.
- **Failed files are named.** A copy job's report and the administration page list the files
  that could not be copied (up to 20), with the error. They stay on the source and are still
  served from there.
- **Permission changes in the audit log say where they apply.** Role and group changes record the
  scope (installation, organization or workspace) and the organization and workspace.

## [1.2.1] - 2026-11-30

Patch release for 1.2.0, and the first 1.2 release with Docker images: builds of the `v1.2.0` tag
reported their version as `1.2.0-rc.2`.

### Fixed

- **Version.** The API and the administration report `1.2.1`; 1.2.0 was tagged on the release
  candidate commit and still carried the `1.2.0-rc.2` version.

- **Health checks no longer log errors while the API is not ready.** A `/health/ready` probe that
  answered 503 during setup or before `migrate` was logged at `Error` in the request log; health
  checks are now always logged at `Debug` unless they fail with an exception.

## [1.2.0] - 2026-11-30

Release 2: the customer support desk. Tagged on the same commit as `1.2.0-rc.2`, with the changes
listed under the two release candidates below. The email pilot ships switched off.

## [1.2.0-rc.2] - 2026-11-30

Second release candidate for Release 2, for the pilot: adds logging with Serilog, so problems
in the pilot can be traced in the server log, and shows the full version in the administration.

### Added

- **Logging with Serilog (Release 2, Phase 62).** The API, the setup wizard and the `migrate` and
  `grant-role` commands log through Serilog: one JSON object per line on standard output in
  production (`Timestamp`, `Level`, `Category`, `Message`, `TraceId`, `Properties`), one line of
  text in development. Each request gets one log line with its method, route template, status and
  duration, so pilot problems can be traced from the `traceId` of an error response. A rolling log
  file can be added in the `Serilog` section. The `Logging:LogLevel` keys work as before.

### Changed

- **Log format.** The JSON log lines have new field names (`Level`, `Category`, `Message`,
  `Properties` instead of `LogLevel`, `Category`, `Message`, `State` and `Scopes`), and the
  `Logging:Console:FormatterOptions` settings no longer apply. Log queries or alerts that read the
  old fields need updating. Raw request paths are no longer logged.

### Fixed

- **The administration shows the full version.** A release candidate showed as `1.2.0` in the
  administration header and overview; it now shows `1.2.0-rc.1` (`version` in `GET /api/v1/admin/overview`).

## [1.2.0-rc.1] - 2026-11-30

Release candidate for Release 2 (customer support desk), for the pilot with real agents and
visitors. The pilot gate checks passed on a local installation
([results](docs/releases/release-2-pilot-gate.md)). The email pilot is included but off by default.

### Added

- **Email pilot (Release 2, Phase 61).** A website chat can have a support email address: emails to
  it become cases (or continue one, by email headers or the case number in the subject), and team
  replies on cases with a reply address are emailed back, threaded. Off by default
  (`SupportEmail:Enabled`); the inbound provider forwards raw email to a secret-protected webhook.
- **Customer portal in the widget (Release 2, Phase 60).** Customers signed in to the host website
  see their earlier conversations in the chat, read them, continue one that is open or recently
  resolved, or start a new conversation with its own case number.
- **First-response targets and the supervisor view (Release 2, Phase 59).** Cases show when the
  team's first reply is due and turn red when it is overdue, with targets per priority set by owners
  and administrators. A queue panel on the support page shows waiting cases, the longest wait and
  overdue cases, plus median first reply, replies within target, abandoned cases and handoffs for
  the last day, week, month or quarter.
- **Priorities, tags and saved replies (Release 2, Phase 58).** Support cases have a priority
  (low to urgent) and tags; the inbox marks urgent cases, sorts the most urgent first and filters by
  priority or tag, and routing takes urgent cases first. The team keeps shared saved replies and
  inserts them into a reply with the customer's name, the agent's name and the case number filled in.
- **Install check and owner test conversation (Release 2, Phase 57).** The widget settings show, for
  each allowed website, when the chat last loaded there or that it was not seen yet. Owners and
  administrators can start a test conversation right in the settings, chatting as a test visitor in
  the real embedded chat, and follow it to the support inbox, where it is marked Test.
- **Business hours, offline intake and case references (Release 2, Phase 56).** Website
  conversations get a readable number per organization (`#1042`), shown to visitors and staff and
  searchable in the inbox. Widgets can have business hours in a time zone; outside them the chat
  says when the team is back and asks anonymous visitors for an email address with their message,
  which staff see on the case. While waiting, visitors see their place in line, and the name of the
  agent as soon as someone takes the case.
- **Automatic routing (Release 2, Phase 55).** New website conversations go to an available,
  connected support agent below capacity (fewest open conversations first, then whoever waited
  longest). Otherwise they wait in the queue and are assigned as soon as capacity is freed, an
  agent becomes available or connects, or a capacity is raised. Safe on several nodes; new
  `SupportQueue:RoutingSweepInterval` setting and an `organization_members` column.
- **Agent availability and capacity (Release 2, Phase 54).** Support agents set themselves
  available, away or offline for new conversations (starting offline); people who manage support
  set each agent's capacity (1-50 open conversations, default 5). The support page shows your
  status and an agents panel with each agent's availability, connection and load (open and
  pending conversations). New `organization_members` columns with migrations for both databases.
- **Safe claiming and handoffs (Release 2, Phase 53).** Taking a support conversation that someone
  else already has is refused (`support_case_already_claimed`) instead of silently taking it over,
  so two agents picking up the same case at once never both get it. Assignments can be guarded by
  the assignee the agent saw (`support_case_assignment_changed`), and transfers carry an optional
  handoff note saved as an internal note. The current owner can hand a conversation over; the
  support page offers "Take conversation" only for unassigned cases and asks for a handoff note when
  transferring.
- **Removing source copies after a storage migration.** After the rollback window
  (`Attachments:MigrationRollbackWindow`, default 7 days) an administrator can remove the copies a
  completed cutover left in the previous provider. The request and its result are audited. A copy is
  removed only when no attachment still uses it and the attachment's active copy reads back with the
  recorded size and SHA-256; copies of deleted attachments are removed too. Afterwards the switch can
  no longer be rolled back.

### Changed

- **Smaller first download (bundle budget met again).** The administration and setup-wizard texts
  now load with their pages instead of up front (`src/i18n/locales/admin/` and `setup/`), and the
  setup wizard itself loads only when setup is required. Initial JavaScript drops from 187.2 kB to
  175.0 kB gzip (budget 180 kB).
- **The Open Peeps avatar style was removed.** Its drawing data alone was a 93 kB download, over the
  80 kB per-file budget. Five styles remain; profiles that saved Open Peeps are drawn with Lorelei
  from the same seed, and the API no longer accepts it as a new choice.

### Fixed

- **PostgreSQL deadlocks between concurrent writers.** When two requests changed the same
  conversation at once (for example two agents claiming it), PostgreSQL could pick one as a
  deadlock victim and that request failed with a server error. Such a write is now treated as
  lost and retried, so the claim that lost answers "already claimed".
- **Rich-text editor and code copying.** Pasting several lines into the rich-text editor no longer
  makes each line very tall. *Copy code* falls back to the browser's copy command when clipboard
  access is refused, and says "Copy failed" (in red) when copying is not possible at all instead of
  doing nothing.
- **The two-node staging stack starts.** `docker/compose.scaleout.yaml` failed on every start: the
  web container needed HAProxy's `api` alias before HAProxy ran, and HAProxy could not resolve the
  web container. HAProxy now resolves its servers at run time and the web container starts after it.
  The two-node acceptance harness no longer mistakes a client's own message for the other node's,
  and the documented negative control now really disables Redis in PowerShell.
- **Code blocks keep their language when the code contains three backticks.** The rich-text editor
  fences such code with four or more backticks, but messages only recognised three-backtick fences,
  so the block showed as plain text without highlighting, and a code line starting with three
  backticks could end the block early. Messages, previews and email/push text now follow CommonMark
  fences (a fence closes on a line of at least as many backticks), and the Code block dialog also
  uses a longer fence when the code needs one.

## [1.1.0] - 2026-11-27

### Added

- **Role-gated message translation.** Administrators can configure named OpenAI-compatible or
  Ollama translation providers. Users granted `messages.translate` can translate messages on demand
  or opt in to automatic support translation; saved translations keep an original-text snapshot
  and never replace the source message.

- **Verified storage cutover and rollback.** Completed copy jobs can verify that every current
  attachment has a matching, readable destination copy before moving its provider reference. New
  uploads pause during the switch and restart window. Rollback uses a completed reverse copy job,
  rechecks the current inventory and hashes, and restores the prior provider. Uploads resume after
  the application restarts on the selected provider.

- **Verified attachment copy jobs.** After a clear storage preflight, administrators can start a
  persistent background job that copies attachment bytes between Local, S3-compatible, and Azure
  Blob storage. Jobs expose per-file progress and pause/resume controls, retry transient failures,
  and verify copied size and SHA-256. They keep source bytes, attachment references, and the active
  provider unchanged; cutover and rollback remain separate operations. SQLite and PostgreSQL add
  durable job and file tables.

- **Attachment migration preflight.** Administrators can run a non-migrating dry run for a source and
  destination provider. It inventories ready and quarantined files, checks each source object,
  verifies destination access using a disposable probe, and reports file blockers and total bytes.
  Capacity is marked unknown when the storage provider exposes no quota API. No files or active
  provider references are changed.

- **Effective-access review.** The user details drawer now offers installation, organization, and
  workspace contexts. Each review shows inherited group memberships, assigned roles, permission
  outcomes, Deny precedence, and whether the existing scope policy supplies an unconfigured result.

- **Azure Blob attachment storage foundation.** Admins can select Local, S3-compatible, or Azure Blob
  Storage, configure a private container, and test writes, reads, and deletes with a disposable probe.
  New message attachments record their storage provider. Before the admin saves a provider change,
  legacy records are pinned to the currently active provider so they remain readable. SQLite and
  PostgreSQL migrations add the nullable provider reference. Changing the default does not copy files.

- **Locally generated profile avatars.** Profile settings now offer Identicon, Lorelei, Open Peeps,
  Pixel Art, Shapes, and Thumbs alongside uploaded photos and initials. The browser renders each
  SVG locally; the API stores only the selected style and stable variation seed so the same avatar
  appears across devices. All six bundled styles use CC0 1.0. SQLite and PostgreSQL migrations add
  the nullable style and seed fields.

- **Guest access expiry.** Accepted organization guests receive a 90-day access window. Expired guests
  stop appearing in active guest lists and lose conversation, message, and realtime access; a fresh
  invitation renews access. Guest and organization invitations keep their 14-day lifetime, and the
  guest management view shows each expiry date. SQLite and PostgreSQL migrations backfill existing
  guest records with a new 90-day window.

- **Installation administration permissions.** Separate `roles.*`, `permissions.*`, `groups.*`,
  `providers.*`, and `settings.*` access at both the API and admin UI. Role changes and permission
  grants have separate controls, while group management and role assignment use their own scopes.
  Existing access falls back to the legacy policy until each granular permission is configured on
  a group-assigned role; configured decisions then use group Allow/Deny with Deny taking precedence.

- **Workspace channel permissions.** Workspace administrators with organization role-management
  access can manage workspace roles and groups separately from organization access. Assign active
  workspace members to groups and give those groups `channels.create` and `channels.manage`
  decisions. Until a workspace permission is configured, the existing channel policy applies;
  once configured, only an effective Allow grants access and Deny overrides channel participant or
  workspace administrator status. Workspace permission grants do not carry into other workspaces.

- **Scoped permission catalog foundation.** The administration Roles view and a protected API list
  stable permission keys with installation, organization, or workspace scope. Current permissions
  are marked available and future capability keys are marked planned; planned keys do not authorize
  requests. `private_chats.use` and the organization support permission keys are implemented.

- **Installation access control.** Administrators can create custom installation roles from active
  installation permissions and assign them only to groups. Users receive those roles through group
  membership. Each role permission is Allow, Deny, or unassigned; Deny overrides grants from other
  roles. Existing direct custom-role assignments migrate into per-user groups. Effective grants and
  denials apply on the next request, and access mutations are audited. Workspace-scoped assignments
  remain pending.

- **Organization-scoped roles and groups for private chats.** Owners can create roles and groups in
  the organization's Access tab, assign `private_chats.use` with Allow or Deny, and add active
  organization members to groups. Existing policy remains until a decision is attached to a group;
  after configuration, unassigned members are denied and any Deny overrides Allow. Personal contact
  chats remain independent. SQLite and PostgreSQL migrations add scoped organization/workspace IDs
  to access roles and groups.

- **Organization-scoped support permissions.** Owners can assign `support.access`,
  `support.cases.read`, and `support.cases.manage` through roles attached to groups. Support inbox,
  history, notes, assignment, joining, and case updates enforce those decisions. Existing support
  behavior remains in effect until the organization configures the corresponding permission; Deny
  takes precedence across roles.

- **Organization management permissions.** Organization discovery, settings, member and invitation
  management, access roles and groups, and workspace administration now enforce
  `organization.discover`, `organization.manage`, `organization.members.manage`,
  `organization.roles.manage`, and `organization.workspaces.manage` from group-assigned roles.
  Each key preserves its existing policy until configured; Deny overrides Allow. Effective
  permissions are returned to the organization UI so delegated managers see the controls they can
  use.

- **Organization-context private-chat access.** Organization owners and administrators can require
  both participants to share a workspace team before starting a private chat from that organization.
  The rule is checked again while the live chat is used and takes effect when membership changes.
  Personal contact chats stay independent of organization policy.

- **Organization SSO.** Owners and administrators can configure OIDC after verifying a company
  domain, rotate the protected client secret, and copy the organization's sign-in URL. Members can
  sign in through the provider when it returns a verified email matching that domain. Existing
  accounts are linked by exact confirmed email; new accounts are created only when automatic
  enrollment is explicitly enabled. This adds an SSO option and does not force members to use it.

- **Explicit domain-based enrollment.** Organization owners and administrators can opt in after
  domain verification. Only accounts with confirmed email addresses matching the verified domain
  join, at the member role, with access to the first workspace. The setting is off by default.

- **Verified organization domains.** Owners and administrators can prove domain ownership with a
  DNS TXT record checked through the server's configured DNS resolvers. Automatic enrollment remains
  off; domain verification alone never adds members.

- **Guided organization setup.** Owners and administrators get a checklist for organization branding,
  the first workspace, and inviting teammates with roles, linked to the existing organization controls.
- **Support queue provider settings.** Installation administrators can select Database or Redis in
  Providers. Database is the default; the Redis connection is masked and saved changes require a
  server restart.
- **Transactional support routing outbox.** Website support case creation and updates now persist a
  stable routing event in the same database save. SQLite and PostgreSQL migrations add the outbox
  table, leaving cases and conversation history authoritative in the database.
- **Database and Redis support routing workers.** Database is ready by default; Redis Streams can be
  selected for durable relay and consumer-group processing. Failed work is retried with backoff and
  retained in the database outbox for recovery.
- **Claim from the support queue.** Agents can take an open unassigned conversation directly from
  its inbox row. The queue count and assignee refresh after the claim.
- **Unassigned support queue.** The support inbox now shows a separate count for open conversations
  without an assignee and provides a one-click filter to work that queue. The count respects the
  caller's existing conversation visibility.
- **Widget setup preview.** Organization administrators see the website chat update as they edit
  its visitor-facing title, welcome message, accent colour and corner. The local preview does not
  create a visitor session.
- **Demo data loads with progress.** *Populate demo data* now starts the load in the background and
  shows a progress bar for each part (people, companies, contacts, groups and direct chats, channels,
  messages, activity items, support conversations and profile photos) and an overall percentage.
  When every part reaches 100%, a dialog shows what is loaded and how to sign in as a demo person;
  *OK* hides the progress. Reopening the page while a load runs picks the progress up again.
- **API:** `POST /api/v1/admin/demo-data/jobs` starts a load and returns at once (202);
  `GET /api/v1/admin/demo-data/jobs/current` reports it with progress per part. Only one load runs at
  a time. `POST /api/v1/admin/demo-data` still waits for the result, and clearing demo data during a
  load is refused with `demo_data_loading` (409).
- **Clearing demo data shows progress too.** After the confirmation, clearing runs in the background
  with a bar per part (files and profile photos, messages and activity, conversations, companies,
  people and their contacts). The part being worked on moves while its count is pending. A
  *Demo data removed* dialog then lists what was removed; *OK* hides the progress. The API starts it
  with `POST /api/v1/admin/demo-data/jobs?action=clear`; job responses carry `kind` (`load` or
  `clear`) and, once clearing completes, `removed`. `DELETE /api/v1/admin/demo-data` still waits for
  the result. Loading while clearing is refused with `demo_data_clearing` (409).

### Changed

- **Code base renamed to Audorix.KnockTwice.** Namespaces, projects, folders and the solution
  (`Audorix.KnockTwice.slnx`) now use the product name. Installations are not affected: the database,
  sign-ins, website-chat signing secrets and push subscriptions carry over unchanged, and the API
  file is still `Audorix.ChatX.Api.dll`, so systemd units and the `migrate` and `grant-role` commands
  keep working.
- **Log categories** now start with `Audorix.KnockTwice`. If you filter logs with
  `Logging:LogLevel:Audorix.ChatX`, use `Logging:LogLevel:Audorix.KnockTwice` instead.

### Fixed

- **Profile photos everywhere a person is shown.** Administration (user list, user details,
  organization members, audit log) and the private chat invitation showed initials even for people
  with a photo. The admin API now returns `photoUrl` for users and organization members and
  `actorPhotoUrl` for audit entries. Groups and channels keep their initials.
- **Loading demo data no longer appears to hang.** The button stayed on *Please wait* because the
  load ran in one request that could outlast the browser or a proxy. Loading also took several
  minutes because each of the 300 demo profile photos was saved while all the just-loaded data was
  still tracked; a full load now takes about a minute.

## [1.0.0] - 2026-11-25

The first stable release, under the product name **Knock Twice**. It contains everything since 0.1.0:
the UI redesign ([delivery record](docs/releases/ui-redesign.md)),
Phase 24, throughput ([delivery record](docs/releases/phase-24-throughput.md)),
Phase 23, send-path speed ([delivery record](docs/releases/phase-23-send-path.md)),
Phase 22, performance ([delivery record](docs/releases/phase-22-performance.md)),
Phase 21, release readiness ([delivery record](docs/releases/phase-21-release-readiness.md)),
Phase 20, drafts, scheduled messages and reminders ([delivery record](docs/releases/phase-20-planning.md)),
Phase 19, rich text ([delivery record](docs/releases/phase-19-rich-text.md)), Phase 18, message
tools ([delivery record](docs/releases/phase-18-message-tools.md)), Phase 17,
mentions ([delivery record](docs/releases/phase-17-mentions.md)), Phase 16, reactions and
threads ([delivery record](docs/releases/phase-16-reactions-threads.md)),
Phase 15, notifications ([delivery record](docs/releases/phase-15-notifications.md)), Phase 14,
message search ([delivery record](docs/releases/phase-14-search.md)), and Phase 13, 1.0 hardening
([delivery record](docs/releases/phase-13-hardening.md)).

### Changed (1.0.0)

- **New name and logo: Knock Twice, by Audorix.** The app, page titles, sign-in and home pages,
  emails (subjects, signatures and the default sender name), push notifications and the API
  documentation use the new name, with a new logo and browser icon. The code base keeps
  **Audorix.ChatX**: namespaces, projects, packages, the `ChatXWidget` JavaScript API, `X-ChatX-*`
  headers and data-protection names are unchanged, so existing installations, sign-ins, stored
  secrets and embedded website chats keep working.
- **No more browser dialogs:** every confirmation (disable or delete an account, remove a member or
  guest, leave or archive a channel, leave a group or organization, delete a message or team, block
  someone, rebuild the search index, replace a widget secret, clear demo data) asks in the app's own
  dialog, with a title, an explanation and a clear action; the safe choice has focus. Deleting an
  organization asks you to type its name in that dialog instead of a browser prompt.
- **Organization and channel pages** use the page header with a breadcrumb like the other pages.
- **Unknown addresses** show "Page not found" with a way home instead of the home page; a trailing
  slash no longer matters.
- **Docker:** the web image and the production Compose file have a health check (nginx and the API
  behind it). CI uses Node 24 like the image and type-checks the website chat package.
- **Organization page redesign:** a header with the organization's picture, background image, name,
  role and counts, then tabs for Profile, Members, Workspaces, Channels & guests, Website chat and
  Settings (only those your role can use; the tab is in the address). The Profile tab has the name,
  picture and background image, "At a glance" counts and quick actions. Owners and administrators
  set the **picture** (square, up to 1 MB) and the **background image** (wide, 4:1, up to 2 MB) in a
  crop dialog; the organizations list shows the picture. API: `photoUrl`/`bannerUrl` on
  organizations, `POST`/`DELETE`/`GET /api/v1/organizations/{id}/photo|banner`; deleting an
  organization deletes both files. Migration AddOrganizationImages.
- **Contact profile drawer redesign:** photo and status at the top, Message and View full profile
  side by side, contact details with one-click copy for the email address and Display ID, shared
  organizations and the contact date; Remove contact and Block contact are under "Manage contact".
  "View full profile" opens a new page (`/person?id=`) that also shows profile links.
- **Display ID:** every account has a unique `@handle`, made from the name the first time it is
  needed (`@aaronmedina`, then `@aaronmedina2`), changeable in My profile. **Email sharing:** a new
  "Show my email address to my contacts" switch (off by default; on for demo people); otherwise the
  drawer says "Email not shared". API: `handle` on `GET /api/v1/users/me` and in
  `PUT /api/v1/users/me` (400 `handle_invalid` or `handle_taken`), `shareEmailWithContacts` in the
  preferences, `GET /api/v1/contacts/{userId}/details`. Migration AddDisplayIdAndEmailSharing.
- **Back to your last chat:** Chats remembers the conversation you had open (in this browser, per
  account). On wide screens it opens again with its messages; on phones the list shows it selected.
- **Sign out** button beside the profile gear at the bottom of the sidebar (wide screens; phones
  sign out from My profile).
- **Landing page on phones held upright** goes straight from the introduction to the features,
  without the chat preview.
- **Phones:** Support, Private and Admin moved from the bottom tab bar into a "More" (⋯) menu at
  its end, which shows the private chat invitation count.
- **Pre-release fixes:** Escape in a confirmation or photo dialog no longer also closes the panel it
  was opened from; Tab stays inside those dialogs; focus returns to the "…" menu button after
  Cancel; the typed organization name is compared ignoring case, as on the server. Blocking from a
  full profile opens the Blocked tab. Addresses ending in "/" (and `/index.html`) are corrected, so
  the chat layout and the highlighted menu item follow. The phone "More" menu and "Manage contact"
  work with the keyboard. The crop frame stays covered when the window resizes. Demo data: an
  avatar file that is too large or not an image is skipped instead of failing the whole load; a
  demo person who removed their photo or stopped sharing their email keeps it that way. Display
  IDs: two tabs opening at once can no longer give someone a numbered ID by mistake, and only a
  real clash reports "already taken". Typing straight after picking an @mention, an emoji or a
  formatting button no longer lands in the wrong place: the cursor is placed before the next key
  instead of one frame later. Addresses starting with "//" no longer show a blank page (they are
  corrected like other addresses). The typed organization name is compared the same way in every
  browser language. A locked avatar file is skipped like a broken one. The administration's
  organization list shows organization pictures (`photoUrl`, `GET
  /api/v1/admin/organizations/{id}/photo`). CI uses the v5 GitHub actions and lists failing .NET tests
  on the run page.
- **Version 1.0.0:** `GET /api/v1/meta` reports product `Knock Twice` and stage `stable`; Docker
  image tags are `1.0.0`.
- **Upgrading from 0.1.0:** back up, then run `migrate` (see
  [database-migrations.md](docs/database-migrations.md)). Release 1.0.0 adds these migrations on
  both databases: AddChangeLog, AddConversationPins, AddChannelArchiving, AddSupportNotesAndSubjects
  and AddProfilePhotosAndLinks, besides those listed under each phase below. Emails sent with the
  default sender name now come from "Knock Twice"; a sender name you configured stays.

### Changed (UI redesign)

- **New look:** calmer surfaces in light and dark (slate greys instead of near-black), the chat fills
  the window edge to edge, teal bubbles for other people and grey for your own, and a cleaner message
  box.
- **Message actions** appear as small icons beside a message on hover, tap or keyboard focus instead
  of a row of links under every message.
- **Signed-out pages** have a slim top bar and centred content; the home page introduces the product.
- **Sidebar:** on wide screens a labelled sidebar with a Workspace section and your name and status
  at the bottom (icon rail on medium windows, tab bar on phones).
- **Contacts page:** tabs for contacts, requests and blocked people; filter, status and sort; a table
  with shared organizations, a Message button and a "…" menu; paging; a profile side panel.
  `GET /api/v1/contacts` now includes `sharedOrganizations`.
- **Messages page:** a conversation list with search, All/Unread/Groups chips, your own **pinned**
  conversations on top and last-message previews; a chat header with participants, search and a
  menu; **Messages / Shared files** tabs; day separators and a "new messages" divider; names and
  times above bubbles, read receipts below; a composer box with attach, emoji, formatting and a
  send button with "send later". API: `pinned` and `lastMessage` on conversation summaries,
  `PUT /api/v1/conversations/{id}/pinned` and `GET /api/v1/conversations/{id}/files`
  (database migration `AddConversationPins`).
- **Activity page:** tabs with icons and counts (Mentions, Saved messages, Scheduled, Reminders);
  mentions grouped by day with search, All/Unread, a conversation filter and order, "Mark as read"
  per mention and "Mark all as read"; a "Coming up" column with the next reminders and scheduled
  messages.
- **Administration:** a page header with the environment and version; underlined section tabs; an
  installation overview with Users, Organizations and Registration cards (with links to their
  sections), the providers in use (a warning while malware scanning is off), installation details
  and shortcuts to roles, settings and the audit log. Links appear only for sections you may open.
  **Users:** status and role filters, sorting, a table (status, installation role, last sign-in,
  sessions, organizations), Manage and a "…" menu (view details, manage roles, sign out, confirm
  email, disable or enable, delete), a details panel with role switches, 8/25/50 per page.
  **Organizations:** search, sorting (name, most members), a table with members and creation date,
  and members in a side panel (rename, roles, remove, delete for administrators). **Roles:** role
  cards with member counts and a permission comparison that shows that no role grants access to
  conversations. API: `role` and `sort` on `GET /api/v1/admin/users` (and `filter=enabled`),
  `sort` on `GET /api/v1/admin/organizations`.
- **Administration settings, providers and audit log:** **Settings** has a group list with "Find a
  setting", section cards in two columns with units and readable durations and sizes, an optional
  view of where each value comes from, and a save bar with the number of unsaved changes and
  Discard. **Providers** shows a card per provider (database, email, CAPTCHA, storage, scanning,
  search) with its state and Configure; the panel shows only the chosen provider's fields, a test
  card (email sends a test to your own address) and, for search, the index rebuild. The database
  is read-only there. **Audit log:** search (action, actor, target), action category, outcome and
  date filters, newest or oldest first, event titles with icons, expandable details with a copy
  button, 8/25/50 per page and the retention period. API: `from`, `to`, `q`, `skip` and
  `order=oldest` on `GET /api/v1/admin/audit`, and `total` when paging with `skip`.
- **Private chat invitations:** while waiting, the sender sees "Waiting for …" with an "Awaiting
  response" state, when the invitation expires, that nothing has been shared, and the rules as four
  cards. Cancelling asks in a dialog ("Cancel this invitation?", Keep waiting / Cancel invitation)
  instead of the browser's confirm box, then shows "This invitation is closed" with the way back to
  conversations or private chats. Ending an active private chat asks the same way ("End this
  private chat?", Keep chatting / End and erase).
- **Conversations:** "Private chat" in a conversation's "…" menu invites the other person to a
  private chat. In a group or channel it lists the other members to choose one, since a private chat
  is always between two people. Not offered in website chats.
- **Demo profile photos:** loading demo data gives demo person N the picture `avatar-NNN.jpg` from
  `DemoData:AvatarsPath` (in development, the 300 pictures in `Demo/avatars`). It is idempotent and also
  fills in photos on demo data loaded earlier; people who already have a photo keep it. Clearing demo
  data removes the photos too. The counts gain `photos`.
- **Profile sessions:** the list now reloads when the Sessions tab opens and when you return to the
  window, so a sign-in from another browser appears without reloading the page.
- **Contacts:** "Start private chat" in a contact's "…" menu sends the private chat invitation
  and opens the chat, which waits for the contact to accept.
- **Landing page and sign-in:** signed-out visitors see "Your conversations. Your team. Your
  space." with a picture of the app, four features, a one-line service status and what the preview
  includes (folded). The top bar has Features (or Back to home), a light/dark switch remembered in
  this browser, the language and the account buttons; the footer has the languages and the
  license. Sign-in, registration and recovery use a two-panel card ("A better place to connect."
  beside the form); sign-in says "Welcome back", has placeholders, a show/hide password button and
  "New to ChatX? Create an account".
- **Home (welcome page):** a Home item in the sidebar; the date, development tools (administrators
  on development installations) and the connection state at the top; "Welcome back" with Open chats
  and New conversation; shortcuts to people, channels, saved messages and your profile; recent
  conversations with previews and unread counts; what needs your attention (unread mentions,
  contact requests, the next reminder); your workspaces; a "Make it yours" nudge until you have a
  photo and links. Administrators get a **Development tools** panel with the service status, demo
  data (counts as tiles) and what this build contains. Signed out, the page keeps the product
  introduction.
- **My profile:** a header with your photo, name, verified email and how others see you;
  **Profile · Media & links · Notifications · Security · Sessions** tabs. Profile has the details
  (name, email, photo), theme cards and language, and a sessions summary.
- **Profile photos:** an editor to drag, zoom and rotate the image, with previews at 120, 40 and
  24 px; the browser crops it to a 512 px square before uploading. The photo replaces the initials
  everywhere people appear; "Use initials" removes it. API: `avatar.photoUrl`,
  `POST`/`DELETE /api/v1/users/me/photo`, `GET /api/v1/users/{id}/photo`.
- **Media & links:** up to 10 links (GitHub, LinkedIn, YouTube, Instagram, X, website) with
  Contacts or Only me visibility, reordering by drag or keyboard, a preview of what contacts see;
  contacts see them in the contact profile panel. API: `GET`/`PUT /api/v1/users/me/links`,
  `GET /api/v1/users/{id}/links`. Database migration `AddProfilePhotosAndLinks`.
- **Support inbox:** Open, Pending and Resolved tabs with counts; search, assignment and "assigned
  to me" filters, oldest waiting or newest first; the list beside the selected conversation
  (subject, preview, channel, assignment, unread); the conversation with its status, assignee and
  start time, messages, day separators and **internal notes** for the team; a composer with
  Reply and Internal note. New **Pending** status (waiting for the customer; their next message
  opens it again) and a **subject** for support conversations. API: `GET
  /api/v1/organizations/{id}/support/inbox` (page, totals, previews), staff history, join,
  subject and notes under `/api/v1/support/conversations/{id}`. Database migration
  `AddSupportNotesAndSubjects`.
- **Demo data:** 500 support conversations with replies, internal notes, every status and
  assignments; the administrator who loads it becomes a support agent in their demo companies. The
  demo data counts gain `support`.
- **Smaller start-up download:** Spanish texts load only when Spanish is used (start-up JavaScript
  159 kB instead of 182 kB gzip).
- **Tab title fix:** the unread count in the browser tab title stays after the app applies your
  language (it could disappear until the next new message).
- **Organizations page (follow-up):** "Organization" under each name (the creation date shows on
  hover), the create panel shown beside the list on wide screens, your own organization's row
  highlighted, clearer Manage/Open buttons.
- **Private chats page:** a page header with a "Session only" badge; when no private chat runs, an
  explanation with "Open conversations" and three facts (one sign-in session, outside chat
  history, this browser only); running chats listed with their state. The invitation is a card
  (person, state, the rules as rows with icons, the screenshot note, Cancel / Send invitation); the
  waiting and incoming-invitation screens use the same card.
- **Organizations page:** All organizations · Owned by me · Member tabs with counts, search,
  sorting, a table with your role and Manage (owners and administrators) or Open, eight per page,
  and a "Create an organization" panel beside the list (open when you have none).
- **Channels page:** organization and workspace bar; **All channels · Joined · Discover · Archived**
  tabs with counts; search, visibility filter and sorting (recently active, name, most members); a
  table with channel icon, Joined/Not joined/Private tags, description, members, last activity,
  Open or Join channel and a "…" menu (manage, archive or restore, leave); "New channel" in a side
  panel. Compact rows on phones. Without a choice in the address it opens the organization and
  workspace of your most recently active channel (before, it opened your first organization, which
  could have no channels, so demo channels seemed missing).
- **Channel archiving:** managers archive a channel (read-only: history stays, no posting,
  editing, reacting, joining or adding people) and restore it. `PUT /api/v1/channels/{id}/archived`,
  `archivedAtUtc` on channels and conversation summaries, an `archived` history entry, error
  `channel_archived`; database migration `AddChannelArchiving`.
- **Demo data:** 300 more channels (800 in all; everyone is in at least 10) and activity: mentions,
  saved messages, reminders and scheduled messages, 500 items for the administrator who loads it and
  50–100 for every demo person, with recent mentions unread. Loading again extends an existing demo
  installation. The demo data counts gain `activity`.
- **Search page:** a search card with conversation, sender and date filters shown as removable
  chips; **All results · Messages · Files** tabs with totals; newest or oldest first; result cards
  with highlighted words, files, "View in conversation" and save; a **Message context** panel with
  the messages around the selected result (a slide-over on smaller screens). Opening search from a
  conversation now starts filtered to it. API: `counts` and `order=oldest` on
  `GET /api/v1/search`, results carry `saved`, and
  `GET /api/v1/conversations/{id}/messages/{messageId}/context`.

### Changed (Phase 24)

- **Busy groups:** messages sent to the same conversation at the same moment wait for each other
  for a few milliseconds instead of failing and retrying; positions stay strictly in order, without
  gaps.
- **Push notifications** are prepared per batch instead of per message (fewer database reads).

### Changed (Phase 23)

- **Faster sending:** a text message runs 8 database statements instead of 22 (it is described once
  and published from memory), and an active session is re-read at most every 15 seconds.
- **Fewer "try again" errors in busy groups:** simultaneous sends retry up to 8 times with a short
  random pause before answering 409 (was 3).
- **Sign-out on other servers:** with several API instances, a revoked session can still be accepted
  by another instance for up to 15 seconds (same server: at once).

### Added (Phase 22)

- **Reconnect catch-up:** after a dropped connection the web app fetches what changed while it was
  away (`GET /api/v1/changes?since=`): new, edited and deleted messages and reactions appear without
  a reload. Over 500 changes, or after 24 hours, it reloads instead.
- **Paged conversation list:** `GET /api/v1/conversations/page` (50 at a time, at most 200); the web
  app shows "Show more conversations". The unpaged list is unchanged.
- **Load test:** `tools/Audorix.ChatX.LoadTest` measures a test installation against the capacity
  targets (2,000 connected people, 100 messages a second, p95 send < 300 ms, p95 history < 200 ms).

### Changed (Phase 22)

- **Presence:** you now see online status of your contacts and of people you share a direct chat or
  group with. Sharing an organization alone no longer shows it (in large organizations announcing
  everyone to everyone overloaded the server). Channels and website chats do not count.

- **Faster first load:** pages are downloaded when first opened and the realtime client only after
  sign-in; the first download fell from 182 kB to 167 kB gzip. CI fails when it grows past 180 kB
  (`npm run check:bundle`).

### Added (Phase 21)

- **Several API instances (optional):** set `ScaleOut:Redis` to a Redis connection string to share
  realtime events (SignalR backplane), presence and sign-in/visitor rate limits between instances.
  Off by default; readiness reports Redis when on. Private chats still need a single instance.
- **Session purge:** sign-in sessions that ended more than `Retention:ClosedSessionDays` (30) days ago
  are deleted, with those browsers' push subscriptions (Admin → Settings → Data retention).
- **CI:** `.github/workflows/ci.yml` runs the .NET tests (SQLite and PostgreSQL) and the web checks.

### Changed (Phase 21)

- Sign-in rate limiting counts through the same counter as the visitor limits (sliding window on a
  single server, shared fixed window with Redis); limits and settings are unchanged.

### Added (Phase 20)

- **Drafts on every device:** unsent text and its reply target are saved per conversation and thread
  and marked "Draft" in the conversation list (`PUT …/draft`, `GET /api/v1/drafts`).
- **Send later:** under the message box, pick in 20 minutes, 1 or 3 hours, tomorrow, next Monday or a
  custom time (up to 30 days). The **Scheduled** tab lists them to edit or cancel; a message that
  cannot be sent at its time stays there with the reason (`POST …/scheduled`, `/api/v1/scheduled`).
- **Reminders:** **More → Remind me…** on a message. At the time you get a notice in the app, a push
  notification and, when you are away, an email; the **Reminders** tab lists them until you mark
  them done (`POST …/messages/{id}/reminder`, `/api/v1/reminders`).
- The Mentions navigation item is now **Activity** (Mentions, Saved, Scheduled, Reminders); its badge
  counts unread mentions and due reminders. Setting `Planning:DispatchInterval` (15 s).

### Upgrade notes (Phase 20)

- Migration `AddPlanning` adds `message_drafts`, `scheduled_messages`, `scheduled_message_files` and
  `reminders`.

### Added (Phase 19)

- **Formatting in messages:** `**bold**`, `_italic_`, `~~strike~~`, `` `code` ``, code blocks,
  `> ` quotes, lists and links, shown formatted in conversations, threads and the website widget.
  Links open in a new tab; only http, https and mailto are clickable. Mentions are highlighted.
- **Formatting toolbar and shortcuts** in the composer: Ctrl/Cmd+B, I, E (code), K (link),
  Ctrl/Cmd+Shift+X (strikethrough).

### Changed (Phase 19)

- Emails, push notifications and reply previews show messages without formatting markers.
  Messages are stored exactly as typed; nothing to migrate.

### Added (Phase 18)

- **Pinned messages:** **More → Pin** on a message (either person in direct conversations, owners and
  administrators in groups and channels; up to 50). A "pinned" entry appears in the history and a
  "N pinned" button lists them (`GET …/pins`, `PUT …/messages/{id}/pin`).
- **Saved messages:** **More → Save** keeps a private bookmark; the **Saved messages** tab on the
  Mentions page lists them while you can still read them (`PUT …/messages/{id}/saved`, `GET /api/v1/saved`).
- **Forwarding:** **More → Forward** sends a copy (text and files) to another of your conversations,
  marked "Forwarded from {author}", optionally after a comment (`POST …/messages/{id}/forward`).
- **Jump to message:** mentions, search results, saved and pinned messages open the conversation at
  the message and highlight it.

### Upgrade notes (Phase 18)

- Migration `AddMessageTools` adds `message_pins`, `saved_messages` and
  `conversation_events.forwarded_from_user_id`, and relaxes the history check constraint for
  "pinned" entries.

### Added (Phase 17)

- **Mentions:** type `@` in a message (or thread reply) to pick a participant; `@everyone` and
  `@here` notify the whole group or channel (or those online). In groups and channels with more than
  20 people only owners and administrators can use them (`Messaging:EveryoneMentionLimit`).
- **Mentions view** (`/mentions`, `GET /api/v1/mentions`): messages that mention you, newest first,
  with unread state and a badge in the navigation.
- **Notification levels** per conversation: All messages, Only mentions, or Nothing
  (`PUT …/settings { notificationLevel }`). Push, email and in-app notifications follow them.

### Changed (Phase 17)

- **Mute became "Only mentions"**: the Mute button is replaced by the notification level, and muted
  conversations still notify you when you are mentioned. Choose "Nothing" for complete silence. The
  API keeps `muted` (true for anything but "all") and still accepts `{ muted }`.

### Upgrade notes (Phase 17)

- Migration `AddMentions` replaces `conversation_participants.muted` with `notification_level`
  (muted conversations become `Mentions`) and adds `message_mentions`.

### Added (Phase 16)

- **Emoji reactions:** **React** on any message (six quick emoji, more, or any emoji typed in); at
  most 20 different emoji per message; click a reaction to add or remove yours. Live for everyone
  (`PUT …/messages/{id}/reactions`, realtime event `ReactionChanged`).
- **Threads:** **Reply in thread** opens a side panel; replies stay out of the conversation unless
  "Also send to the conversation" is ticked. Messages show "N replies" with your unread count.
  Follow or stop following; followers are notified about replies
  (`GET …/messages/{id}/thread`, `POST …/thread/read`, `PUT …/thread/follow`; `threadRootId` and
  `alsoInConversation` when sending).
- Not available in website chats or private chats.

### Upgrade notes (Phase 16)

- Migration `AddReactionsAndThreads` adds the thread columns on conversation entries and the
  `message_reactions` and `thread_follows` tables. Existing messages are unaffected.

### Added (Phase 15)

- **Email notifications:** messages still unread 15 minutes after they arrived are emailed in one
  batch, at most hourly; each person can choose daily emails or switch them off. Text only with
  message previews on.
- **Web Push:** "Notifications in this browser when ChatX is closed" on the account page; encrypted
  payloads (RFC 8291) with VAPID (RFC 8292); a service worker at `/sw.js`. Push stops when the
  browser's sign-in ends.
- Live switches `Notifications:EmailEnabled` and `Notifications:PushEnabled`, plus the delay and interval.

### Upgrade notes (Phase 15)

- Migration `AddNotifications` adds the email preference (default batched), the per-participant
  "notified up to" position (set to the current end of every conversation, so nothing old is
  emailed), push subscriptions, the push queue and the VAPID key table.
- People start receiving notification emails after the upgrade; check the email provider first.

### Added (Phase 14)

- **Message search** (`GET /api/v1/search`, **Search** in the web app):
  - every word matches the start of a word, ignoring case and accents, in message text and attachment file names;
  - filters by conversation, sender, dates and files, with highlighted results and a quick jump to conversations by name;
  - only what the person can read: their conversations, from their join, never deleted messages.
- **Search providers:** the database (SQLite FTS5 or PostgreSQL full-text, the default) or OpenSearch
  (`Search:Provider`, **Admin → Providers → Message search**). Index status and rebuild for
  administrators; `Search:Enabled` switches search off live.

### Changed (demo data, before Phase 15)

- **Populate demo data** now loads 300 people, 50 companies, about 960 contacts, 150 groups, about
  330 direct conversations, 500 channels and about 12,500 messages over the last 30 days. It is still idempotent and
  extends demo data loaded by earlier versions instead of duplicating it.
- Every demo account uses the password `Demo123!`; accounts from earlier loads are switched to it.
- **Clear demo data** (`DELETE /api/v1/admin/demo-data`) removes only demo data, flagged by the new
  `is_demo` column (migration `AddDemoFlags`; earlier demo data is flagged by the migration).

### Upgrade notes (Phase 14)

- Migration `AddMessageSearch` adds `message_search` (with an FTS5 table and triggers on SQLite, or a
  generated `tsvector` column with a GIN index on PostgreSQL) and `search_queue`, and queues every
  existing message. The API indexes them in the background after the upgrade; until it finishes,
  older messages may be missing from results.

### Added

- **Account deletion:**
  - People delete their own account after confirming their password.
  - Administrators delete accounts from **Admin → Users**.
  - Personal data is erased; messages stay and show "Deleted user" (localized).
  - Refused while the person is the only owner of an organization or the last administrator.
- **Organization deletion** by owners (on the organization page) and administrators, with
  everything in it, including files.
- **Data retention** (**Admin → Settings → Data retention**, `Retention:*`):
  - inactive anonymous website visitors after 90 days;
  - never confirmed accounts after 30 days;
  - optionally, messages and their files older than a chosen number of days.
- **Backup and restore guide** ([docs/backup-restore.md](docs/backup-restore.md)) and
  `scripts/restore-drill.ps1`, which practises a restore on throwaway data with SQLite or PostgreSQL.
- `@audorix/chatx-embed` is ready to publish to npm (`npm pack` builds it; license included).

### Changed

- Direct conversations with someone who deleted their account stay readable but accept no new
  messages (`403 recipient_deleted`).
- User summaries in the API carry `deleted: true` for deleted accounts.
- ADR-020 (release boundaries) is accepted; the discovery and presence defaults are confirmed.

### Upgrade notes

- Migration `AddAccountDeletion` (both databases) adds `deleted_at_utc` to `users` and
  `user_profiles` and a `created_at_ticks` column with an index to `conversation_events`, filled
  from existing rows. Run `migrate` as usual.
- Retention starts five minutes after the API starts. With the defaults it removes anonymous
  visitors not seen for 90 days and accounts left unconfirmed for 30 days. Set
  `Retention:VisitorInactiveDays` or `Retention:UnconfirmedAccountDays` to `0` before upgrading
  to keep them.

## [0.1.0] - 2026-11-23

First public release. Delivery records for each phase are in [docs/releases](docs/releases).

### Added

- **Platform:**
  - ASP.NET Core (.NET 10) API with a React/TypeScript web app.
  - SQLite or PostgreSQL with separate migrations and an explicit `migrate` command.
  - Health endpoints.
  - RFC 9457 errors with stable codes.
  - English and Spanish.
  - OpenAPI document and Swagger UI in Development.
- **Setup wizard:** database, email, first administrator and options in the browser, protected by a
  setup code from the server log.
- **Accounts:**
  - Registration with email confirmation (SMTP or Postmark).
  - Password reset.
  - Google and Microsoft sign-in.
  - Cloudflare Turnstile.
  - Revocable sessions, lock-out, rate limits and CSRF protection.
- **Organizations and contacts:** invitations, roles, workspaces, contacts with requests and blocking,
  privacy-preserving people search.
- **Realtime:** SignalR presence, typing indicators and live updates across devices.
- **Conversations and messaging:**
  - Direct and group conversations, with history from each member's join.
  - Replies, edits, deletions, idempotent sends.
  - Delivered/read receipts and unread counts.
  - A transactional outbox for at-least-once delivery.
- **Attachments:**
  - Content-checked files on disk or in S3-compatible storage.
  - Optional ClamAV scanning and quarantine.
  - Cleanup of abandoned uploads.
- **Private chats:** one-to-one, in memory only, ending with the initiator's session and leaving
  nothing behind.
- **Chat-first web app:** navigation rail and tab bar, notifications, desktop notifications,
  System/Light/Dark themes.
- **Administration:**
  - Live settings and provider configuration.
  - User and organization management.
  - Administrator and Auditor roles.
  - An audit log.
- **Website chat:**
  - Embeddable widget (`widget.js`) in an isolated frame, with origin restrictions.
  - Anonymous or server-signed identified visitors (HS256), with visitor rate limits.
  - React package `@audorix/chatx-embed`.
- **Business communication:**
  - Public and private channels in workspaces.
  - Teams.
  - Guests limited to single channels.
  - Organization-specific settings.
  - A support inbox with agents, assignment and open/closed status.
- **Deployment:**
  - Docker images.
  - Development Compose profiles (SQLite, PostgreSQL with Mailpit).
  - A production Compose profile behind a TLS reverse proxy.
  - `Network:TrustedProxies` for real client addresses behind proxies.
- **Documentation:**
  - Installation, Docker deployment, configuration, migrations and the API guide with an OpenAPI
    reference.
  - Architecture and ADRs.
  - Contribution guide, security policy and third-party license review.
  - An embedding example.

### Known limitations

- **Single API instance:** realtime connections, rate limits, private chats and widget connections
  live in one process. Scaling out needs a SignalR backplane and shared rate limiting.
- **Not yet available:** email and push notifications, channel archiving, and support SLAs, tags and
  automation.
- **Data deletion:** account deletion and data-retention policies are still to be decided
  (delivered in Phase 13, see Unreleased).

[Unreleased]: https://github.com/Audorix/KnockTwice/compare/v1.2.1...HEAD
[1.2.1]: https://github.com/Audorix/KnockTwice/compare/v1.2.0...v1.2.1
[1.2.0]: https://github.com/Audorix/KnockTwice/compare/v1.1.0...v1.2.0
[1.2.0-rc.2]: https://github.com/Audorix/KnockTwice/compare/v1.2.0-rc.1...v1.2.0-rc.2
[1.2.0-rc.1]: https://github.com/Audorix/KnockTwice/compare/v1.1.0...v1.2.0-rc.1
[1.1.0]: https://github.com/Audorix/KnockTwice/compare/v1.0.0...v1.1.0
[1.0.0]: https://github.com/Audorix/KnockTwice/releases/tag/v1.0.0
[0.1.0]: https://github.com/Audorix/KnockTwice/releases/tag/v0.1.0
