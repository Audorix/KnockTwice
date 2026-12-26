# Knock Twice — Architecture Decision Records

> **Source and revision policy.** Prepared from the user-supplied `Pasted markdown(4).md`, which contains the ChatX documentation draft. The unavailable shared link was not used as evidence. Source technology choices and feature intent are retained. “Accepted” and “Approved” labels in that draft are not treated as evidence of separate user approval. New implementation recommendations below are proposals, not previously agreed requirements. These documents describe intended behavior; they do not certify implemented or tested software.

**Companion documents:** [ADR](ADR.md) · [Architecture](ARCHITECTURE.md) · [Implementation](IMPLEMENTATION.md).

**Document:** ADR.md\
**Version:** 1.1 — documentation revision, 2026-11-22\
**Status:** Source baseline; additional proposals are identified separately\
**License:** MIT

## ADR-001: Modular Monolith

**Decision:** Use a modular monolith for the initial implementation.

**Context:** The application needs clear module boundaries without the operational complexity of microservices.

**Consequences:**

- Modules have independent responsibilities.
- Business logic is separated from infrastructure.
- Modules communicate through explicit contracts.
- Modules can potentially become independent services later.
- Initial deployment remains straightforward.

Microservices are explicitly excluded from the initial release.

## ADR-002: Backend Technology

**Decision:** Use ASP.NET Core Web API with .NET 10.

**Namespace root:** `Audorix.KnockTwice`

All backend projects must use the following namespace convention:

- `Audorix.KnockTwice.Api`
- `Audorix.KnockTwice.Domain`
- `Audorix.KnockTwice.Application`
- `Audorix.KnockTwice.Contracts`
- `Audorix.KnockTwice.Infrastructure`

Additional projects follow the same convention.

## ADR-003: Frontend Technology

**Decision:** Use React with TypeScript and Vite.

**Package naming:** `@audorix/chatx`

The frontend must be mobile-first and responsive.

Bootstrap 5 provides the initial styling foundation, complemented by custom reusable components and CSS variables.

Frontend architecture must support independent reuse of chat components and embedding functionality.

## ADR-004: Database Provider Abstraction

**Decision:** Support SQLite and PostgreSQL using Entity Framework Core.

SQLite is intended for lightweight installations and development.

PostgreSQL is the recommended production database.

Both providers share the same domain model and application contracts.

Provider-specific migrations must be maintained independently.

Database selection is configuration-driven.

## ADR-005: Realtime Communication

**Decision:** Use SignalR as the default realtime communication provider.

Application services must not depend directly on SignalR Hub implementations.

An abstraction will allow alternative realtime providers in future releases.

Message persistence is independent of realtime delivery.

## ADR-006: Authentication

**Decision:** Use ASP.NET Core Identity for local authentication and support external authentication through OAuth 2.0/OpenID Connect.

Initial authentication options:

- Email/password.
- Google.
- Microsoft.

Authentication providers must be configurable.

Authorization must be policy-based and support installation, organization and workspace scopes.

## ADR-007: File Storage

**Decision:** Introduce a storage provider abstraction.

Initial implementations:

- Local filesystem.
- S3-compatible object storage.
- Azure Blob Storage.

File metadata is stored in the database. Actual file content is stored through the configured storage provider.
Message attachments keep the provider name alongside their storage key so a new default does not change
how older records are read. A provider change is not a data migration; moving bytes and switching references
requires the later verified migration workflow.

## ADR-008: Multi-tenancy

**Decision:** Design for multi-tenancy from the beginning.

The initial implementation uses shared database infrastructure with organization-level data isolation.

The architecture must distinguish:

- Installation.
- Organization.
- Workspace.
- User.
- Membership.
- Resource ownership.

Tenant boundaries must be enforced server-side.

## ADR-009: Localization

**Decision:** Localization is a first-class platform feature.

Initial languages:

- English (en).
- Spanish (es).

React uses i18next.

.NET uses ASP.NET Core Localization and resource files.

User interface language, notification language and message language are separate concepts.

## ADR-010: Application Modes

**Decision:** Support three configurable usage modes through shared application functionality.

1. General-purpose chat.
2. Business communication.
3. Embedded chat.

These modes must not have separate messaging engines.

Feature availability is controlled through configuration and authorization policies.

## ADR-011: Embeddable SDK

**Decision:** Provide JavaScript and React integration packages.

The SDK communicates exclusively through public API and realtime contracts.

The widget must support anonymous and authenticated visitors.

Authenticated visitor identity is established through short-lived server-issued tokens.

Private application credentials must never be exposed to browser clients.

*Phase 10 note:* implemented as the installation-served loader `widget.js` (plain JavaScript API) and the React package `web/packages/chat-embed`; both drive the iframe widget of ADR-024 and use only the public `/api/v1/widget` and `/hubs/widget` contracts.

## ADR-012: Messaging Persistence

**Decision:** Persist messages before publishing realtime events.

Use a transactional outbox pattern for reliable event dispatch.

SignalR delivery is not considered proof of database persistence or recipient delivery.

Message history is retrieved through cursor-based pagination.

## ADR-013: API Architecture

**Decision:** Use versioned REST APIs.

Initial API prefix:

`/api/v1/`

SignalR is used for realtime notifications and messaging events.

REST remains the authoritative interface for operations and message history.

## ADR-014: Licensing

**Decision:** Use the MIT License.

The project must include:

- LICENSE.
- README.md.
- CONTRIBUTING.md.
- SECURITY.md.
- Installation documentation.
- Deployment documentation.
- API documentation.

Third-party dependencies must be reviewed for license compatibility.

*Phase 12 note (2026-11-23):* fulfilled for release 0.1.0. The copyright holder is "Audorix" (owner
decision). `LICENSE`, `README.md`, `CONTRIBUTING.md`, `SECURITY.md` (private reporting through GitHub
security advisories), `docs/installation.md`, `docs/deployment-docker.md` and `docs/api/` are in
place. The dependency review (`docs/third-party-licenses.md`, generated by
`scripts/third-party-licenses.mjs`) found only permissive licenses in what ships.

## ADR-015: Deployment

**Decision:** Support both self-hosted and SaaS deployment models.

Initial deployment uses Docker.

The application must support externalized configuration, persistent storage and independent database configuration.

The architecture must not require a proprietary cloud service.

## ADR-016: Scalability

> Phase 21: multi-instance support is now available as an option — see ADR-035 (Redis backplane, shared presence and rate limits).

**Decision:** Build for horizontal scalability without implementing distributed infrastructure prematurely.

Initial deployment may use a single application instance.

Future multi-instance deployments must support:

- Shared persistent database.
- Distributed realtime delivery.
- Shared presence state.
- Distributed event dispatch.
- Shared attachment storage.

Do not rely on process-local state for durable application functionality.

## ADR-017: Message Identifiers and Ordering

**Decision:** Use GUID-based entity identifiers and stable message ordering.

Message creation uses UTC timestamps.

Pagination uses a stable cursor based on creation timestamp and identifier.

Message sending supports idempotency keys to prevent accidental duplicate submissions.

## ADR-018: Security

**Decision:** Security must be enforced at the application boundary and within domain operations.

Requirements include:

- Authentication.
- Authorization.
- Tenant isolation.
- Rate limiting.
- Secure session handling.
- Input validation.
- Secure attachment processing.
- Origin validation for embedded widgets.
- Audit logging for security-sensitive actions.

## ADR-019: Initial Product Scope

**Decision:** Deliver a working general-purpose chat application first, with business and embedded capabilities developed on the same foundation.

The initial release includes:

- Authentication.
- Users and profiles.
- Contacts.
- Private conversations.
- Group conversations.
- Realtime messaging.
- Presence.
- Message receipts.
- Attachments.
- Localization.
- Responsive UI.
- Basic administration.

Advanced channels, support workflows, AI integrations, voice and video are future extensions.

---

**ADR maintenance policy**

New architectural decisions must be documented using numbered ADRs.

Existing accepted decisions should not be silently changed. Superseded decisions must retain their original record and reference the replacement ADR.

## Review findings and proposed additional decisions

The nineteen source ADRs above preserve the supplied draft's direction. The following records resolve gaps found during analysis. Their status is **Proposed**. They must not silently override the source baseline or be represented as already accepted.

### ADR-020: Explicit release boundaries

**Status:** Accepted — 2026-11-23, by the project owner, as proposed below. By then R1 (Phases 1–9), R2 (Phase 10) and R3 (Phase 11) had each passed their phase, and release 0.1.0 (Phase 12) shipped all three.

**Context:** ADR-019 prioritizes general chat, while the implementation roadmap also includes widgets and business channels. The draft's sample configuration enabled embedded chat before its implementation phase.

**Decision proposed:** Define R1 as core chat (Phases 1–9 plus applicable release work from Phase 12), R2 as embedded chat (Phase 10), and R3 as business extensions (Phase 11). Keep channels and widgets disabled until their release gates pass. Preserve basic organizations and workspaces in R1 for isolation. Treat reactions, support ticketing and automation as deferred.

**Consequence:** Phase numbers remain stable, but documentation, security and deployment work begins in Phase 1 and is required at every release. A feature flag cannot make an unimplemented feature available.

### ADR-021: Personal and organization conversation ownership

**Status:** Accepted — 2026-11-22, by the project owner, as proposed below (explicit `ScopeKind`; the alternative of a mandatory default organization was not chosen). Phase 3 implements the organization/workspace membership model this relies on; conversation scope fields arrive with Phase 5.

**Context:** General-purpose contact chat and organization isolation coexist, but the draft does not define ownership of conversations between personal users.

**Decision proposed:** Use an explicit `ScopeKind` with `Personal` and `Organization`. Personal conversations authorize by participation. Organization conversations require both active organization membership and conversation access; workspace-scoped conversations also require workspace access. Do not infer personal access solely from a null organization ID. Widgets belong to an organization, including a designated organization for a single-installation deployment.

**Alternative:** Require every conversation to belong to an organization and supply a default organization for consumer deployments. This is simpler structurally but changes the personal-chat model and needs an explicit product decision.

**Consequence:** Identical participants may have distinct personal and organization chats. Direct-conversation uniqueness includes scope. No implicit cross-organization sharing is introduced.

### ADR-022: Durable ordering and reconnect recovery

**Status:** Accepted — 2026-11-22, by the project owner, for Phase 5 (extends ADR-017 without changing its source record). Phase 5 implements the per-conversation sequence (`conversations.last_sequence` protected by a concurrency token, unique `(conversation_id, sequence)` on history entries) for history cursors and unread counts; the durable change sequence and change feed were completed in Phase 22 (ADR-036).

**Context:** Timestamp/ID ordering gives stable history, but it does not alone recover missed edits, deletions, receipts or out-of-order realtime notifications.

**Decision proposed:** Retain GUID identifiers and UTC timestamps. Add a transactionally allocated per-conversation message sequence and a separate durable change sequence. Use the message sequence for history cursors, and the change sequence for reconnect catch-up. Allocate sequences with database concurrency control, not an unprotected `MAX + 1`. A retained change feed contains only information authorized for the caller; expired cursors require a fresh snapshot.

**Consequence:** This supersedes timestamp/ID as the authoritative history cursor only if accepted. Clients deduplicate by event ID and reconcile mutations by entity version. Outbox publication remains at-least-once, not exactly-once. The change feed is a synchronization aid, not a conversion to event sourcing.

### ADR-023: Receipt semantics and membership revocation

**Status:** Accepted — 2026-11-22, by the project owner, for Phase 6. Implemented as per-participant `last_delivered_sequence` and `last_read_sequence` watermarks (forward only, capped at the conversation's last position, read implies delivered); direct chats show sent/delivered/read, groups "read by N of M".

**Decision proposed:** “Sent” means committed to the database. “Delivered” requires an authenticated recipient client acknowledgement. “Read” requires a recipient read acknowledgement. Track monotonic participant watermarks and aggregate across that participant's devices. Dispatch success alone never creates a delivery receipt. Participants cannot acknowledge another participant's messages or positions they cannot access.

**Consequence:** Receipt state remains separate from notification delivery. Membership revocation invalidates API access, download access and realtime subscriptions; reconnecting does not restore revoked access. Exact history visibility on joining or leaving a group remains a product decision.

### ADR-024: Widget authentication and upload lifecycle

**Status:** Accepted — 2026-11-23, by the project owner, for Phase 10: iframe widget with a small loader script (the Shadow DOM alternative is not used); host servers sign identity tokens as HS256 JWTs with a per-widget secret; responders are organization members chosen per widget; "balanced" visitor limits.

**Decision proposed:** First-party web authentication uses secure HttpOnly cookies and CSRF protection. Embedded visitors use separate, short-lived, narrowly scoped tokens. A host backend signs or obtains identity assertions; the browser never receives a signing secret. Domain restrictions are an abuse-control layer, not proof of visitor identity. Prefer an iframe widget for isolation; a Shadow DOM implementation remains an alternative requiring its own browser security review.

**Consequence:** The iframe recommendation differs from the draft's Shadow DOM default and requires acceptance before Phase 10. Anonymous sessions need quotas and abuse limits. Attachments remain private and unavailable until validation completes; if configured scanning is unavailable, they remain quarantined. Object storage and database changes require compensating cleanup because they do not share one transaction.

**Phase 7 note (2026-11-22):** the upload half is implemented as described for signed-in users (server-streamed uploads, `PendingUpload → Quarantined → Ready/Rejected → Deleted`, record committed before the bytes are written, tracked and retried content removal, no public or signed URLs). The widget half and the status of this ADR remain open until Phase 10.

**Phase 10 implementation (2026-11-23):**

- *Isolation.* `widget.js` (served by the installation) creates a sandboxed iframe of `/embed.html` and only resizes it. Messages between the two are checked both ways (`event.source` is the other window, `event.origin` the expected origin; replies are posted to that origin only). The embed page is the only frameable page: the web server sends `Content-Security-Policy: frame-ancestors` with the widget's exact allowed origins (from `GET /api/v1/widget/{id}/frame-policy`; nginx `auth_request` in Docker, a Vite middleware in development), `'none'` for unknown or disabled widgets. Since Phase 57 enabled widgets also allow `'self'`, so the widget settings can frame the chat for the owner's test conversation (the test session is handed over by message; visitor sessions still require an allowed origin). Every other page keeps `X-Frame-Options: DENY`.
- *Visitors.* A visitor is a stand-in account (`users.is_visitor`, undeliverable `.invalid` address, permanently locked out, excluded from people search and organization lookups) plus a `visitors` row. Sessions are opaque random bearer tokens (only their SHA-256 is stored) sent as `Authorization: Bearer`, or as `access_token` on `/hubs/widget` only; they last 30 days and slide while used. No cookies are involved, so the widget API (`/api/v1/widget`) has no antiforgery filter and cannot be driven cross-site, and a visitor token never satisfies a signed-in user policy.
- *Identity.* `IdentityTokens.Verify` accepts exactly `alg: HS256`, compares the signature in constant time, requires `aud` = widget id, `sub`, `iat` not in the future (1 minute skew), `exp` in the future and `exp − iat` ≤ `Widgets:IdentityTokenMaxLifetime` (1 hour). The secret is generated by the server, shown once, stored with Data Protection, and can be replaced (old tokens stop at once). The same `sub` maps to the same visitor and conversation.
- *Abuse limits (owner's "balanced" choice).* Anonymous sessions only if the widget allows them, at most 5 per hour per client address; 20 messages per minute per session; the reported embedding origin must be an allowed origin; one conversation per visitor; attachments for identified visitors only, through the same upload pipeline as members. Sessions are created only when a visitor opens the chat (or the host identifies them), never on page view. Limits are process-local (one API instance, ADR-016); per-address limits need `Network:TrustedProxies` behind a reverse proxy.
- *Conversations.* `ConversationType.Website` in the widget's organization, created with the first message, with the widget's active responders as participants. The visitor participant (`is_visitor`) passes access checks without organization membership; responders use their normal chat. `/hubs/widget` delivers only the visitor's conversation events (never presence or private chats) and re-checks the session on every call and periodically.

### ADR-025: Private (ephemeral) chats

**Status:** Accepted — 2026-11-22, by the project owner, who requested the feature for Phase 7 and chose: lifetime bound to the initiator's sign-in session; one-to-one with an invitation the other person must accept; attachments held in server memory only.

**Context:** People want conversations that leave nothing behind. ADR-012 (persist before publishing) and ADR-022/023 (durable sequence, receipts) assume every message is stored; a "private" mode cannot reuse them without storing what it promises not to store.

**Decision:** Private chats are a separate, non-persistent model. They live in the API process memory (`PrivateChatRegistry`) and are never written to the database, attachment storage, outbox or logs. Eligibility is the same as for a direct conversation (contacts or members of a shared active organization, never across a block). The initiator invites; nothing can be sent before the invitee accepts. The chat belongs to the initiator's sign-in session: the initiator reaches it only from that session; it ends when the initiator ends it, signs out, or the session is revoked or expires (checked on sign-out/revocation immediately and by a sweep), when the invitation expires or is declined, when a block appears, and on shutdown. Ending wipes message texts and zeroes file buffers, then tells both people (`PrivateChatChanged` with a reason). Messages are delivered only to the initiator's session connections and the invitee's connections (`PrivateMessageCreated`). Limits bound memory (messages, bytes per chat, files, chats per person). Files use the same type allow-list and signature checks as attachments; with scanning configured an unavailable scanner refuses the file.

**Consequences:** No history, receipts, edits, offline delivery or reconnect catch-up: a client that was offline sees what is still in memory when it returns, and nothing after the chat ended. A restart ends every private chat. The model is single-instance; scale-out needs sticky routing or a shared ephemeral store (never a durable one). The server still sees the plaintext in memory — this is "not saved", not end-to-end encryption, and the UI says so, including that screenshots cannot be prevented. Downloads are `no-store`.

### ADR-026: Business communication — channels, teams, guests and support

**Status:** Accepted — 2026-11-23, by the project owner, for Phase 11, choosing: public and private channels with history from the join; channel-scoped guests; teams as member groups with permissions inheriting downwards; a Support Agent role with an inbox and assignment.

**Context:** Implementation §12.2 asks for the channel access model, guest history and workspace/team permission inheritance before Phase 11. Architecture §5.2–5.3 lists teams, channels and support conversations; §10 lists Team Manager, Guest and Support Agent roles.

**Decision:**

- *Channels* are conversations (`ConversationType.Channel`) of one workspace, using the shared messaging engine (messages, receipts, attachments, realtime). Names are unique per workspace (case-insensitive). Public channels can be found and joined by any active member of the workspace; private ones only by being added. History is visible from the join, as for groups. Access needs active participation, organization membership and **workspace membership**; leaving a workspace ends its channels, and the access queries also check it.
- *Permissions inherit downwards:* organization owners/administrators → workspace administrators → channel managers (participants with the administrator role) → members. Higher levels manage every channel below them, also private ones they are not in. Channel managers moderate messages like group administrators.
- *Teams* are named groups of workspace members with Team Managers who manage the team's membership. Adding a team to a channel adds its members and links it, so people who join the team later join the channel too; leaving the team or unlinking it removes nobody. Teams grant membership only, never administration.
- *Guests* are separate `OrganizationGuest` records, deliberately **not** organization memberships, so every membership rule (directory, presence, direct conversations, groups, workspaces, browsing channels) excludes them by construction. Owners/administrators invite an email address into one channel; the invitee accepts (an invitation reveals nothing about accounts). Guests see only those channels, from their join, and never manage. Each organization can switch guests off (`organizations.guests_enabled`), which suspends all of its guests at once.
- *Organization-specific configuration* lives on the organization row (guests on/off, who creates channels) and affects that organization only.
- *Support agents:* a role flag on organization membership that combines with member/administrator/owner. Website conversations (Phase 10) carry a status (open/closed) and at most one assignee. Agents and owners/administrators see the organization's whole inbox and assign agents, administrators or responders who take part; responders see and work the conversations they are in. Whoever takes a conversation joins it with the **whole** history (support needs the visitor's earlier messages). A visitor's new message reopens a closed conversation. Assignment and status changes are history entries; the visitor's widget does not show them.

**Consequences:** One more access dimension (workspace) is checked on every channel operation and in the realtime recipient queries. Guests in a channel see its member names. Support staff who are not in a conversation learn about it through `ConversationUpdated` with `change: "inbox"` on creation, assignment and status changes, not on every visitor message (the inbox also refreshes every 30 seconds). No SLAs, tags, canned answers or automation yet.

### ADR-027: Account deletion and data retention

**Status:** Accepted — 2026-11-23, by the project owner, for Phase 13, choosing: messages stay and show "Deleted user"; deletion waits while the person is the only owner of an organization; retention of inactive anonymous visitors, never confirmed accounts and (optionally) old messages.

**Context:** The decision register left "account deletion and retention" open until before public release; ARCHITECTURE §16 lists retention policies as an extension point; the audit log already expires (Phase 9). Messages, receipts and history entries refer to their author, so removing account rows outright would either break history or delete other people's conversations.

**Decision:**

- *Erase, keep the row.* Deleting an account erases what identifies the person in one transaction: email and user name (replaced by an undeliverable placeholder, so the address can register again), password, external logins, roles, tokens, sessions, contacts, contact requests, blocks, team and guest records, widget responder entries, support assignments, unsent uploads and, for website visitors, the visitor record. The account and profile rows stay with `deleted_at_utc` set and the stored name "Deleted user"; clients show a localized label (`deleted: true` on user summaries).
- *Leave through the normal paths.* Before erasure the person leaves every organization and every group, channel and support conversation with the usual history entries and group owner succession, and private chats end. Direct conversations keep the participation so the other person still reads the history; nobody can send into them any more (`recipient_deleted`).
- *Who and how.* People delete their own account after confirming the password (or, for accounts without one, typing their email address). Installation administrators delete other accounts. Refused while the person is the only owner of an organization (`sole_owner`; nothing is handed over automatically) or the last enabled administrator. Every step can run again, so an interrupted deletion completes by repeating it. Audited as `auth.account_deleted` / `admin.user.deleted`.
- *Organizations can be deleted* by their owners (typing the name) and by installation administrators, so a sole owner always has a way out: conversations, messages, files, workspaces, teams, guests, invitations and widgets go, file content first; the organization's website visitors are erased.
- *Retention* (`Retention:*`, live settings, applied every six hours): anonymous visitors inactive for 90 days are erased; accounts never confirmed are removed after 30 days (only while confirmation is required; deleted outright when nothing refers to them); messages older than N days are deleted with their files when an administrator switches it on (off by default). Message ages are compared on a `created_at_ticks` column so SQLite and PostgreSQL behave the same.

**Consequences:** History keeps its shape and authorship without identifying deleted people. Message text a deleted person wrote stays readable by the people who received it — the owner's choice; it is stated in the deletion dialog. Backups keep deleted data until they expire (docs/backup-restore.md). Retention of whole conversations, per-organization policies, legal hold and exports remain out of scope (Implementation §9).

### ADR-028: Message search

**Status:** Accepted — 2026-11-23, by the project owner, for Phase 14: search is provider based, with the database's own full-text search as default and OpenSearch as an alternative. The recommended matching (every word as a prefix, accent- and case-blind) and scope (message text and attachment file names, filters, conversation quick jump) were applied as defaults because the owner did not choose otherwise.

**Context:** Implementation §9 deferred "advanced search". Search must never show what a person cannot read: conversation access depends on organization, workspace and guest rules, and group history is visible only from the join (ADR-023 and the Phase 5 decision). Installations range from a single SQLite file to PostgreSQL deployments that may already run OpenSearch.

**Decision:**

- *Port and providers.* `ISearchProvider` (index, remove, clear, search, check) with two implementations: **Database** (default) — SQLite FTS5 (`unicode61`, diacritics removed) or a PostgreSQL generated `tsvector` (configuration `simple`) with a GIN index, both in a `message_search` table; **OpenSearch** — one index over its REST API (no client library), a lower-case/ASCII-folding analyzer and `prefix` queries. `Search:Provider` selects one (settings file or environment; restart).
- *One matching rule.* The application normalizes indexed text and query words the same way (lower case, accents removed, non-alphanumerics as separators); every query word must match the start of a word. Results are newest first with a cursor (creation time, message id), identical across providers.
- *Authorization outside the engine.* The search service computes the caller's scopes from the conversation list (same access rules) as (conversation, first visible position) pairs and passes them as filters. Every match is re-read from the database and dropped if it is no longer a live, visible message, so a stale index cannot disclose anything.
- *Indexing through a queue.* Every created, edited or deleted message (and attachment link) adds a `search_queue` row in the same transaction (EF `SaveChanges` hook); bulk deletions (retention, organization deletion) add theirs explicitly. A background indexer applies the queue every `Search:IndexInterval` (2 s) and completes rows only after the provider accepted them; an unavailable engine just delays indexing. The migration queues every existing message; a newly created OpenSearch index re-queues everything; administrators can rebuild the index.
- *Feature switch.* `Search:Enabled` is a live setting; when off the API answers `403 search_disabled` while indexing continues.

**Consequences:** Search results lag message changes by a few seconds. OpenSearch receives message text, so it must be secured like the database (TLS, credentials, private network) and is not covered by the database backup; it can always be rebuilt. Switching providers requires a rebuild (the old index is not updated while unused). Ranking is by recency, not relevance; no typo tolerance, stemming or search inside file contents.

### ADR-029: Email and Web Push notifications

**Status:** Accepted — 2026-11-23, by the project owner, for Phase 15: batched emails soon after messages stay unread (people can choose daily or off); Web Push that follows the existing preview setting; every conversation that is not muted notifies.

**Context:** Implementation §9 deferred push integrations. Phase 8 added in-app desktop notifications, which only work while ChatX is open. People who are away need to learn that messages wait, without leaking message text more widely than they allowed.

**Decision:**

- *Email.* A message that is still unread `Notifications:EmailDelay` (15 min) after it arrived, for a person who is not connected, goes into one email listing the conversations waiting (at most ten, with counts), at most one email per `Notifications:EmailInterval` (1 h). "Daily" sends at most one per 24 h; "off" none. Each message is emailed once: `conversation_participants.last_notified_sequence`. Message excerpts only with the person's preview setting on. Recipients follow the access rules: active participants, not muted, not the author, not visitors, confirmed and not deleted accounts; in support conversations the assignee (or, unassigned, all responders). Demo accounts and demo conversations never email. The upgrade counts everything existing as already notified.
- *Web Push* (RFC 8030) with message encryption (RFC 8291, `aes128gcm`) and VAPID (RFC 8292), implemented on the platform's ECDH/ECDSA/HKDF/AES-GCM, no new dependency. The installation's VAPID key pair is created on first use and stored in the database with the private key protected by Data Protection. Browsers subscribe from the account page; a subscription belongs to the sign-in session that created it and stops when that session ends. New messages are queued with the message (`push_queue`) and pushed to recipients who have no open connection; the payload is title, body (sender and, with previews, an excerpt), conversation link and tag. Push services answering 404/410 drop the subscription; five failures in a row too.
- *Service worker* `/sw.js` shows push notifications and opens the conversation; it caches nothing.
- *Switches.* `Notifications:EmailEnabled` and `Notifications:PushEnabled` are live settings; the delay and interval too.

**Consequences:** Email and push go to third parties (the email provider; the browser vendor's push service, which sees only encrypted payloads, timing and size). Presence is process-local (ADR-016), so a second API instance would not know who is online. Mentions, per-conversation notification levels, quiet hours and mobile push (APNs/FCM apps) are not included.

### ADR-030: Emoji reactions and threads

**Status:** Accepted — 2026-11-23, by the project owner, for Phase 16: any emoji, at most 20 different ones per message; threads in a side panel with an optional "also send to the conversation"; threads have their own unread state and notify their followers; quote replies stay.

**Context:** Phase 6 gave messages quote replies. Busy groups and channels need lighter feedback than a message ("👍") and side discussions that do not flood the main conversation.

**Decision:**

- *Reactions* are rows `message_reactions` (message, person, emoji), unique per message, person and emoji. An emoji is one Unicode text element containing a symbol and no letters, digits or spaces (skin tones, flags and joined sequences count as one), at most 32 UTF-16 units; anything else is `400 reaction_invalid`. A message carries at most 20 different emoji (`409 too_many_reactions`); an emoji already present can always be added by others. Reactions are not part of the message version: the realtime event `ReactionChanged` carries the message's complete new set, and history returns them with each message. Reactions are removed with the message; they are not available in website conversations, private chats (ADR-025) or for visitors.
- *Threads.* A reply in a thread is an ordinary message of the conversation (same sequence, receipts, search, retention, edit and delete rules) with `thread_root_id` pointing to a top-level message. Threads are one level deep. A reply is hidden from the main timeline and from the conversation's unread count unless it was sent with "also send to the conversation" (`shown_in_conversation`). The first message keeps a reply count and the last reply time.
- *Thread state* per person lives in `thread_follows`: following (authors of the first message and of replies follow automatically; anyone can follow or stop) and a thread read position. History returns each thread's summary with the caller's unread count and following state.
- *Notifications* (ADR-029): a hidden thread reply notifies the thread's followers only (push and email, with the conversation's mute still applying); an echoed reply notifies like any message.

**Consequences:** History queries filter on `thread_root_id`/`shown_in_conversation` (indexed). Older clients see echoed replies as normal messages and do not see hidden ones. Thread-level mute, nested threads and reaction notifications are not included.

### ADR-031: Mentions and notification levels

**Status:** Accepted — 2026-11-23, by the project owner, for Phase 17: named mentions; `@everyone` and `@here` for anyone in groups and channels of up to 20 participants, above that for owners and administrators only; per-conversation levels All / Only mentions / Nothing with All as default and existing mutes becoming Only mentions; a Mentions view.

**Context:** Phases 15 and 16 notify about every message of a conversation that is not muted, and thread replies to followers. In busy groups and channels people mute and then miss what is meant for them.

**Decision:**

- *Format.* Message text stays plain; the composer inserts `@Display Name` and the client sends `mentionUserIds` with the message. The server keeps a mention only for active participants of the conversation (`400 mention_invalid` otherwise, at most `Messaging:MaxMentions`, 50) and ignores the author. Display names in the text are not parsed, so renames and older clients do no harm.
- *Broadcasts.* `@everyone` and `@here` are read from the text as whole words (not inside an address such as `x@everyone.example`), in groups and channels only. `@everyone` mentions every participant; `@here` those online when the message is sent. With more than `Messaging:EveryoneMentionLimit` (20) participants only owners and administrators may use them (`403 mention_everyone_forbidden`).
- *Storage.* `message_mentions` holds one row per mentioned person (named, everyone or here), ordered by send time in ticks; rows go with the message (deletion, retention) and the account. Mentions are fixed when the message is sent; edits do not change them.
- *Levels.* `conversation_participants.notification_level`: `All` (default), `Mentions` (the former mute) or `Nothing`. Push and email: All as before; Mentions only for messages mentioning the person; Nothing never. A mention also reaches someone who does not follow the thread it was written in. The API keeps `muted` (true for anything but All) and accepts `muted` in the settings request.
- *Mentions view.* `GET /api/v1/mentions` lists the caller's mentions in messages they can still read, newest first, each unread while its message is unread (in the conversation, or for a thread reply kept in the thread, in the thread); `GET /api/v1/mentions/unread` counts them for the navigation badge.

**Consequences:** `@everyone` in a large channel writes one row per participant. Names are not highlighted in the timeline (owner decision: Mentions view only). Mentions are not available in website chats or private chats. Not included: mention-specific email timing, user groups (`@team`), keyword alerts.

### ADR-032: Pins, saved messages and forwarding

**Status:** Accepted — 2026-11-23, by the project owner, for Phase 18: pins by either person in direct conversations and by owners and administrators in groups and channels, at most 50 per conversation; forwarding as a copy credited to the original author; saved messages as bookmarks shown only while readable.

**Context:** Important messages get lost in busy conversations; people want to keep messages for themselves and share them elsewhere. Search (Phase 14) and mentions (Phase 17) open a conversation but not the message.

**Decision:**

- *Pins.* `message_pins` (one per message, unique), up to `MessagePin.MaxPerConversation` (50, `409 too_many_pins`); only messages shown in the conversation (not thread replies kept in their thread); not in website chats (`400 pins_unavailable`). Pinning records a `Pinned` history entry that refers to the message like a reply (so a later deletion shows as deleted); unpinning records nothing. Participants get `ConversationUpdated` with change `pins`. A deleted message loses its pin.
- *Saved messages.* `saved_messages` per person (unique per message, at most 1000). The list shows only messages the person can still read (participation, visible history, not deleted, access re-checked); nothing is copied. Bookmarks go with the message, and with the account when it is deleted.
- *Forwarding.* `POST …/messages/{id}/forward` makes a new message from the caller in another conversation they take part in: the text and copies of the ready files (new attachment records and stored objects, counted against the caller's quota; the originals were already checked and scanned), with `forwarded_from_user_id` set to the original author. No reference to the source conversation is stored or shown, so forwarding reveals nothing beyond what the forwarder chose to share. An optional comment is sent just before the copy. Idempotent by the client message id. Not from or to website chats (`400 forward_unavailable`); private chats have no server copy to forward.
- *Jump to message.* Web links carry `message` (and `thread` for replies kept in their thread); the conversation loads older pages until the message is there and highlights it.

**Consequences:** Forwarded files take storage again (no deduplication). The history check constraint now allows a reply reference on `Pinned` entries. Not included: pinned-message notifications, folders or notes for saved messages, forwarding to several conversations at once.

### ADR-033: Rich text as Markdown source

**Status:** Accepted — 2026-11-23, by the project owner, for Phase 19: Markdown-style formatting stored as typed; no link previews; formatting by keyboard shortcuts and a toolbar.

**Context:** Messages have been plain text since Phase 6. People want emphasis, code, lists and links, without the security and privacy cost of storing or rendering HTML, and without the server fetching URLs.

**Decision:**

- *Storage.* The message body stays the text the person typed; no HTML, no new columns, no migration. Length limits are unchanged. Older clients show the markers.
- *Subset.* `**bold**` / `__bold__`, `*italic*` / `_italic_` (only at word boundaries, so `snake_case` and `2*3*4` stay text), `~~strike~~`, `` `code` ``, fenced code blocks, `> ` quotes, `- ` / `* ` / `1. ` lists, `[text](url)` and bare `http(s)://` links. Only `http`, `https` and `mailto` links become clickable, opening in a new tab with `rel="noopener noreferrer nofollow"`. Mentions of the people a message mentions (ADR-031), and `@everyone` / `@here` when used, are highlighted, yours more strongly.
- *Rendering.* The web app (and the visitor widget) parse the subset into React elements; no HTML string is ever inserted, so any text is safe to render.
- *Plain places.* Emails, push notifications and reply previews use `MessageText.ToPlain` (markers dropped, link texts followed by their address); the web app does the same for toasts, search results, mentions, saved and pinned lists. Search indexes the source text; the tokenizers ignore the markers.
- *No link previews.* The server never fetches linked pages (no SSRF exposure, no tracking of what people share).

**Consequences:** Formatting is per line (no nested lists, tables, headings or images). A future phase can add a different renderer for other clients from the same source text.

### ADR-034: Drafts, scheduled messages and reminders

**Status:** Accepted — 2026-11-23, by the project owner, for Phase 20: drafts (text and reply target) kept on the server per conversation and thread; scheduled messages that, if they cannot be sent, stay listed with the reason; reminders delivered in the app, by push and by email.

**Context:** People switch devices mid-message, want to send at a better time, and want to come back to a message later. All three must keep the access rules that apply when something is finally sent or shown.

**Decision:**

- *Drafts* (`message_drafts`): one per person, conversation and thread (`thread_key` is the thread's first message or the empty id), saved by the web app about a second after typing stops; empty text without a reply target removes it. No files. Drafts unchanged for 30 days are removed hourly. Private to their owner; removed with the account.
- *Scheduled messages* (`scheduled_messages`, `scheduled_message_files`): text, reply target, thread placement, mentions and the sender's unsent uploads, sent up to 30 days ahead (at most 50 waiting per person). At their time `PlanningDispatchService` (every `Planning:DispatchInterval`, 15 s) sends each one as its author through `MessagingService.SendAsync`, in its own scope and with a fixed client message id (`scheduled:{id}`), so every rule applies then and a retry never posts twice. Sent schedules are removed; a refused send is kept with its error code (`failed`) until the person removes it. Uploads attached to a waiting schedule are excluded from the 24-hour cleanup of unsent files.
- *Reminders* (`reminders`): on a message the person can read, up to a year ahead (at most 100 pending). When due: marked `due`, a `ReminderDue` realtime event to the person's open apps, and when they are not online a push notification and an email (unless their email notifications are off; text only with previews on). Reminders on messages that can no longer be read are dropped silently. They stay listed until marked done.
- *Realtime.* `PlanningChanged { kind }` tells the person's other devices to refresh their lists.

**Consequences:** Scheduled sends are as reliable as the dispatcher (a stopped API sends them late, not never); times are compared in UTC ticks on every database. Not included: recurring messages, snoozing, drafts with files.

### ADR-035: Optional Redis scale-out and session purging

**Status:** Accepted — 2026-11-23, by the project owner, for Phase 21 (release readiness): an optional Redis backplane with shared presence and shared rate limits, off by default; ended sign-in sessions purged; a CI workflow. Supersedes the single-node limitation of ADR-016 when Redis is configured.

**Context:** Realtime connections, presence and rate limits lived in one process, so a second API instance would miss messages, show wrong presence and multiply sign-in limits. Ended sessions were never removed, and nothing ran the tests automatically.

**Decision:**

- *Default unchanged.* Without `ScaleOut:Redis` the API is a single server exactly as before (`LocalClusterPresence`, `LocalRateCounter`).
- *With `ScaleOut:Redis`* (a StackExchange.Redis connection string; keys and channels under the required, environment-specific `ScaleOut:Prefix` shared by every node in that environment):
  - SignalR uses the Redis backplane, so events reach users and conversation groups on every instance.
  - Presence: each instance keeps its connections locally and records "this instance has user X online" in a Redis sorted set per user (members are instances, scores are expiry times), renewed every 20 s and expiring after 60 s, so a crashed instance's entries vanish. "Online" (notifications, `@here`, presence snapshots) means online on any instance; online/offline changes are announced only when the first instance gains or the last loses the person.
  - Rate limits: sign-in limits and website-visitor limits count in Redis fixed windows shared by every instance; if Redis is unavailable they fail open (the readiness check reports Redis).
  - Readiness includes a Redis check; startup logs that scale-out is on.
- *Not shared:* private chats (ADR-025) stay in one instance's memory, so with several instances they need everyone on one instance or must be switched off (a startup warning says so). Revoking a session closes its sockets on other instances at their next session check (30 s).
- *Session purge:* `Retention:ClosedSessionDays` (30, live setting) deletes sessions that expired or were signed out that long ago, with those browsers' push subscriptions, in the retention job.
- *CI:* `.github/workflows/ci.yml` builds and tests the .NET solution (SQLite and a PostgreSQL service) and type-checks, tests and builds the web app on every push and pull request.

**Consequences:** Running several instances needs Redis and a load balancer with WebSocket support and cookie affinity for negotiation and fallback requests. Redis backplane delivery is not a substitute for load-balancer affinity when the client negotiates transports. The Redis code is exercised in tests through an in-memory stand-in, not a real Redis; see Phase 52 for the real-dependency acceptance setup.

### ADR-036: Reconnect catch-up, capacity targets and the web bundle budget

**Status:** Accepted — 2026-11-23, by the project owner, for Phase 22 (performance). Completes the change feed of ADR-022 and resolves the "performance and capacity targets" question in the register below.

**Context:** After a dropped connection the web app reloaded the open conversation's latest page, so edits, deletions and reactions to older messages were missed until a full reload. There were no agreed capacity targets and no way to measure them, the first page load downloaded every page of the app, and the conversation list was returned whole.

**Decision:**

- *Change feed.* Every new or changed history entry, and every entry whose reactions changed, adds a row to `change_log` (identity id, conversation, entry, time) in the same transaction as the change (`ChatXDbContext`, like the search and push queues). `GET /api/v1/changes/cursor` returns an opaque cursor for "now"; `GET /api/v1/changes?since=` returns the current state of every changed entry the caller may still see (membership and visible-from position re-checked), the ids of conversations touched, and a new cursor.
  - *Limits (owner decision):* more than **500** changes, or a cursor older than the **24-hour** retention, returns `reset: true` and the client reloads; the purge runs with the hourly planning cleanup.
  - *Ordering:* identity values can commit out of order, so the returned cursor only advances past changes older than 5 seconds; clients may receive a recent change twice and deduplicate by entry id and version.
- *Capacity targets (owner decision, "mid-size", one server):* 2,000 connected people, 100 messages a second, p95 send under 300 ms, p95 history page under 200 ms, no errors. `tools/Audorix.KnockTwice.LoadTest` measures them against any installation through the public API (it needs a test installation in development mode); it also reports delivery latency to each recipient (target p95 under 1 s).
- *Web bundle.* Pages other than the conversations, home and sign-in pages are loaded on demand (`React.lazy`), the SignalR client is loaded when realtime starts, and `scripts/check-bundle.mjs` fails CI when the first download exceeds 180 kB gzip or any chunk 80 kB.
- *Presence audience (owner decision, after the first baseline).* Presence goes to contacts and to people sharing an active direct chat or group, minus blocks, instead of everyone sharing an organization. Channels and website chats do not count (their size is unbounded; groups are capped by `Conversations:MaxGroupParticipants`). The audience was the whole organization, so connecting everyone in a 2,000-person organization meant about 4 million announcements; it is now bounded by a person's chats.
- *Conversation list pages.* `GET /api/v1/conversations/page?limit=&after=` returns the list in the same order 50 at a time (at most 200); the existing unpaged endpoint stays for other callers. The page boundary is (activity time, id), so a conversation that becomes active moves to the top and arrives through realtime updates rather than being repeated.

**Consequences:** The change log grows with message volume (one small row per change) and is pruned after a day. The feed covers history entries and reactions; receipts, membership and conversation settings are refreshed by reloading the conversation and list, as before. The list endpoint still reads all of a person's memberships and pages after sorting, which keeps the response and profile lookups small but not the query; a database-side page is a later step if lists of thousands of conversations appear. **The targets are not met yet:** the first baseline ([Phase 22 record](releases/phase-22-performance.md)) sustained about 25 messages a second with 2,000 people on a shared workstation. It also showed that presence announcements grew with the square of an organization's size, which the presence decision above removes; throughput remains follow-up work. People who only share an organization no longer see each other online; they see each other once they talk.

### ADR-037: A lighter send path

**Status:** Accepted — 2026-11-23, by the project owner, for Phase 23 (send-path speed; scope: fix the known costs, deeper changes only with the owner's go-ahead).

**Context:** The Phase 22 baseline sustained about 25 messages a second with 2,000 people. One send ran 22 statements inside the request: the session check, access checks, the save, then the inline publish re-read the outbox row and the message and described it, and the response described it a second time. Under load, concurrent sends in one group lost the sequence race three times and reached clients as 409.

**Decision:**

- *Describe once.* After saving, a new message is described once and that view is both published and returned; the outbox row stays as the safety net and is removed after publishing, exactly as before. A message saved a moment ago cannot have reactions, pins or thread replies, and has files or mentions only when the send added them, so those lookups are skipped (`ConversationService.DescribeNewAsync`). History, edits and the background dispatcher still describe in full.
- *Session check cache.* `SessionCheckCache` (singleton) trusts a session validated within the last 15 seconds, never past its expiry and never when its activity write (every 5 minutes) is due. Revoking through `SessionService` (sign-out, "sign out other sessions", password change, administration, account deletion) removes the entry at once. With several API instances another instance may accept a revoked session for up to 15 seconds; realtime connections were already re-checked every 30 seconds.
- *Sequence conflicts.* A send retries up to 8 times (was 3) with a random back-off of 5–20 ms doubling up to 200 ms, before answering 409.

**Consequences:** A plain text send runs 8 statements (was 22). On the Phase 22 workstation, 2,000 people now meet every target at 50 messages a second (send p95 80 ms) and reach 42.8 of 100 messages a second when overloaded ([Phase 23 record](releases/phase-23-send-path.md)); 100 is not met yet. Revocation on other instances is delayed by up to 15 seconds when scale-out is used. The background push and search queues still work per message and are the next candidates.

### ADR-038: Conversation row lock for message positions, batched push

**Status:** Accepted — 2026-11-24, by the project owner, for Phase 24 (reach 100 messages a second; owner decision: keep strict, gap-free order).

**Context:** Positions were taken optimistically: a send read the conversation's last position, ran its checks and saved with that position as a concurrency token. In a busy group, concurrent sends lost the race, repeated every read and, after eight tries, answered 409. The push worker read each conversation, its mentions and all participants once per message.

**Decision:**

- *Append lock.* Right before a message takes its position, the send opens a transaction whose first statement is a no-op update of the conversation's row (a row lock in PostgreSQL, the write lock in SQLite), re-reads the conversation, saves the message and commits. Concurrent sends to the same conversation wait for each other for the few milliseconds of the save instead of failing; other conversations are not affected. Positions stay unique and gap-free (a failed save rolls back). The concurrency token stays, so writers that do not take the lock (system events such as renames or member changes) still retry as before. Publishing happens after the commit, outside the lock.
- *Batched push.* The push worker handles a batch of queued messages together: each conversation and its participants are read once, mentions for the whole batch in one query, presence, subscriptions and authors once per batch.

**Consequences:** A send in a busy group now waits rather than retries; the eight-try loop remains only for the rare race on the same client message id. See the [Phase 24 record](releases/phase-24-throughput.md) for the measurements.

### ADR-039: Pluggable support routing queue providers

**Status:** Accepted - 2026-11-25, by the project owner: provide database and Redis queue providers now, default to the database, and leave Azure Service Bus and RabbitMQ for later.

**Context:** Release 2 needs to route new website conversations to eligible agents and hold work while agents are busy or offline. Installations should not need Redis to use support, while larger deployments may want broker-based distribution.

**Decision:**

- Support conversation history and case state remain in the configured relational database regardless of queue provider.
- Define an application-owned provider contract for routing work. The initial choices are `Database` and `Redis`, configured by `SupportQueue:Provider`; missing configuration means `Database`.
- Installation administrators manage the provider in **Admin → Providers**. The choice and Redis connection are stored in the installation settings file and apply after restart; the connection is write-only in the API. Redis can be tested from the candidate configuration before saving.
- The database provider uses durable queued work with leases and retries. It supports the configured SQLite and PostgreSQL profiles.
- The Redis provider uses Redis Streams and consumer groups. A database outbox records routing work in the same transaction as the case/message update, then dispatches it to Redis. Redis work is acknowledged after successful processing; the stable work ID makes redelivery safe.
- A broker outage must not lose accepted visitor messages or cases. Retain failed routing work for retry and expose provider health and queue lag.
- Azure Service Bus and RabbitMQ are future adapters to the same contract; they are not initial dependencies.

**Consequences:** The database remains required and authoritative. Redis adds an optional operational dependency when selected; it improves cross-instance work distribution but does not change case storage or routing rules. The outbox adds database writes and requires cleanup/retention rules for completed work.

### ADR-040: Partner rooms

**Status:** Accepted — 2026-12-24, by the project owner, for Phase 76. Refines ADR-026 (channel-scoped guests).

**Context:** Guests could be invited to any channel, only by people who manage the organization's members, and every guest had one fixed 90-day end date for the whole organization. Members had no clear sign that outsiders were reading along, and nobody was named as responsible. Removing a guest from the organization left their room memberships in the database, so a later invitation to one channel gave them back the others.

**Decision:**

- *Partner room.* A channel created as a partner room: always private, labelled for everyone in it. Guests can only be invited to partner rooms. A channel cannot be changed into one or back.
- *Host.* The creator is the host, always one of the room's managers. A manager can make another member the host; when the host leaves, the longest-standing manager takes over, else the longest-standing member. Guests cannot be hosts. A room with only guests left has no host until a manager from the organization takes over.
- *Who lets guests in.* The room's managers, for their own room, and people who manage the organization's members, for every partner room. The organization switch for guests still suspends all of them.
- *End date per room.* The inviter chooses 7, 30, 90 (default) or 365 days from acceptance; managers can set a new period from today. The organization guest record lasts as long as the longest room and ends with the last one.
- *Ending access.* Every request, live event, push and email checks the date. A sweep, once a minute, then ends the participation and records it in the room. Removing a guest ends every room; a new invitation is a new stay with history from then on.
- *Upgrade.* Channels with an active guest or an open guest invitation become private partner rooms, hosted by their longest-standing manager. Guests keep their end date.

See the [Phase 76 record](releases/phase-76-partner-rooms.md).

**Consequences:** A public channel that had guests becomes private on upgrade: its members stay, but others in the workspace no longer find it. Inviting a guest to an ordinary channel is refused with `partner_room_required`.

### ADR-041: A personal, reversible archive

**Status:** Accepted — 2026-12-24, by the project owner, for Phase 77.

**Context:** People could not put a conversation away without leaving it. The only archive was the one of a whole channel, which makes it read-only for everyone.

**Decision:**

- *Personal.* Direct chats, groups and channels can be archived by each person for themselves. Nobody else sees it or is told. Nothing is deleted, membership does not change, and the conversation can still be opened, searched and written in. Website conversations are left out: the support inbox has its own closed status.
- *Coming back.* A message that would notify the person takes the conversation out of their archive: any message at the level "all messages", only mentions at "only mentions", and none at "nothing". Replies kept in a thread count for people who follow it. The person's own message also takes it out. History entries such as joins and renames do not.
- *Saved with the message.* The archive is cleared by one update inside the send transaction, so the stored state is the only truth and clients do not work it out.
- *Lists.* `GET /conversations/page` leaves the archive out and has `archived=true` for it; `GET /conversations` still returns everything, marked `personallyArchived`. Archived conversations do not count as unread or as needing a reply. A pin and the archive exclude each other. Leaving and rejoining starts outside the archive.

See the [Phase 77 record](releases/phase-77-personal-archive.md).

**Consequences:** Every sent message costs one more small update, limited to the conversation's participants. API clients that page through the conversation list no longer see archived ones unless they ask.

### ADR-042: A restore window for deleted messages

**Status:** Accepted — 2026-12-25, by the project owner, for Phase 78. Refines the rule that deleting a message erases its text and files at once.

**Context:** Deleting a message was final. A slip of the hand, or a manager removing the wrong message, could not be repaired, not even from the person's own data.

**Decision:**

- *Who.* Whoever deleted the message can restore it: authors what they deleted themselves, managers what they removed from a group or channel, while they still are managers. An author cannot undo a manager's removal. Nobody else can see that a message can be restored, or its text.
- *How long.* 30 days by default. Installation administrators choose 0 to 365 days (`Retention:DeletedMessageDays`); 0 erases at once, as before. The end is worked out from the current setting, so a shorter window also applies to what is already deleted.
- *What.* Messages with their files. Deleting an account or an organization stays final.
- *Kept apart.* The message becomes a tombstone without text at once, as before. The text waits in its own table, `deleted_messages`, and the files get the status `Retained`, which no download, gallery or search accepts. Code that reads history cannot show a kept text by mistake.
- *Coming back.* The message returns to its position as a new version, with its text, files, mentions and its place in the thread. Reactions, pins and bookmarks are not kept. Nobody is notified again.
- *Purge.* After the window a restore is refused, and a job that runs every minute erases the text and the files. The person can also erase a message for good earlier. Deleting the account of the person who deleted a message erases it too, because nobody could restore it any more. Message retention (`Retention:MessageDays`) and deleting an organization remove kept copies as well.

See the [Phase 78 record](releases/phase-78-restore-window.md).

**Consequences:** "Deleted" now means hidden from everyone at once and erased after the window. Privacy notices should say so. Kept files take up storage and count towards their owner's quota until they are erased; "Delete for good" frees the space at once. Storage migrations copy kept files too.

### ADR-043: Conversation exports that expire

**Status:** Accepted — 2026-12-25, by the project owner, for Phase 79.

**Context:** People need a copy of a conversation for their records or to hand over. An export takes messages out of the reach of permissions, deletion and retention, so it needs its own limits.

**Decision:**

- *Who.* Whoever manages the conversation: owners and administrators of a group or channel, either person in a direct chat, and support staff who take part in a website conversation and may manage it. Never guests or website visitors.
- *What.* A ZIP with JSON, a readable HTML page and, if chosen, the attached files up to a total size. It holds what that person can read themselves; deleted messages appear only as deleted.
- *Visible.* Everyone in the conversation sees an entry in the history, and the audit log records it. Both are written when the export is requested, so a failed export is visible too.
- *Expiry.* 7 days from when it is ready; installation administrators choose 1 to 90 days. There is no "for ever". The end is worked out from the current setting. After it the download is refused, and a job erases the content.
- *Private to its creator.* Nobody else can download it, not even other managers. Each download checks access to the conversation again.
- *Built in the background.* A worker claims a request with a lease, reads the history in pages and writes through temporary files. The result goes to the attachment storage, but is not an attachment: it has its own table and never appears in galleries, search or quotas.
- *Safe to open.* Text is encoded, the page has no scripts and blocks outside content, and file names are cleaned so that unpacking cannot write outside the folder.

See the [Phase 79 record](releases/phase-79-conversation-exports.md).

**Consequences:** A message deleted after an export was made stays in that export until it expires, and in downloaded copies for good. Privacy notices should mention exports. Exports need storage and temporary disk space beyond the quotas. The JSON format has a version number; the importer planned for Phase 80 can build on it.

### ADR-044: Importing a Slack export

**Status:** Accepted — 2026-12-25, by the project owner, for Phase 80.

**Context:** A team that moves here wants to keep its history. The file comes from outside, can be edited, and can be large. An import that stops half-way must not leave duplicates.

**Decision:**

- *Source.* The ZIP file a Slack workspace owner downloads. Only public and private channels; never direct messages.
- *Who.* Organization owners, into a workspace they belong to. Each source channel becomes a new channel; existing channels are never changed.
- *Dry run first.* Uploading only checks the file. The check and the import use the same reader, so the report says what the import does, with a reason for every record left out.
- *People.* Authors are matched by email address to active members with a confirmed address. All others get a stand-in: a name without email address or sign-in, as website visitors have, which goes with the organization. Nobody is invited.
- *Marked.* Every imported message says so, because the file proves nothing about its author.
- *Files by name only.* The export has links, not files. The server makes no connection to outside.
- *Retries.* Each batch is saved in one transaction with the position it reached, and that position is a concurrency check. One row for each source channel and organization makes later imports skip what is complete.
- *Hidden until complete.* A channel gets its people and its visibility at the end.
- *Bounded.* One unfinished import for each organization and person, limits on the file and its unpacked size, and the file is erased after the import or after 7 days.

See the [Phase 80 record](releases/phase-80-slack-import.md).

**Consequences:** People who join the organization after the import are not linked to their old messages. New messages written in Slack after the import cannot be added to a complete channel. Another source needs its own reader; the rest can be used again.

### ADR-045: Linking Microsoft 365 documents

**Status:** Accepted — 2026-12-25, by the project owner, for Phase 81. A check with a real Microsoft tenant is open.

**Context:** Teams keep their documents in OneDrive and SharePoint. They want to point to them from a conversation without copying them and without changing who may read them.

**Decision:**

- *Each organization sets it up.* Its owners and administrators enter their own Microsoft Entra app registration, limited to one tenant. The installation has no shared app.
- *Each person connects their own account.* The server asks Microsoft Graph as that person, with delegated read-only permissions. It has no access of its own to the drive.
- *A link, not a copy.* A message keeps the name, type, size and address as they were when it was sent. Linking never changes permissions at Microsoft.
- *Names are visible.* Everyone in the conversation sees the name, and the sender is told. Therefore these messages can be forwarded only within the organization.
- *Read by the server.* The client sends only the ids of a document. Name and address come from Microsoft.
- *Our own dialog.* Microsoft's file picker needs access tokens in the browser; here they stay on the server.
- *Stored with the message.* The documents are a JSON column of the message, so deletion, restore, retention and exports treat them like its text.
- *Provider as a field.* Settings, connections and documents name their provider, so that Google Drive (Phase 82) can use the same tables.

See the [Phase 81 record](releases/phase-81-microsoft-drives.md).

**Consequences:** Names do not follow later changes at Microsoft, and a link can lead to a document that was moved or deleted. Client secrets expire and have to be renewed by the organization. `Files.Read.All` and `Sites.Read.All` cover everything the person can read, because a narrower delegated permission cannot list SharePoint sites.

### ADR-046: Google Drive next to Microsoft 365

**Status:** Accepted — 2026-12-25, by the project owner, for Phase 82. A check with a real Google Workspace is open.

**Context:** Companies with Google Workspace want the same as ADR-045: link a document without copying it or changing who may read it.

**Decision:**

- *The same rules as ADR-045.* Each organization enters its own OAuth client, each person connects their own account, and a message keeps a link, not a copy.
- *My Drive as well as shared drives.* The dialog offers both, like OneDrive and SharePoint.
- *Both drives at once.* An organization can set up Microsoft and Google, and one message can link documents from both. The API names the drive in its addresses and with each document.
- *Only the company's accounts.* The organization enters its Workspace domain, and the server compares it with the domain Google confirms in the sign-in.
- *The permission `drive.readonly`.* Google does not accept the narrower metadata permission for listing shared drives.
- *Shortcuts lead to their target.* The message links the document itself.

See the [Phase 82 record](releases/phase-82-google-drives.md).

**Consequences:** `drive.readonly` is a restricted scope, so a Workspace administrator may have to allow the app. Search covers a whole drive, because Google cannot search in a folder and everything below it. The addresses of the unreleased Phase 81 API changed.

### ADR-047: Documents on company drives

**Status:** Accepted — 2026-12-25, by the project owner, for Phase 83, as a pilot. Checks with a real Microsoft tenant and Google Workspace are open.

**Context:** Some companies want the files of their conversations in storage they own and manage, while the chat still decides who can open them.

**Decision:**

- *SharePoint libraries and Google shared drives.* The organization's owners and administrators choose one. It applies to new files only.
- *Documents only.* Pictures, audio and video stay in the installation's storage, which serves playback better.
- *The app's own identity.* An app registration with `Sites.Selected`, or a service account that is a member of one shared drive. No person's account is used, so files stay reachable when someone leaves.
- *Conversation access decides here.* Every download goes through the server. The drive's own permissions still apply there, and the settings say so.
- *Refuse rather than divert.* When the drive cannot take a document, the upload fails with the reason. Documents never end up outside the chosen place.
- *Content is compared when read.* People can change files in the drive, so a document whose checksum differs is not handed out.
- *Random names without an extension.* They reveal nothing, and SharePoint does not treat the files as Office documents.
- *A store per organization in the storage registry.* An attachment names its store as its storage provider, so earlier files stay readable after the organization chooses another one.

See the [Phase 83 record](releases/phase-83-company-storage.md).

**Consequences:** A document is read completely before it is sent, also for a part of it. Expired secrets make documents unreadable until they are renewed. The installation's backups do not contain these files. A drive that refuses delays the deletion of its own files only.

### ADR-048: Moving documents between storages

**Status:** Accepted — 2026-12-25, by the project owner, for Phase 84. Checks with a real Microsoft tenant and Google Workspace are open.

**Context:** ADR-047 applies to new documents only. Companies also want their existing ones in their drive, and a way back. The installation's own storage migration moves everything of every organization and pauses uploads at the end, which does not suit one organization.

**Decision:**

- *The organization's owners and administrators move their own documents,* always to where new ones go. No operator is needed.
- *One document at a time, while people keep chatting.* Each attachment names its storage, so a half-finished move is a valid state and no switch at the end is needed.
- *The original is deleted at once,* after the copy was read back and compared. Moving back is the undo. Keeping originals would leave documents where the company no longer wants them.
- *Planned clean-ups in the database.* A copy gets a clean-up record before it is written. One conditional transaction switches the attachment, removes that record and adds one for the original. Whatever a crash, a stop or a deletion in between leaves behind is deleted from these records.
- *The storage key is a concurrency token.* Whoever read the old place cannot delete the attachment's record without its file.
- *Counts only, no file names.* Owners may not be in the conversations.
- *Linked documents stay at their source.* The person who linked one can save a copy, with their own access and after a question that says who will be able to open it. The link stays.

See the [Phase 84 record](releases/phase-84-company-drive-move.md).

**Consequences:** Free space at the provider is not known before the start. A database backup from before a move no longer matches the storages. The settings of an emptied drive are kept until its originals are deleted.

### ADR-049: Service accounts and webhooks

**Status:** Accepted — 2026-12-26, by the project owner, for Phase 85. A pilot with a customer's system is open.

**Context:** Organizations want their CRM, ticket system or reports to follow support cases. Until now that needed a person's sign-in, and nothing told other systems about changes.

**Decision:**

- *Service accounts belong to an organization, not to a person,* and only read: support cases, and as a separate right their messages. Private notes are never included.
- *A sign-in scheme of their own.* A key opens `/api/v1/integration` only. It carries no user identifier, so nothing made for people can accept it. Only a hash is stored.
- *Webhooks carry IDs and states only.* No text, names or email addresses leave through them; receivers that may know more ask with a service account.
- *Events are written in the same transaction as the change,* where every save of a support case passes. A worker turns them into one delivery per webhook. None is lost, and one that is sent twice has the same ID.
- *Standard Webhooks* for headers and signature, instead of a format of our own.
- *Three days of attempts, 30 days of history,* and sending again by hand. One worker at a time per webhook, several webhooks at the same time.
- *Public addresses only.* The check is made on the address the connection is opened to. Redirects and proxies are not used, and the answer's content is neither read nor stored, so a webhook cannot be used to look into the server's network.
- *Owners and administrators manage them,* and everything they do is in the audit log.

See the [Phase 85 record](releases/phase-85-integrations.md).

**Consequences:** Deliveries can arrive twice and out of order; receivers must expect that. Installations that want to reach internal systems must allow private networks for all organizations at once. Installations whose server reaches the internet only through a proxy cannot send webhooks.

### ADR-050: Ticketing connector

**Status:** Accepted — 2026-12-26, by the project owner, for Phase 86. A pilot with a real Zendesk account is open.

**Context:** Support teams hand some cases to colleagues who work in a ticketing system. Until now they copied text by hand, and nobody saw in the case what became of it.

**Decision:**

- *Zendesk first,* behind an interface that other systems can implement later.
- *One connection per organization,* set up by owners and administrators. Agents need no account there; the ticket names the agent. It uses an OAuth client, because Zendesk has deprecated API tokens.
- *The agent sees and edits what is sent.* Administrators approve further fields one by one, all off at first. Private notes and the conversation are never added.
- *One ticket per case,* enforced by the database.
- *Saved before it is sent.* A request keeps its ID and exact content until the ticket is confirmed. Zendesk recognizes a repeated key for two hours only, so a repetition first looks for a ticket with the request's ID.
- *The ticketing system owns the ticket's status.* It is read regularly and shown. It changes nothing in the case, and Knock Twice writes nothing to a ticket after creating it.
- *Fixed host.* An account is a name under `zendesk.com`, so the connection cannot be used to reach other servers.

See the [Phase 86 record](releases/phase-86-ticketing.md).

**Consequences:** Statuses can be a few minutes old. Agents see the number and status of any ticket the connection's user can see, if they know its number, but not its content. Data sent to Zendesk is not deleted with the case.

### ADR-051: Operator recovery tools

**Status:** Accepted — 2026-12-26, by the project owner, for Phase 87.

**Context:** Operators back up with their own tools. Nobody noticed when a backup stopped, and a restore could only be judged by looking around in it.

**Decision:**

- *Operators' own tools make the backups* and report the result with a command. It works with every database and storage, and Knock Twice needs no rights to dump databases or write to backup places.
- *A restore is checked on the copy,* by a command that reads only. It does not use the Data Protection keys, because that could create a new one; it compares key identifiers.
- *Every file is read.* Its size and SHA-256 have been stored since it was uploaded.
- *Results are recorded in the live installation* through a file, so the copy needs no connection to it.
- *One email per problem* to installation administrators, and a warning in the administration as long as it lasts. Before the first report nothing is expected.

See the [Phase 87 record](releases/phase-87-recovery-tools.md).

**Consequences:** The status is as honest as the script that reports it: a wrong "ok" is only found by checking a restored copy. Checking reads every file, which takes time and may cost money with cloud storage.

### ADR-052: AI providers per organization

**Status:** Accepted — 2026-12-26, by the project owner, for Phase 88. A pilot with real provider accounts is open.

**Context:** Translation used one provider for the whole installation, and organizations had no say in where their messages went. Release 5 adds more AI functions with the same questions: who receives the text, who pays, and how it is stopped.

**Decision:**

- *Off until an owner switches it on,* per organization and capability. The owner enters the organization's own provider and key, or chooses the installation's if its administrators offer it. Personal chats use the installation's provider. Temporary private chats are never sent.
- *One small interface* (an instruction, a text, an answer with its token counts) with two implementations: the OpenAI-compatible chat interface, which hosted and self-hosted servers offer, and Claude through Anthropic's official SDK.
- *No fallback.* A failing provider or a declined request never leads to another provider or model. An organization would have to approve that first.
- *A monthly token limit that stops.* Tokens are reserved before a request and exchanged for the real numbers afterwards. Owners are warned at 80% and 100%.
- *Keys are protected* with Data Protection, never returned, and used only at the address they were entered for. Organizations' addresses pass the same check as webhooks, so they cannot reach the server's network.
- *Code and links are not sent.* Marks take their place, and an answer that loses one is refused.
- *A translation lives as long as the text it was made from.* It no longer keeps a copy of the original.

See the [Phase 88 record](releases/phase-88-ai-providers.md).

**Consequences:** Organizations that used translation have to switch it on after the upgrade. The permission `messages.translate` is still given by the installation's administrators. The Anthropic package is a new dependency.

## ADR-053: Translation for each reader

**Status:** Accepted (Phase 89, 2026-12-26)

**Context:** Translation worked message by message, on the web only, for people with a permission from the installation. Phase 89 brings it to threads and the mobile app, for reading whole chats.

**Decision:**

- *Each reader decides, chat by chat.* Automatic translation belongs to the person's participation in the conversation and is off at first. Nobody's choice changes what others see.
- *The apps ask for what is on the screen.* The server does not translate messages when they are sent. That would pay for text nobody reads.
- *In an organization that switched AI on, everyone who can read the chat may translate.* The owner decides and pays, and has a limit. Personal chats still need `messages.translate`, because the installation pays there.
- *One reading language per account,* the display language unless changed. The list is fixed: every additional language is another paid request for the same message, and any member can now ask.
- *The translation comes first, clearly marked, and the original stays one click away.*
- *Mentions are kept out like code and links,* so that names are neither sent nor translated.

**Consequences:** More people can use an organization's limit after the upgrade. Consent to a receiver is kept on each device, so it is asked again on a new one. Support cases keep their earlier switch until Phase 90.

## ADR-054: Support cases in two languages

**Status:** Accepted (Phase 90, 2026-12-26)

**Context:** Agents and customers often do not share a language. A wrong translation goes out in the organization's name, so quality and responsibility matter more than in a chat between colleagues.

**Decision:**

- *A switch of its own, off in every organization.* Owners who switched translation on for reading have not decided that customers get translations. The product asks for a quality check before it is switched on.
- *An agent sees every translation before it is sent.* The server only translates drafts; sending stays an ordinary message.
- *The message is the translation.* The widget, emails, tickets, exports and integrations keep working on what the customer really got.
- *The agent's text is kept apart and never travels with the message.* Customers and agents receive the same messages and live updates, so one forgotten filter would show it to the customer. The team reads it at a separate address.
- *Customers are told* that an answer was translated.
- *The customer's language belongs to the case.* The provider recognizes it once; an agent's correction wins.
- *Agents do not agree one by one* to the receiver of the text, as readers of other chats do: the organization has decided for its cases. Each agent can still read all cases as written.

**Consequences:** One more request per case for recognizing the language, and one or two per reply. The mobile app needs its own check step before it can send translations.

## ADR-055: Speech to text and a queue for AI jobs

**Status:** Accepted (Phase 91, 2026-12-26)

**Context:** Turning speech into text can take minutes, so nobody can wait for it with an open request as for a translation. Transcripts of voice notes, long recordings and meeting notes follow.

**Decision:**

- *Speech is a capability of its own* with its own provider, limit and switch. An owner who allowed translation has not allowed that recordings leave the installation. Organizations only; personal chats are never sent.
- *One interface: OpenAI's for transcriptions.* Hosted services and self-hosted servers offer it. Claude takes no audio.
- *The limit is in minutes,* because that is how speech is charged. The server measures the recording itself: neither the browser's claim nor every provider's answer can be relied on.
- *The queue is in the database,* like exports and imports, with a lease per job. It needs no further service, survives restarts and works with several servers.
- *One running job per organization* keeps one organization from blocking the others.
- *Cancelling and switching off take the lease away.* The worker notices within seconds, ends the request, and can no longer write a result.
- *Only failures that waiting can cure are tried again.*
- *What a job holds is short-lived.* A recording goes when it is no longer needed, a try-out after 24 hours.

**Consequences:** The database holds recordings of try-outs for a short time. Later jobs refer to files in conversations instead of copying them. Usage stores seconds where translation stores tokens.

## ADR-056: Voice notes as text

**Status:** Accepted (Phase 92, 2026-12-26)

**Context:** The provider and the queue from ADR-055 exist. A voice note belongs to a person, but it was sent to a conversation, and its text is content of that conversation.

**Decision:**

- *A switch of its own, off first.* Owners who connected a provider to try it have not allowed that members send it what others recorded.
- *Only on request.* Nothing is transcribed in advance: most voice notes are simply listened to, and every minute costs.
- *One text for everybody.* It is stored once with the file and travels with the message, so access, live updates and catching up after a break are those of the message. A text for each person would be paid for again and again.
- *It goes with the message,* in the same transaction. A result that arrives later finds no job and is not written.
- *The job refers to the file* and reads it when it runs. The queue holds no copy of a voice note.
- *The server decides the length,* up to five minutes. Longer recordings need timestamps and another way of reading, which is Phase 93.
- *Asking for consent is up to the app,* for each receiver, as for translation.

**Consequences:** Whoever recorded a voice note cannot prevent its transcription; owners are told so when they allow it. Exports and search do not know the text yet.

## Decision register requiring product input

| Decision | Current source / uncertainty | Recommended point of resolution |
| --- | --- | --- |
| Personal chat ownership | **Resolved** — ADR-021 accepted (explicit personal scope) | Done (2026-11-22) |
| Joining/leaving group history | **Resolved** (owner, 2026-11-22): members see history from the entry recording their join; people who leave or are removed lose access entirely; rejoining starts history again. | Done (Phase 5) |
| Direct conversations | **Resolved** (owner, 2026-11-22): personal direct chats only between contacts, organization direct chats between active members; one per pair per scope; never across a block. | Done (Phase 5) |
| Group roles and membership | **Resolved** (owner, 2026-11-22): owner / administrator / member; administrators manage members and settings, owners also roles; the longest-standing member becomes owner when the last owner leaves; personal groups add the adder's contacts, organization groups active members; leaving an organization ends its conversations. | Done (Phase 5) |
| Blocking within an existing group | **Resolved** (owner, 2026-11-22): a block never removes anyone from a shared group, but nobody can add a person they blocked or who blocked them, and no direct conversation can be opened across a block. Per-viewer filtering of a blocked person's messages is not required. | Done (Phase 5) |
| Edit and delete policy | **Resolved** (owner, 2026-11-22): authors edit their own messages for 15 minutes (`Messaging:EditWindow`) and delete them any time; deleted messages leave a tombstone; group owners and administrators may delete others' messages. Plain text up to 4000 characters with replies. | Done (Phase 6) |
| Idempotency retention | **Resolved** (owner, 2026-11-22): client message ids are unique per conversation and sender for ever (no expiry); a retry returns the original, a different body is a conflict. | Done (Phase 6) |
| Public user discovery | **Resolved** (owner, 2026-11-23): the Phase 3 default is kept — exact-email lookup for any signed-in user; name search only among people sharing an active organization; emails never returned; both switchable in the administration. | Done (Phase 13) |
| Presence visibility | **Resolved** (owner, 2026-11-23): the Phase 4 default was kept in Phase 13, then **changed in Phase 22** (owner, 2026-11-23, ADR-036) — presence is visible to contacts and people sharing an active direct chat or group (not a channel or website chat), never across a block; organization membership alone no longer shows presence; no "appear offline" option. | Done (Phase 22) |
| Installation setup | Owner-requested setup wizard (2026-11-22): protected by a setup code from the server log; writes a settings file below environment variables; offers a development mode without email confirmation. Unattended installs may preset `Setup:Token` or configure everything by environment. | Done (revisit with Phase 9 administration) |
| Attachment limits | **Resolved** (owner, 2026-11-22): 25 MB per file, 10 per message, 1 GB per person (all configurable); allow-list of images, PDF, Office, text/CSV and ZIP with content-signature checks; pluggable ClamAV scanning, off by default (quarantine until clean when on); unsent uploads removed after 24 hours; deleting a message deletes its files. | Done (Phase 7) |
| Private chats | **Resolved** (owner, 2026-11-22): ADR-025 accepted — one-to-one by accepted invitation, in memory only, living as long as the initiator's sign-in session, files in memory and wiped at the end. | Done (Phase 7) |
| Account deletion and retention | **Resolved** (owner, 2026-11-23): ADR-027 accepted — messages stay as "Deleted user"; deletion waits while someone is the only owner of an organization; retention of inactive anonymous visitors (90 days), never confirmed accounts (30 days) and, optionally, old messages. Advanced policies stay deferred. | Done (Phase 13) |
| Registration and organization creation | **Resolved** (owner, 2026-11-23): open registration and anyone may create organizations by default; administrators switch registration to invitation-only or closed and restrict organization creation to administrators, live from the administration. | Done (Phase 9) |
| Installation administration | **Resolved** (owner, 2026-11-23): feature switches, limits and languages are live database settings; providers are validated and saved to the settings file (restart required, secrets write-only); administrators manage accounts (disable, sign out, confirm, roles) without content access; a read-only Auditor role; audit log of administrative and security events kept 365 days. | Done (Phase 9) |
| Widget isolation and identity flow | **Resolved** (owner, 2026-11-23): ADR-024 accepted — iframe and loader; HS256 identity tokens signed by the host server with the widget secret; chosen organization members answer; balanced limits (anonymous sessions 30 days sliding, one conversation per visitor, 20 messages/minute, 5 anonymous sessions/hour per address, attachments for identified visitors only). | Done (Phase 10) |
| Channel access, guest history, team inheritance | **Resolved** (owner, 2026-11-23): ADR-026 accepted — public/private channels with history from the join; channel-scoped guests (history from their join, switchable per organization); teams as member groups, administration inheriting from organization to workspace to channel; Support Agent role with inbox, assignment and open/closed status. | Done (Phase 11) |
| Performance and capacity targets | **Resolved** (owner, 2026-11-23): ADR-036 — one server for 2,000 connected people and 100 messages a second, p95 send under 300 ms and history page under 200 ms, no errors; reconnect catch-up up to 500 changes or 24 hours, otherwise reload. | Done (Phase 22) |

These questions do not block creating the Phase 1 foundation. Resolve each before implementing the behavior it governs.
