# Knock Twice Roadmap

Knock Twice by Audorix is a self-hosted messaging platform for team conversations, customer support, and collaboration with clients and partners. This roadmap describes the next five planned releases. The numbers show the order of delivery and are independent of software version tags. Scope and timing may change as we learn from pilots.

## Next: the mobile app in the stores

This comes before the rest of Release 5 (from Phase 93) and before peer-to-peer. The phases keep their
numbers and are described in the linked sections.

| Step | What | Phases |
| :-- | :-- | :-- |
| **1** | Secure the new name and its domains, and open the Google and Apple developer accounts | [147](#renaming-to-ruentis) |
| **2** | The basics people miss first: start chats, block and report, edit, delete and copy, work offline, every way to sign in, and checks that app and server versions fit | [130-135](#completing-the-mobile-app) |
| **3** | Notifications for every company's server, on the new addresses | [148](#renaming-to-ruentis), [125-126](#one-mobile-app-for-every-server) |
| **4** | Protect the server's keys, and have outside experts test the product | [159, 163](#encryption-and-security-review) |
| **5** | The new name, icon and identifier in the app, then the public release in both stores | [151](#renaming-to-ruentis), [75](#release-3-mobile-and-shared-media) |

Steps can overlap: the name search, the accounts and finding a security tester take time but little
development.

## Planned releases

| Release | Focus | What it makes possible |
| :-- | :-- | :-- |
| **1** | [Company setup and access](#release-1-company-setup-and-access) | Set up a workspace, control access, send formatted messages and code snippets, and manage support chats in a flexible desktop layout. |
| **2** | [Customer support desk](#release-2-customer-support-desk) | Turn website conversations into support cases a team can manage together. |
| **3** | [Mobile and shared media](#release-3-mobile-and-shared-media) | Keep up with conversations on mobile and find or play shared media in context. |
| **4** | [Partner collaboration and data control](#release-4-partner-collaboration-and-data-control) | Work with external partners, connect company drives and business systems, and move or recover conversation data. |
| **5** | [AI for conversations and business teams](#release-5-ai-for-conversations-and-business-teams) | Translate messages, turn recordings into searchable notes, and give teams specialized assistants, including a support agent that can work with tickets. |

## More planned work

These run alongside the releases or after them. The phase numbers show where to find each part on this
page, not the order of the work; each section says what comes first.

| Phases | Focus | What it makes possible |
| :-- | :-- | :-- |
| **112-124** | [Peer-to-peer communication](#peer-to-peer-communication-candidate) | Direct chats, files, audio and video calls between two people. A candidate, not scheduled yet. |
| **125-146** | [Mobile app](#mobile-app) | One app for every company's server, with notifications, and the features the app still lacks. |
| **147-154** | [Renaming to Ruentis](#renaming-to-ruentis) | The new name and domains, without breaking existing installations. |
| **155-158** | [Two-step sign-in](#two-step-sign-in) | Protect accounts with codes from an app, recovery codes and passkeys. |
| **159-163** | [Encryption and security review](#encryption-and-security-review) | Protect stored secrets, files and backups, and have outside experts test the product. |
| **164-167** | [Company accounts and compliance](#company-accounts-and-compliance) | Access that ends when someone leaves the company, personal data requests and legal hold. |
| **168-171** | [Imports, bots and desktop app](#imports-bots-and-desktop-app-candidates) | Moving from Microsoft Teams, messages from other systems, and an app for Windows and Mac. Candidates, not scheduled yet. |
| **172** | [Standby chat](#standby-chat) | Keep a company talking on its own server when its usual chat service is down. |
| | [Branding removal](#branding-removal) | A paid key that hides the copyright notice the license requires. |
| | [Plans](#plans-candidate) | Every feature free, with paid notifications for larger teams, support and hosting. A candidate, without prices yet. |

## Release 1: Company setup and access

Make Knock Twice easier to set up and give teams the tools to write clear business messages and share technical details.

- **Rich text and code editor (business priority).** Add a formatting toolbar to the chat composer for bold, italics, links, lists, and quotes. Support inline code and a dedicated code block editor with language selection, syntax highlighting, preserved indentation and line breaks, and a copy button on sent snippets. Use it for procedures, incident updates, logs, and code review discussions. Render snippets as text and keep existing messages readable.
- **Organization setup.** Guide owners through branding, the first workspace, role assignment, and invitations. Add verified domains and optional organization SSO. Automatic enrollment requires an explicit administrator choice.
- **Granular permissions.** Add scoped roles and groups at installation, organization, and workspace levels. Cover private-chat use; support access and case handling; organization membership and management; channel creation and administration; and installation administration for users, roles, permissions, groups, settings, and providers. For example, an organization can restrict private chat to an approved group. Add effective-access reviews, guest and invitation expiry, and auditable changes to permissions.
- **Role-gated message translation (added to Release 1).** Let administrators configure approved AI translation providers and choose the active provider for translation. Users with the `messages.translate` permission can translate an incoming message to a selected language, or opt in to automatic translation of support messages. Keep the original available and disclose that message text is sent to the configured provider. Denied or unassigned users cannot invoke translation.
- **Desktop support chat layout (added to Release 1).** Let agents choose a two-chat or four-chat desktop view, maximize any open chat across the workspace, and restore the previous multi-chat layout with its existing pane assignments. Keep the maximize/restore control available on each chat and remember the layout per user and organization. This layout capability is part of Release 1; the broader customer support desk remains planned in Release 2.
- **Multi-node SignalR delivery (added to Release 1).** Support multiple API nodes over shared PostgreSQL and Redis. Keep the Redis SignalR backplane separate from cache and queue provider selection, require one shared Redis endpoint and environment-specific channel prefix, and fail readiness rather than silently switching to local delivery. Configure WebSocket upgrades and cookie affinity for negotiation, WebSocket, and fallback requests. Restore authorized conversation subscriptions after reconnect and use durable history/change APIs to catch up. Prove cross-node channel and direct-conversation delivery in both directions, a no-backplane negative control, and node-loss reconnect/catch-up through one public endpoint. Report process-local features and worker coordination separately.
- **Avatar choices.** Add locally generated DiceBear avatars to the profile editor, alongside uploaded pictures and initials. Select styles with clear licensing and attribution.
- **Storage provider foundation.** Support Local, S3-compatible storage (including Cloudflare R2), and Azure Blob Storage through one attachment storage interface. Let administrators select an approved destination, verify its connection, and see what operations it supports. Keep a provider reference on existing attachments so a change of default leaves them readable. Move existing data through an explicit, verified migration.
- **Bidirectional storage migration.** Add an administrator wizard for copying managed chat attachments between Local, supported S3-compatible destinations (including Cloudflare R2), and Azure Blob Storage, including cloud-to-local and cloud-to-cloud moves. A dry run checks access, available space or quotas where reported, and file limits, and lists the files, bytes, and blockers. Run the copy as a background job with progress, pause, resume, and safe retries. Keep file and message IDs, access rules, and retention state intact.
- **Verified cutover and rollback.** Keep serving attachments from the source during the copy. Reconcile uploads, changes, and deletions before switching references, with a brief write pause if needed. Verify destination content and readable attachments before cutover. Retain permitted source copies for a defined rollback window. Before rolling back, reconcile new uploads and changes since cutover so nothing is lost or unintentionally restored. Require a separate audited action to clean up the source after verification and the rollback window.
- **Install, upgrade, and recover.** Document and verify a clean install, an upgrade from the previous release, rollback or recovery from a failed upgrade, and restoration of messages together with their attachments.

**Editor release check:** Verify that pasting, sending, editing, and reopening a formatted message preserves its structure. Copying a sent code block should reproduce the original snippet, including indentation and line breaks.

**Support layout release check:** Open two and four assigned chats, maximize each chat in turn, and restore the prior layout. Confirm the other pane assignments remain available after restore, the selected layout is remembered per user and organization, and the control works when the inbox is expanded or the workspace switches to its stacked layout.

**Migration release check:** Test Local → cloud → Local, a provider-to-provider move, interruption and resume, and rollback after a new upload. Failed or unsupported items remain readable at the source and appear in the migration report.

**Multi-node release check:** Run the real API on two nodes with shared PostgreSQL and Redis behind a load balancer. Confirm clients are affined to different nodes and negotiation/connection requests stay on their assigned nodes. Verify channel and direct-conversation events in both directions before history fetch, verify delivery fails with the backplane disabled, then enable it and repeat. Stop one node and verify reconnect, authorized group rejoin, durable catch-up, and subsequent live delivery.

**Pilot gate:** Core permissions, one supported storage provider, and a proven recovery path are enough to start the support pilot. DiceBear, optional SSO, and additional storage providers can ship independently.

### Implementation sequence and current status

Release 1 is complete except for one deferred check, the live Azure Blob test (see the end of this
section). The migration and support layout release checks ran on 2026-12-01
([results](docs/releases/release-1-release-checks.md)); the migration check found four defects in
storage copying and switching, which are fixed. The rich-text/code-editor slice is implemented (Phase 19), and locally
generated avatars are available (Phase 44). The owner/admin setup checklist guides people to
branding, the default workspace, and team invitations/roles (Phase 30); verified domains and
optional organization SSO are implemented (Phases 31-34). Group-based scoped permissions now cover
private chats, support, organization management, workspace channels, and installation administration
(Phases 36-42). Guest access expiry and the existing invitation expiry are visible in management
(Phase 43). Local, S3-compatible, and Azure Blob attachment storage are configured through the admin
provider page (Phase 45). Phase 46 adds effective-access reviews for installation, organization,
and workspace contexts in each admin user's details, including inherited group-to-role paths,
permission decisions, Deny precedence, and existing policy outcomes. Phase 47 adds a non-migrating
storage preflight with inventory totals, per-file source checks, and a destination access probe.
Phase 48 adds persistent attachment-copy jobs with per-file SHA-256 and size verification, progress,
pause/resume, and retry after transient failures. Phase 49 adds role-gated, provider-backed message
translation with saved original/translated text. Phase 50 verifies the copied inventory, pauses new
attachment uploads while references and the default provider change, and supports a reverse copy for
rollback. After a configurable rollback window (7 days by default), a separate audited action removes
the source copies, keeping any copy that is still in use or whose active copy cannot be verified. Phase 51 verifies a clean SQLite install and a full database-plus-attachment restore, and
confirms that both provider migration snapshots match the current model. A Release build and the
seven-check SQLite restore drill pass. The upgrade drill (`scripts/upgrade-drill.ps1`) upgraded a
1.0.0 PostgreSQL installation to 1.1.0 and recovered from a failed upgrade by restoring the
pre-upgrade backup, database and attachments together; all 29 checks pass. The rich-text acceptance
check passed for pasting, sending, editing, reopening and copying code; the one defect it found (a
code block with a longer fence lost its language) is fixed and rechecked. Phase 52 adds the multi-node SignalR acceptance
scope, an HAProxy-affined PostgreSQL/Redis staging profile, and an external real-SignalR integration
harness. The Redis backplane, shared presence/rate limits, client reconnect-time group rejoin, and
Redis readiness check already exist from Phase 21. The two-node run passed: cross-node delivery in
both directions for channels and direct conversations, a no-backplane negative control, and node
stop with reconnect and catch-up (Phase 52 notes).

**Deferred:** the live Azure Blob check (connection test and attachment write/read/delete against a
real Azure container) waits for an Azure account; the procedure is in the Phase 51 notes. The
migration paths ran on the Azurite emulator on 2026-12-01. All four Release 1 release checks have
passed (editor 2026-11-28, multi-node 2026-11-29, migration and support layout 2026-12-01). Release 1
is complete except for this deferred check.

The desktop support chat layout is included in Release 1. The current implementation adds a
per-chat maximize/restore control to the two- and four-chat workspace, preserves the pane assignments
when a chat is maximized, and remembers the maximized chat per user and organization.

Widget setup and support-queue work in Phases 25-29 was advanced earlier in response to the owner's
direct Release 2 requests. That work is a deliberate sequencing exception; it does not mark Release 1
complete. Work resumed on Release 1 with organization setup (Phase 30), verified domain ownership
(Phase 31), and an explicit automatic-enrollment control (Phase 32). Phase 33 added owner/admin
management of organization-scoped OIDC configuration and protected client secrets at rest. Phase
34 adds OIDC sign-in, verified identity matching, explicit domain-based enrollment, session
creation, and an admin settings panel with a shareable sign-in URL. Organization SSO now works as
an opt-in sign-in method; it does not yet force every member to use SSO. Phases 36-37 deliver the
installation-scope foundation: users belong to groups, groups receive roles, and each role
permission is Allow, Deny, or unassigned. Deny overrides grants from other roles, including built-in
roles. Existing direct custom-role assignments are migrated into groups. Phase 38 adds
organization-scoped roles and groups and applies `private_chats.use` to organization-context chats.
Phase 39 implements organization-scoped support access, case reading, and case management through
group-assigned roles. Unconfigured organizations preserve legacy support behavior; configured
decisions use effective Allow/Deny grants, with Deny taking precedence. Phase 40 implements
organization discovery, settings, member/invitation administration, role/group management, and
workspace administration through the same group-based model. Unconfigured keys preserve current
organization behavior. Phase 41 implements workspace-scoped `channels.create` and
`channels.manage` permissions, with a separate workspace roles/groups menu and group assignment.
Existing channel policy remains in force until a workspace key is configured; afterward, Allow is
required and Deny overrides other channel-manager paths. Phase 42 implements distinct installation
permissions for roles, permissions, groups, providers, and settings. Existing built-in and custom
legacy access remains effective until each corresponding granular key is configured; once configured,
the granular Allow/Deny assignment governs that capability. Phase 43 gives accepted guests a 90-day
access window, retains the existing 14-day invitation expiry, and shows both deadlines in the guest
management view. Phase 29 test execution remains a queue
verification follow-up; it does not authorize more Release 2 feature work ahead of Release 1.
Phase 44 adds six locally generated DiceBear styles to profile settings. The style and seed sync
through the profile API, while SVG rendering happens in the browser; uploaded photos and initials
remain available. The selected styles are CC0 1.0.
Phase 45 adds Azure Blob Storage to the Local and S3-compatible attachment provider choices.
Administrators can configure its private container, test connection by writing, reading, and deleting
a probe, and see that the provider supports uploads, downloads, and deletion. Each message attachment
records its provider; changing the default through administration pins legacy records to the active
provider before saving the new default. This stage does not copy existing bytes. The next storage
stages are verified cutover and rollback.
Phase 47 begins storage migration with `POST /api/v1/admin/storage-migrations/dry-run`. It lists
up to 2,000 eligible files, totals the full inventory, checks source readability, and probes the
destination with a temporary write/read/delete object. It reports provider capacity as unknown
when the backend exposes no quota API. It changes no attachment references or active provider.
Phase 48 lets an administrator start a persistent copy job after a clear preflight. Jobs copy the
same object key to Local, S3-compatible, or Azure Blob storage, verify destination bytes against the
attachment's stored size and SHA-256, expose progress, and support pause/resume. Failed files retry
with capped exponential backoff and become visible terminal failures after five attempts. A retry
overwrites the deterministic object key, making repeated copies idempotent. Attachment provider
references and the active provider remain unchanged until the separate cutover stage.
Phase 46 adds admin effective-access review contexts for installation, organization, and workspace.
Each review includes the selected scope and inherited scopes, group membership paths, and the
effective permission result. Review contexts are limited to organizations and workspaces where the
user has active membership. Existing scope policies remain visible until their permission key is
configured; Deny still overrides Allow.
Phase 49 adds role-gated, on-demand message translation. Users granted `messages.translate` through
group-assigned roles can select a target language and view the translation beside the unchanged
original. Administrators can configure multiple named translation provider profiles (OpenAI-compatible
or Ollama), test them, and select one active provider. The user sees a disclosure before sending
message text to that provider. Authorized support agents can also opt in to automatic translation of
incoming support messages in their selected language.

## Release 2: Customer support desk

Get a company from installing the website widget to handling its first support case.

- **Widget setup.** Give owners a preview, a copyable install snippet, a domain check, and a test conversation they can follow from the website to the agent inbox.
- **Routing and queues.** Assign new conversations to eligible available agents with capacity. Queue visitors when agents are busy, and let them leave a message and reply address when the team is offline. Give each visitor a case reference. Keep routing work behind a provider contract: the database is the default provider, Redis is an optional provider now, and Azure Service Bus or RabbitMQ can be added later. The database remains the source of truth for cases whichever transport is selected.
- **Agent console.** Let an agent switch among several assigned conversations, claim a queued case, transfer ownership, and resolve it. Show unread activity and distinguish queued, active, and resolved cases.
- **Case management.** Add priorities, tags, internal notes, saved replies, business hours, and first-response targets. Give supervisors a view of queue age and agent load. Keep internal notes visible only to authorized staff.
- **Customer portal and email.** Let verified visitors resume eligible cases and see their public history. Pilot email intake and threaded replies once widget routing is stable.

**Pilot gate:** Verify setup, after-hours intake, visitor reconnects, agent handoffs, capacity limits, and simultaneous pickup by two agents. Track first-response time, queue abandonment, and successful handoffs.

### Implementation sequence and current status

Release 2 started on 2026-11-29. Already available from earlier phases: the widget preview and
copyable snippet (Phase 25), the unassigned-queue count (26), claiming from the queue (27), the
database/Redis routing transport (28), internal notes, the two/four-chat agent layout and support
permissions (Release 1), and visitor reconnects. The planned phases:

| Phase | Scope | Status |
| --- | --- | --- |
| 53 | Safe claiming and handoffs: no silent take-over, guarded assignment, transfers with a handoff note | **Done** |
| 54 | Agent availability (available / away / offline) and capacity (maximum open cases), agent load on the support page | **Done** |
| 55 | Automatic routing: new cases to an available agent with spare capacity, otherwise queued and assigned when someone frees up (on the existing routing transport) | **Done** |
| 56 | Business hours, offline intake (message and reply address), readable case references, "waiting for an agent" in the widget | **Done** |
| 57 | Install check per allowed site and an owner test conversation | **Done** |
| 58 | Priorities, tags, saved replies | **Done** |
| 59 | First-response targets, metrics (first response, abandonment, handoffs), supervisor view of queue age and agent load | **Done** |
| 60 | Customer portal: verified visitors see and resume their cases | **Done** |
| 61 | Email pilot: inbound email intake and threaded replies (needs an inbound email provider account) | **Done** (live provider check deferred until an account is available) |
| 62 | Logging for the pilot: Serilog with JSON lines on standard output, a request log by route template, trace ids that match error responses, an optional rolling log file | **Done** |

The pilot gate checks passed on a local installation on 2026-11-30 ([results](docs/releases/release-2-pilot-gate.md)). Release candidates `v1.2.0-rc.1` and `v1.2.0-rc.2` (with Phase 62 logging) were tagged on 2026-11-30.

**Released as 1.2.0 on 2026-11-30** (tag `v1.2.0`, the `v1.2.0-rc.2` commit, which still reports
`1.2.0-rc.2`). **1.2.1** followed the same day with the correct version number, the first Docker
images of 1.2 (`ikemyle/knocktwice-api:1.2.1`, `ikemyle/knocktwice-web:1.2.1`, also `latest`) and
health checks logged at `Debug`. Use 1.2.1, not 1.2.0.

**Pilot on 1.2.1** (from 2026-12-01, about two weeks, until mid-December 2026):

1. Install 1.2.1 for a few real agents and one real website, with PostgreSQL and HTTPS as in
   [Deploying with Docker](docs/deployment-docker.md), and keep the JSON logs.
2. Check in real use what the local pilot gate checked: setup and the install check, after-hours
   intake, visitor reconnects on phones and real networks, handoffs, capacity limits and two agents
   picking up at once. Track first-response time, queue abandonment and successful handoffs on the
   supervisor view.
3. For each problem, find the request in the log by the `traceId` of the error response, fix it in
   a 1.2.x patch release, and move the pilot to that release. No new features in the meantime.
4. The pilot is done when two weeks pass without a problem that blocks agents or visitors. Record
   the results next to the [pilot gate results](docs/releases/release-2-pilot-gate.md); Release 3
   starts after that.

The email pilot ships switched off and is tried with a real inbound provider once an account is
available; it does not hold up the pilot.

## Release 3: Mobile and shared media

Make everyday chat easier to follow, especially on a phone.

- **Installable mobile web app.** Add compact navigation, message deep links, reconnect indicators, and recoverable drafts for persistent conversations. Retried sends should produce one message.
- **Native mobile app.** A React Native app for Android and iOS, in `mobile/`, that connects to any Knock Twice server: sign in, conversations and live messages first, then files, threads, reactions, search and native push notifications. Android is built and tested in this release; iOS is built in CI and signed for release once an Apple developer account is set up.
- **Catch-up and notifications.** Build on Activity with **Unread**, **Mentions**, and **Needs my reply** views. Add quiet hours, per-channel controls, and separate alerts for support assignments.
- **Media gallery and playback.** Add a conversation gallery with previews and links back to source messages. Play supported audio and video files inline, with a download option for unsupported formats. Add voice notes with a preview before sending.
- **Search and shared resources.** Add saved filters, attachment filename search where supported, and shared pins for important messages and files.

**Release gate:** Verify mobile reconnect and retry behavior, playback across supported storage providers, and removal of revoked or deleted content from search, galleries, and pins.

### Implementation sequence and current status

Release 3 started on 2026-12-08, alongside the 1.2.1 pilot (pilot fixes ship as 1.2.x patches).
Already available from earlier phases: the phone bottom bar, message links that scroll to and
highlight a message (Phase 18), the connection indicator, Web Push, per-conversation notification
levels, the Activity page (mentions, saved, scheduled, reminders), idempotent sends by client
message id with a Retry button, full-text search with attachment file names, and message pins.

| Phase | Scope | Status |
| --- | --- | --- |
| 63 | Installable app: web manifest, icons, install prompt; "Copy link" for a message; native mobile app foundation (React Native in `mobile/`: server address, sign-in, conversation list, live chat, Android APK, iOS simulator build in CI) | **Done** |
| 64 | Recoverable drafts and a stored outbox: drafts per conversation survive a reload, unsent messages are kept and sent again on reconnect with the same client message id (chats, support page and website chat) | **Done** |
| 65 | Activity views: **Unread** and **Needs my reply** | **Done** |
| 66 | Quiet hours and separate alerts for support assignments | **Done** |
| 67 | Audio and video: file types, range requests on every storage provider, inline playback with a download fallback | **Done** |
| 68 | Conversation gallery: image previews, a media grid, links back to the source message | **Done** |
| 69 | Voice notes with a preview before sending | **Done** |
| 70 | Saved search filters | **Done** |
| 71 | Shared pins for files; deleted or revoked content leaves pins and galleries; release gate checks | **Done** |
| 72 | Native app: files (view, download, send photos and files), threads, reactions, pins | **Done** |
| 73 | Native app: search, Activity (unread, mentions, needs my reply), stored drafts and outbox | **Done** |
| 74 | Native push notifications: Firebase Cloud Messaging and APNs, device registration on the server, quiet hours | **Done** |
| 75 | Store release: signing, Play Store internal testing, TestFlight, release checklist ([guide](docs/mobile-release.md)) | **Built**; the first store builds wait for the Google and Apple developer accounts. The public release also needs Phases 125-126, 130-135, 147 and 151 |

**Release gate checks (Phase 71, 2026-12-09).**

- *Mobile reconnect and retry.* Covered by automated tests: catch-up after a reconnect without
  reloading history, a failed send kept with Retry under the same client message id, refused
  messages with Retry and Discard and a kept draft (web), and idempotent sends under concurrent
  retries on both databases (API).
- *Playback across storage providers.* Byte-range downloads are tested end to end on Local storage
  and on S3-compatible storage (only the requested range is read). Azure Blob passes the range to
  the service (`HttpRange`) but has no automated end-to-end test: check it against Azurite or a real
  container before calling the gate passed.
- *Removal of deleted or revoked content.* New `SharedPinsTests` check that deleting a message takes
  its text and file names out of search, its files out of the gallery and downloads, and its message
  and file pins away; and that someone removed from a conversation no longer finds its messages or
  sees its files and pins. Rejected files (for example after a malware rescan) are never listed,
  because the gallery and pins show ready files only.
- Release 3 closes when the native app phases (72-75) are done and the Azure Blob playback check
  has been run. The native app gets the same gate: reconnect and retry, and no deleted or revoked
  content shown.

The next mobile phases (125-146) are in their own section: [Mobile app](#mobile-app).

## Release 4: Partner collaboration and data control

Help organizations bring partners into selected conversations and manage the life of their data.

- **Partner rooms.** Extend channel guest access for clients and suppliers with host-owned rooms, expiring invitations, and a clear view of what guests can access.
- **Archive and recovery.** Make personal conversation archiving reversible. Provide a defined restore window for supported deleted records and retained attachments, with clear retention and purge behavior.
- **Export and import.** Offer permission-controlled exports by conversation and date range, starting with JSON and readable HTML. Add one importer for a source used by a pilot customer, with a dry run, a report on skipped records, and safe retries.
- **Microsoft 365 and Google Workspace drives.** Add a Microsoft Graph connector for OneDrive for Business and SharePoint document libraries, plus a Google Drive API connector for Google Workspace Shared Drives. Start with selecting or linking an existing file from chat. Keep the file in its source drive and preserve the source permissions. Adding a link to a conversation does not grant drive access.
- **Managed attachments on company drives.** Pilot an administrator-selected, organization-owned SharePoint library or Google Shared Drive as an optional destination for new chat uploads. Use a dedicated destination and narrowly scoped access. Apply Knock Twice's conversation permissions to downloads through the app and document who can access the storage directly through the provider. Verify upload, download, deletion, retained-file recovery, throttling, and access after the configuring administrator leaves. Keep media on an approved object storage backend when a drive cannot meet the required playback or throughput.
- **Company drive migration.** Extend the migration wizard in both directions for qualified SharePoint and Google Shared Drive storage used for managed uploads. Report any provider limits before copying. Linked OneDrive, SharePoint, and Google Drive documents stay at their source. Move a linked document only by explicitly importing it as a managed copy with permission.
- **Business integrations.** Add scoped service accounts and signed outbound webhooks for support events. Include delivery history, retries, and replay. Prove one integration with a pilot customer before expanding coverage.
- **Ticketing connector.** Let an agent create or link an external ticket from a support case, then see its reference and status beside the conversation. Start with one pilot customer's ticketing system. Send an editable summary and only approved fields. Use stable request IDs to prevent duplicate tickets, and keep private notes and full transcripts out of the default payload. For a linked case, the ticketing system owns ticket status.
- **Operator recovery tools.** Build on Release 1's recovery procedure with backup status and restore verification for the database and stored attachments.

**Release gate:** Confirm that guest removal takes effect, restores and imports preserve valid access, exports expire, and retried imports or webhook deliveries can be handled without duplicates.

### Implementation sequence and current status

Release 4 started on 2026-12-24. Guests in single channels (Phase 11) and guest expiry (Phase 43)
were already available. The order after Phase 76 is a proposal and can change.

| Phase | Scope | Status |
| --- | --- | --- |
| 76 | Partner rooms: a host, guests let in by the room's managers, an end date per room ([record](docs/releases/phase-76-partner-rooms.md)) | **Done** |
| 77 | Reversible archive for personal conversations: per person, a new message brings a chat back unless muted ([record](docs/releases/phase-77-personal-archive.md)) | **Done** |
| 78 | Restore window for deleted records and attachments, with retention and purge: 30 days, for whoever deleted the message ([record](docs/releases/phase-78-restore-window.md)) | **Done** |
| 79 | Exports by conversation and date range (JSON, HTML) that expire: for conversation managers, 7 days ([record](docs/releases/phase-79-conversation-exports.md)) | **Done** |
| 80 | One importer with a dry run, a report on skipped records and safe retries: Slack exports, for organization owners ([record](docs/releases/phase-80-slack-import.md)) | **Done** |
| 81 | Microsoft 365 drives: link OneDrive and SharePoint documents from a conversation, with each person's own access; a check with a real tenant is open ([record](docs/releases/phase-81-microsoft-drives.md)) | **Done** |
| 82 | Google Workspace drives: link documents from shared drives and My Drive, next to Microsoft 365; a check with a real Workspace is open ([record](docs/releases/phase-82-google-drives.md)) | **Done** |
| 83 | Managed attachments on company drives: new documents in the organization's own SharePoint library or Google shared drive, as a pilot; checks with a real tenant and Workspace are open ([record](docs/releases/phase-83-company-storage.md)) | **Done** |
| 84 | Company drive migration: move an organization's documents to its company drive and back, and save a copy of a linked document in the chat; a check with a real tenant and Workspace is open ([record](docs/releases/phase-84-company-drive-move.md)) | **Done** |
| 85 | Service accounts and signed outbound webhooks: other systems read support cases and get signed events, with repetitions, history and sending again; a pilot with a customer's system is open ([record](docs/releases/phase-85-integrations.md)) | **Done** |
| 86 | Ticketing connector for Zendesk: create or link a ticket from a support case and see its number and status; a pilot with a real account is open ([record](docs/releases/phase-86-ticketing.md)) | **Done** |
| 87 | Operator recovery tools: reported backups with a warning, checking a restored copy ([record](docs/releases/phase-87-recovery-tools.md)); release gate checks ([record](docs/releases/release-4-gate-checks.md)) | **Done** |

## Release 5: AI for conversations and business teams

Give organizations AI tools for multilingual conversations, meeting follow-up, customer support, and department-specific work. Each organization chooses the capabilities it enables and the providers allowed to process its data.

### 5.1 Provider foundation and translation

- **Shared provider layer.** Define separate capabilities for translation, speech-to-text, and text generation or retrieval. Let administrators configure a provider and model for each capability, so they can switch one workflow independently or use an approved self-hosted endpoint where compatible.
- **Bring your own key (BYOK).** Support organization-owned credentials kept in server-side secret storage. Add a connection test, key rotation, per-capability budgets and usage reporting. Show administrators which provider receives each content type and whether processing is local or external. Provider or model fallback must be explicitly approved by the organization.
- **Message translation.** Start with on-demand translation of eligible messages. Show the translation beside the original and keep code blocks, links, and formatting intact. Add a configurable multilingual support workflow after validating translation quality with pilot users.

### 5.2 Transcription and meeting follow-up

- **Transcribe uploaded audio.** Start with voice notes and meeting recordings already shared in an authorized conversation. Use background jobs with progress and retry. Show a timestamped transcript linked to the recording, with speaker labels where supported. Let authorized users correct the transcript and jump from a line to playback.
- **Meeting notes.** Generate a draft summary, decisions, and action items with timestamps back to the source. Let people review and correct the draft before sharing it. Make approved transcripts searchable within the source conversation's access scope.
- **Recording sources.** Begin with uploaded files and validate that the organization permits transcription of the recording. Evaluate meeting platform imports after the upload workflow is proven. Live capture and native calling are separate decisions.

### 5.3 AI support across website chat and ticketing

- **AI participants.** Add clearly labeled assistants that administrators can enable and scope. Start with reply drafts, conversation summaries, and editable handoff briefs for human agents.
- **Approved knowledge and insights.** Ground answers in selected FAQs, help articles, and authorized documents. Include source links and flag missing evidence. Add on-demand topic tags and support trend reports. Require human approval for customer replies and actions during the pilot.

- **Customer-facing website chat.** Let organizations enable a clearly identified AI support agent in the widget, with a visible option to reach a human. During the supervised pilot, the agent collects structured intake and drafts answers for human approval. After validation, allow explicitly enabled answers to routine questions from approved help content. Hand off when the customer asks, the agent lacks an answer, or the issue requires a person. Carry the conversation and a short summary into the support queue, including after hours.
- **Ticket actions.** Let the assistant prepare an editable ticket with the issue summary, category, and relevant context from the chat. A human agent approves creation or updates during the pilot. Once customer identity and case access are verified, the assistant may report customer-visible ticket status. Keep ticket changes behind scoped permissions and record who approved them. Continue accepting cases into Knock Twice if the connector is down, and show pending or failed ticket actions on the agent side.
- **End-to-end pilot.** Verify website intake, an AI answer draft, human takeover, ticket creation and linking, and customer status lookup. Check that retries do not create duplicates, unverified visitors cannot view ticket history, and internal notes stay out of the widget and outbound ticket by default.

### 5.4 Department assistants for business teams

- **Specialized AI participants.** Let authorized administrators create clearly labeled AI participants such as Accounting Assistant and Finance Assistant. Assign each to approved workspaces or channels, and let people invoke it by mention or direct conversation where permitted. Configure approved sources, capabilities, and tools per assistant. Each uses the organization's provider and BYOK controls.
- **Accounting pilot.** Answer internal invoice and expense policy questions with citations, flag missing invoice fields for review, and draft month-end close checklists. Start with approved policy documents and read-only access to specifically authorized invoice records.
- **Finance pilot.** Summarize approved budget versus actual reports, surface variances with links to the underlying figures, and draft explanations for a finance reviewer. Keep source period and currency visible. Use reported values and deterministic calculations for figures, with AI used to explain and summarize them.
- **Permissions and approvals.** Scope each request to what both the requester and assistant may access. Check permissions before retrieval and before sharing output in a channel, so confidential figures stay within the authorized audience. Start with read-only tools and drafts. Posting to a ledger, approving invoices, and moving funds are outside the pilot. Record assistant use and review decisions without copying sensitive content into routine logs.

**Release gate:** Check that translations preserve the original, transcripts and summaries inherit source access and retention rules, and source removal is reflected in derived results. Temporary private chats stay outside all AI processing. Verify that disabling a capability stops new or queued dispatches, credentials stay out of clients and logs, and provider failures leave core chat and support usable. Review translation and transcript quality, citation accuracy, draft acceptance, and cost before expanding each pilot. Verify that department assistants cannot read across organizations or share restricted records with unauthorized channel members.

### Implementation sequence and current status

Release 5 started on 2026-12-26. Already available from earlier phases: message translation on the web
with the installation's provider, voice notes and audio and video playback (Phases 67 and 69), the
customer portal (60), saved replies (58), and the Zendesk connector (86). The order after Phase 88 is
a proposal and can change. The [mobile app in the stores](#next-the-mobile-app-in-the-stores) comes
before Phase 93.

- **5.1 Providers and translation:** Phases 88-90
- **5.2 Transcription and meeting notes:** Phases 91-95
- **5.3 AI support and ticketing:** Phases 96-105
- **5.4 Department assistants:** Phases 106-110
- **Release gate:** Phase 111

| Phase | Scope | Status |
| --- | --- | --- |
| 88 | AI providers per organization, with translation as the first use: off until an owner switches it on; the organization's own provider and key, or the installation's if its administrators offer it; OpenAI-compatible services, self-hosted ones and Claude; secret key storage, connection test and key replacement; which provider receives what; monthly limits with a warning at 80%; saved translations are removed with their message ([record](docs/releases/phase-88-ai-providers.md)) | **Done**; tests with real provider accounts are open |
| 89 | Translation across the apps: the translation beside the original in chats, threads and the native app, in each person's language; code, links and formatting unchanged | **Done**: each reader switches it on per chat, **Show original** on every translation, one reading language per account; not yet tried with a real provider or on a phone ([record](docs/releases/phase-89-translation-across-apps.md)) |
| 90 | Multilingual support cases: agents read a case in their own language and check a translated reply before sending it; both texts are kept; switched on per organization after a quality check with pilot users | **Built, off everywhere**: owners switch it on; the quality check with pilot users and a real provider is open ([record](docs/releases/phase-90-multilingual-support-cases.md)) |
| 91 | Speech-to-text and background AI jobs: a provider and model for speech, including self-hosted; a queue with progress, retry and cancel; switching a capability off stops waiting jobs | **Done**: owners connect a provider and try it with a short recording; limits in minutes; not yet tried with a real provider ([record](docs/releases/phase-91-speech-to-text-and-ai-jobs.md)) |
| 92 | Voice note transcripts: on request, under the voice note, on the web and in the native app; same access as the message, and removed with it | **Done**: any audio up to five minutes, once an owner allows it; one text for everybody in the chat; not yet tried with a real provider ([record](docs/releases/phase-92-voice-note-transcripts.md)) |
| 93 | Recording transcripts: long audio and video files already shared in a conversation, once the organization allows it; timestamps, speaker labels where the provider supports them, and a jump from a line to playback | Planned |
| 94 | Transcript correction and search: authorized people correct and approve a transcript; approved ones are found by search within the conversation's access | Planned |
| 95 | Meeting notes: a draft summary, decisions and action items with links to the moments they come from; a person corrects the draft before sharing it | Planned |
| 96 | AI participants: assistants clearly labelled as AI, created by administrators and limited to chosen workspaces, channels or support; an audit entry for every change | Planned |
| 97 | Help for support agents: a case summary, a reply draft and a handoff note on request; the agent edits and sends, nothing goes out by itself | Planned |
| 98 | Approved knowledge: choose FAQs, help articles and documents an assistant may use; keep them up to date, and remove a source from every later answer when it is withdrawn | Planned |
| 99 | Answers with sources: drafts based only on approved knowledge, with links, and a clear "no answer found"; a set of test questions to measure quality before and after changes | Planned |
| 100 | Support insights: topic tags and trend reports on request, from cases the reader may see | Planned |
| 101 | AI agent in the website chat, supervised: labelled as AI, always a way to reach a person, collects the details of the problem, and a human approves every answer; the case and a short summary go to the queue | Planned |
| 102 | Automatic answers to routine questions: per topic, only after the supervised results are good enough; hands over when asked, when unsure or when a person is needed, also after hours; one switch turns it off | Planned |
| 103 | Ticket drafts: the assistant prepares a ticket for the existing connector, a human approves creating or updating it; pending and failed actions are visible, and cases keep arriving when the connector is down | Planned |
| 104 | Ticket status for customers: the assistant tells verified customers the public status of their own cases, never internal notes | Planned |
| 105 | Support pilot from end to end: website question, answer draft, human takeover, ticket and status; no duplicates on retries, no ticket history for unverified visitors | Planned |
| 106 | Department assistants: used by mention or in a direct chat, with their own sources and read-only tools; each request sees only what both the person and the assistant may see | Planned |
| 107 | Sharing checks for assistants: before an answer is posted in a channel, check that everyone there may see its sources; record use and review decisions without the sensitive content | Planned |
| 108 | Accounting assistant, policies: invoice and expense policy questions with citations, and draft month-end checklists | Planned |
| 109 | Accounting assistant, invoices: read-only access to chosen invoice records, and missing fields flagged for review | Planned |
| 110 | Finance assistant: summaries of approved budget and actual reports with links to the figures, their period and currency; the numbers are calculated by the server, not by the AI | Planned |
| 111 | Release gate checks: access, deletion, limits, provider failures and quality for everything above, with a record of the results | Planned |

Two steps wait for results. Phase 90 starts after pilot users confirm the translation quality of
Phase 89, and Phase 102 after the supervised answers of Phase 101 prove reliable. Importing recordings
from meeting platforms is evaluated after Phase 95 and has no phase yet.

## Peer-to-peer communication (candidate)

Let two people exchange messages, files, voice, and video directly between their devices, without the
content passing through the Knock Twice server in readable form. This is a candidate for after
Release 5: the phases below show the order, but there are no dates and nothing is built.

Today every message goes through the server. Temporary private chats are never saved, but the server
still holds their text in memory while they last.

- **Direct private chats.** Offer a direct mode for temporary private chats over an encrypted WebRTC
  connection. The server introduces the two devices and checks that they may talk, but does not
  receive the messages. Let people compare a short security code, because the server that introduces
  them could otherwise impersonate one side.
- **Direct file transfer.** Send large files device to device with progress and resume, without using
  the installation's storage. Both people must stay online until the transfer finishes.
- **Audio calls.** Start calling with one-to-one audio, on the web and in the mobile app, from a
  direct conversation or a contact. Include ringing on every signed-in device, accept and decline,
  mute, a choice of microphone and speaker, call duration, and reconnecting after a short network
  drop. Respect blocks and quiet hours. List missed and finished calls in the conversation. The audio
  itself is never recorded.
- **Video calls and screen sharing.** Add them to one-to-one calls once audio calls are reliable.
  Group calls, audio or video, need a media server and are a separate decision.
- **Connections behind firewalls.** Many networks block direct connections. Document a self-hosted
  TURN relay that forwards only encrypted traffic, and show whether a connection is direct or relayed.
- **Privacy and control.** A direct connection reveals each person's network address to the other, so
  offer a relay-only setting. Let organizations switch each capability off. Direct content cannot be
  searched, retained, exported, scanned for malware, or recovered by the server, and administrators
  must see that before they allow it.

Ordinary conversations, channels, and support cases stay on the server, because history, several
devices, offline delivery, search, and permissions depend on it.

### Proposed sequence

- **Foundation and direct private chats:** Phases 112-116
- **Direct files:** Phase 117
- **Audio calls:** Phases 118-121
- **Video and screen sharing:** Phases 122-123
- **Release gate:** Phase 124

| Phase | Scope | Status |
| --- | --- | --- |
| 112 | Direct connections on the web: an encrypted WebRTC connection between two people; the server introduces the devices and applies the same rules as for private chats, including blocks; off by default, switched on per installation and organization | Candidate |
| 113 | Relay for blocked networks: a self-hosted TURN server in the Docker setup with short-lived access, a guide, a "direct" or "relayed" label, and a relay-only setting that hides network addresses | Candidate |
| 114 | Direct private chats on the web: messages go from device to device, both people can compare a security code, and the chat says what the server cannot do for it | Candidate |
| 115 | Direct private chats in the native app, and between the app and the web | Candidate |
| 116 | Trial and security review: how often connections are direct, relayed or fail on real networks, and an outside review of the design. **Decision:** continue with files and calls, change the design, or stop | Candidate |
| 117 | Direct file transfer: large files with progress, pause and resume, and a check that the file arrived complete; nothing in the installation's storage | Candidate |
| 118 | Audio calls on the web: call from a direct conversation or a contact, ring on every signed-in device, accept, decline, hang up and mute | Candidate |
| 119 | Audio call comfort: choose the microphone and speaker, call duration, connection quality, and reconnecting after a short network drop | Candidate |
| 120 | Audio calls in the native app: ring on a locked phone with the phone's own call screen, and switch between earpiece, speaker and headset | Candidate |
| 121 | Call history and rules: missed and finished calls in the conversation, a call back button, quiet hours, busy, and who may call whom | Candidate |
| 122 | Video calls between two people: switch the camera on or off during an audio call, choose or flip the camera, and fall back to audio on a weak connection | Candidate |
| 123 | Screen sharing in a one-to-one call: share a screen, window or tab from the web, and watch it on the web or in the native app | Candidate |
| 124 | Release gate checks: call quality on Wi-Fi and mobile networks, ringing on a locked phone, blocked and removed people, relay-only, and what administrators are told | Candidate |

Audio calls (118-121) do not depend on direct file transfer (117) and can come first. Nothing is called
end-to-end encrypted before the review in Phase 116. Group calls have no phase: they need a media
server and a separate decision.

## Mobile app

What the Android and iOS app needs next, after the first version built in
[Release 3](#release-3-mobile-and-shared-media) (Phases 63-75). What the store release needs is
[next](#next-the-mobile-app-in-the-stores); the rest runs alongside Release 5 and does not wait for the
peer-to-peer phases.

- **Before the public store release:** Phases 125-126 and 130-135, 147, 148 and 151 of the
  [new name](#renaming-to-ruentis), and 159 and 163 of the
  [security work](#encryption-and-security-review)
- **After that:** Phases 127-129 and 136-146

### One mobile app for every server

Knock Twice is published in the stores once. Each person connects the app to their own company's
server, so no domain is built in. Already available: the app asks for the server address on first
start, checks it, remembers it, and can change it (Phase 63).

Push notifications do not work that way yet. Google and Apple accept them only with the credentials
of whoever published the app, so today only servers that hold those credentials can notify phones
(Phase 74), and they are secrets that cannot be handed to every customer.

| Phase | Scope | Status |
| --- | --- | --- |
| 125 | Push gateway: a small service run by Audorix that passes notifications from customers' servers to Google and Apple; it gets a device token and a message ID, never message text or names; each server has its own key and limits, and tokens that no longer work are reported back | Planned |
| 126 | Servers use the gateway: administrators choose the gateway, their own credentials (for their own build of the app) or no push, and see what each choice sends where; the phone gets the text from its own server, and shows "New message" when it cannot | Planned |
| 127 | Setup without typing: the web app shows a QR code and an "Open in the app" link that fill in the server address, or lead to the store when the app is not installed; the person confirms the server before signing in | Planned |
| 128 | Several servers in one app: add, switch and remove servers, with separate sign-ins, drafts and unsent messages, and notifications from all of them | Planned |
| 129 | Links into the app: "Open in the app" for messages and invitations on any server | Planned |

Phases 125 and 126 should be done before the public store release, and 127-129 can follow at any time.
Ordinary
`https://` links to a customer's domain cannot open the app by themselves, because the stores need
every such domain built into the app. An app with a customer's own name and logo is a separate app
with its own store entry, part of the white-label tier under [Branding removal](#branding-removal).

### Completing the mobile app

A review on 2026-12-26 compared the app with the web app. It can read and answer existing chats, with
files, threads, reactions, pins, search, Activity, drafts and notifications (Phases 63-74). These
parts are missing.

**Before the public store release**

| Phase | Scope | Status |
| --- | --- | --- |
| 130 | Start conversations: find people, start a direct chat, see contacts, and send and answer contact requests | **Done**: contacts and colleagues in one screen, live count and notification for contact requests; not yet tried on a real phone ([release note](docs/releases/phase-130-start-conversations-in-the-app.md)) |
| 131 | Block and report: block a person in the app, report a message or a person, and a place for administrators to review reports, on the web too. Both stores expect this | Planned |
| 132 | Message basics: edit and delete your own messages, copy text, forward, and answer with a quote; quoted replies show what they answer | Planned |
| 133 | Offline and ended sessions: opening the app without a connection shows the last chats instead of the sign-in page, and a session ended elsewhere leads to sign-in with an explanation | Planned |
| 134 | Every way to sign in: Google, Microsoft and organization SSO through the phone's browser, and password reset. Check Apple's rule on third-party sign-in; if sign-up is offered in the app, deleting the account must be too | Planned |
| 135 | App and server versions: one app meets servers of many versions, so it checks what a server supports, hides what it lacks, and says when the app or the server is too old; a rule for how long old versions work | Planned |

**Next, for daily use**

| Phase | Scope | Status |
| --- | --- | --- |
| 136 | Groups, channels and invitations: create a group, see and manage participants, browse and join channels, accept organization and guest invitations, leave, and mute | Planned |
| 137 | Formatted messages and mentions: show bold, lists, links and code as on the web, and suggest people after @; today the markup shows as plain characters | Planned |
| 138 | Better notifications: a banner and sound for other chats while the app is open, the unread count on the app icon, and answering or marking as read from the notification | Planned |
| 139 | Photos, sound and video: a full-screen picture viewer, playing audio and video in the chat, taking a photo, and recording voice notes. Today everything opens in another app | Planned |
| 140 | Faces and activity: profile photos, who is online, who is typing, and delivered and read marks | Planned |

**Later**

| Phase | Scope | Status |
| --- | --- | --- |
| 141 | Support desk on the phone: availability, queue, claiming, customer replies, internal notes, handoffs and closing | Planned |
| 142 | Sharing into the app: send a photo, file or link from another app to a chat | Planned |
| 143 | Profile and security: name and photo, password, signed-in devices, a lock with fingerprint or face, and chats hidden in the app switcher | Planned |
| 144 | Temporary private chats in the app | Planned |
| 145 | Saved messages, scheduled messages and reminders | Planned |
| 146 | Release quality: tablet layout, checks with screen readers and large text, and crash reports only when the person agrees | Planned |

Some later phases build on these: voice note transcripts in the app (92) and audio calls (120) need the
recording and playback of Phase 139, and direct private chats in the app (115) need Phase 144.

## Renaming to Ruentis

Knock Twice will become **Ruentis**, with the domains `ruentis.com` and `ruentis.app`. Until the
phases below are done, the product, its packages and this roadmap keep the current name.

| Phase | Scope | Status |
| --- | --- | --- |
| 147 | Name and domains secured: trademark and app store name search, both domains registered and renewed by the company, account names on GitHub, Docker Hub, npm and the stores, one agreed spelling, and a new logo and icon | Planned |
| 148 | Websites and addresses: `ruentis.com` for the website, documentation, support and privacy policy; `ruentis.app` for app links and the push gateway (Phases 125 and 127). `.app` works only over HTTPS | Planned |
| 149 | The new name people see: web app, website chat, emails, notifications, setup wizard, API reference and documentation, in English and Spanish, with the new logo; the sender name changes only where it was never customized | Planned |
| 150 | License notice and branding keys: new wording for the copyright notice and its link after a legal review, and branding removal keys already issued keep working | Planned |
| 151 | Mobile app: new name, icon, link scheme and store identifiers, with new Firebase, Apple and signing setup. The identifier is permanent after the first public release; test installations are installed again | Planned |
| 152 | GitHub and Docker: rename the repository, publish images under the new name, and keep publishing the old image names for an announced period, with an upgrade guide | Planned |
| 153 | Code and technical names: solution, projects and namespaces; new public names for the `ChatXWidget` script, `X-ChatX-*` headers, `CHATX_*` settings and `Audorix.ChatX.Api.dll` work next to the old ones, which are removed in 2.0 | Planned |
| 154 | Upgrade check on copies of real installations: sign-ins, stored secrets, verified domains, website chats on customers' pages, webhooks, tickets, company drives, imports and exports still work | Planned |

**Order.** Phases 147 and 151 come before the public store release, and Phase 148 before the push
gateway and the setup links, so that no customer has to change addresses later. Phases 149, 150 and
152 ship together in one announced release.

**Values that keep the old name.** Some old names are not text but keys to stored data: the names that
protect saved secrets (sign-in, SSO, webhooks, company drives, tickets, AI), the DNS record that proves
a domain, the format name in exports, ticket references, and folders on company drives. They stay as
they are, or the new name is accepted next to the old one. Docker volumes keep their names too.

## Two-step sign-in

Protect accounts when a password is stolen: signing in also needs something the person has, such as
their phone. Knock Twice has no second step today.

| Phase | Scope | Status |
| --- | --- | --- |
| 155 | Codes from an authenticator app: set up with a QR code after confirming the password, then a code at sign-in on the web and in the mobile app; one-time recovery codes for a lost phone; limited attempts, and an email when it is switched on or off | Planned |
| 156 | Rules and help for administrators: require it for installation administrators or for an organization's members, with time to set it up; see who uses it; reset it for someone who lost their phone, with an audit entry and an email to that person | Planned |
| 157 | Remembered devices and alerts: skip the code for a limited time on a trusted device, forget devices from the account page, and an email about a sign-in from a new device | Planned |
| 158 | Passkeys and security keys: sign in with a fingerprint, face or hardware key instead of a password and code; several per person, with a name for each | Planned |

**How it fits with other sign-ins.** People who sign in with Google, Microsoft or their organization's
SSO use the second step of that service, so Knock Twice does not ask again. An organization can choose
whether that is enough for its own rule.

**In the mobile app.** Codes work in the app's own sign-in page. Passkeys belong to one domain, and the
app serves many, so signing in with a passkey opens the phone's browser (Phase 134).

**Order.** Phase 155 comes first and includes the mobile app, because an app that cannot ask for the
code would lock people out. Codes by text message are not planned: they need a paid provider and are
the weakest option.

**Before release:** Check that a stolen password alone does not open an account by any route, including
password reset and the API; that recovery codes work once; and that the last administrator can get back
in without editing the database by hand.

## Encryption and security review

Connections are encrypted when a server is set up with HTTPS, but stored messages and files are
readable to anyone who gets the database, the disk or a backup, unless the disk or storage service
encrypts them. Saved secrets, such as those for SSO, company drives, webhooks and AI, are encrypted,
but the keys that unlock them are kept in the same database.

| Phase | Scope | Status |
| --- | --- | --- |
| 159 | Keys kept apart from the data: the keys that unlock saved secrets are themselves protected by a certificate or key kept outside the database; existing installations move over without losing sign-ins or secrets, with a guide for changing the key, for several servers and for recovery | Planned |
| 160 | Encrypted backups: a documented way to encrypt database, file and settings backups, the outside key backed up separately, and the check of a restored copy works with both | Planned |
| 161 | Encrypted files: files on the server's own disk are encrypted by Knock Twice, existing ones in the background; with S3 and Azure, the storage service's encryption is used and checked | Planned |
| 162 | Database and connections: a guide to disk encryption for PostgreSQL and SQLite, certificate checks on the database connection, browsers told to use only HTTPS, and a page in Administration that shows what is protected and what is not | Planned |
| 163 | Outside security test: independent testers examine the server, web app, website chat and mobile app; serious findings are fixed before a summary is published | Planned |

**Order.** Phase 159 comes first. Phases 159 and 163 should be done before the public store release.
Backups made before Phase 159 still contain the unprotected keys, so its guide must say when to replace
saved secrets and delete old backups.

**End-to-end encryption.** It is not planned for ordinary conversations: if the server cannot read
messages, search, translation, AI, support, exports and moderation stop working. It is meant for direct
private chats, after the review in Phase 116. Encrypting only the message text in the database is not
planned either: it would break search and not help if the running server is broken into.

**Before release:** Check that a copy of the database alone does not reveal a saved secret; that a
restored backup works with the outside key and fails with a clear message without it; and that an upgrade
keeps every sign-in and secret.

## Company accounts and compliance

What larger companies ask for before they allow a messaging product.

| Phase | Scope | Status |
| --- | --- | --- |
| 164 | Automatic account management (SCIM): the company's directory, such as Microsoft Entra ID or Okta, creates and updates members, and removes their access and ends their sign-ins when they leave | Planned |
| 165 | Directory groups: membership of a group in the directory gives the matching group, role and workspaces, with a preview before the first run and an audit entry for each change | Planned |
| 166 | Personal data requests: give a person a copy of their data, and one guided place to answer and record requests to see or delete it | Candidate |
| 167 | Legal hold: keep the messages and files of chosen people or conversations while a legal case needs them, even when they are deleted or their retention ends; who may set and see a hold, and an audit record | Candidate |

Phase 164 comes first. Phases 166 and 167 need legal advice before they are built, because deleting on
request and keeping for a legal case can conflict.

## Imports, bots and desktop app (candidates)

Slack exports can already be imported (Phase 80), and other systems can read support cases and receive
events (Phase 85). These would extend both.

| Phase | Scope | Status |
| --- | --- | --- |
| 168 | Import from Microsoft Teams, with the same dry run, report and safe retries as the Slack import; first find out what Microsoft lets a company export | Candidate |
| 169 | Incoming messages: a secret web address per channel, so that another system can post there without programming; limits, a clear sender name, and a way to replace or remove the address | Candidate |
| 170 | Bots: an account marked as a bot that is added to chosen conversations, reads and answers only there, and is approved by an administrator | Candidate |
| 171 | Desktop app for Windows and Mac: start with the computer, notifications and an unread count, several servers, and automatic updates. The installable web app covers much of this today | Candidate |

## Standby chat

When a company's usual chat service is down, its people can keep talking on Knock Twice, running on the
company's own server. It does not replace the usual service, so it is an easy way to start. It is not a
backup of data.

| Phase | Scope | Status |
| --- | --- | --- |
| 172 | Ready for an outage: a test of sign-in, messages, files and support with the internet cut, with attachments on the server's own disk and on an S3-compatible server in the office; a setup guide for the office network, with addresses and HTTPS certificates that work without internet; administrators see who can sign in only through an outside service and has no password; a checklist for a practice run | Planned |

**What to expect.** While the internet works, Knock Twice does not depend on the other chat service.
Without internet, phones get messages only while the app is open on the office network, because
notifications go through Google and Apple. AI, company drives, email from outside and sign-in with
Google, Microsoft or another outside service stop too. If the company's own server or network is down,
so is Knock Twice; keep it apart from the systems it stands in for.

**Attachments.** Both ways of keeping files in the office exist already. The server's own disk is enough
for one server; an S3-compatible server suits several Knock Twice servers or many files, and needs its
own backup. The guide explains when to choose which. Documents kept on a company drive, or in cloud
storage, do not open without internet.

**Order.** Early: it is small. Working without internet is not promised before this test has passed.

## Branding removal

Since 2026-12-01 the license requires every deployment to show "Copyright 2026 KnockTwice by
audorix.com" on every page. Customers who need their own branding buy a branding removal key,
modelled on nopCommerce's copyright removal key.

- **Done (2026-12-07, unreleased):** the license exception for a key, offline key checks (signed
  by Audorix, bound to domains, optional expiry; local and `.test` hosts accept any genuine key),
  **Administration > Branding** to add and remove a key with an audit entry, the notice hidden in
  the web app and the website chat while a key is active, and a tool to issue keys. See
  [Branding removal](docs/branding-removal.md).
- **Next:** decide the price and terms (per domain, perpetual or tied to a major version), have the
  license wording reviewed, and set up how customers order a key and receive it.
- **Later, as a separate tier:** white-label (product name, logo and colours).

## Plans (candidate)

How Audorix could pay for the push gateway, support and development while every feature stays free.
Nothing is decided or for sale yet, and there are no prices.

| Plan | What it includes |
| --- | --- |
| **Free** | Every feature, on your own server, without a limit on people; notifications through the push gateway for small teams |
| **Business** | Notifications through the push gateway without that limit, email support, and a branding removal key; one flat price per server, not per person |
| **Enterprise** | Business, with help with setup, company sign-in and upgrades, and agreed response times |
| **Hosted by Audorix** | Audorix runs the server; later, if customers ask for it |

- **No locked features.** Plans pay for services that cost money to run and for people's time, not for
  parts of the software.
- **Your own notifications stay free.** A company that builds its own version of the app can use its own
  Google and Apple credentials, without the gateway (Phase 126).
- **Before deciding:** ask the first pilot companies, set the limit for small teams and what happens above
  it, and have the terms reviewed. The limit has to be known before the push gateway opens
  (Phase 125), so that no one loses notifications later without warning.

## Product boundaries

Temporary private chats stay outside persistent search, media indexing, offline storage, archive, recovery, export, and AI processing. Organization and conversation permissions apply to messages, attachments, search, integrations, and background jobs. Temporary private chat files stay out of persistent storage providers and company drives.

Federation and unattended AI actions are candidates for later releases. So are audio calls, video calls, and screen sharing, described under [Peer-to-peer communication](#peer-to-peer-communication-candidate).

## Storage integration references

- [Microsoft Graph: Working with files in OneDrive and SharePoint](https://learn.microsoft.com/graph/api/resources/onedrive?view=graph-rest-1.0)
- [Microsoft Graph: Selected permissions for OneDrive and SharePoint](https://learn.microsoft.com/graph/permissions-selected-overview)
- [Google Drive API: Shared drives](https://developers.google.com/workspace/drive/api/guides/about-shareddrives)

## Feedback

Open an issue to share a use case, request a feature, or describe a gap in a planned release. Include who needs it, what they are trying to accomplish, and how they handle it today.
