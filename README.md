<h1 align="center">Knock Twice</h1>

<p align="center">
  <strong>When Teams or Slack goes down, your company keeps talking.</strong><br>
  Team chat, website chat and customer support in one product, on your own server.
</p>

<p align="center">
  <a href="#try-it-in-five-minutes"><strong>Try it</strong></a> ·
  <a href="#what-you-get">What you get</a> ·
  <a href="#documentation">Documentation</a> ·
  <a href="ROADMAP.md">Roadmap</a> ·
  <a href="CHANGELOG.md">Changelog</a>
</p>

<p align="center">
  <a href="https://hub.docker.com/r/ikemyle/knocktwice-api"><img src="https://img.shields.io/docker/v/ikemyle/knocktwice-api?sort=semver&amp;label=version&amp;logo=docker&amp;logoColor=white" alt="Current version on Docker Hub"></a>
</p>

![A project channel in Knock Twice, with reactions, a mention and a pinned message](docs/assets/team-chat.png)

Keep your usual chat and run Knock Twice next to it as a [standby](ROADMAP.md#standby-chat), or use it
every day. Your messages and files stay on a server you control.

## What you get

- **Team chat.** Channels, groups and direct messages, with threads, reactions, mentions, files and search.
- **Website chat.** Add it to any website with one script tag. Your team answers from Knock Twice.
- **Support inbox.** Assign conversations, write internal notes and see which customers wait for a reply.
- **Every feature is free.** No paid edition and no price per person.

| Your customer writes on your website | Your team answers in the support inbox |
| :-: | :-: |
| ![Website chat open on an example bike shop](docs/assets/website-chat.png) | ![The same conversation in the support inbox](docs/assets/support-inbox.png) |

Pictures from version 1.2.1. The companies and people are invented.

## Try it in five minutes

You need [Docker](https://www.docker.com/products/docker-desktop/).

1. Download [`compose.quickstart.yaml`](https://raw.githubusercontent.com/Audorix/KnockTwice/master/docker/compose.quickstart.yaml)
   into an empty folder.
2. Run this in that folder:

   ```sh
   docker compose -f compose.quickstart.yaml up -d
   ```

3. Open <http://localhost:8080> and follow the setup wizard. The
   [quick start guide](docs/quick-start-docker.md) shows where to find the setup code.

Ready for a real server? Follow the [Docker deployment guide](docs/deployment-docker.md).

## Good to know

- **Internet outages:** the standby works when your usual chat service is down. Working without any internet
  connection is [planned, and not tested yet](ROADMAP.md#standby-chat).
- **Mobile app:** in development, not in the app stores yet. Today, use Knock Twice in the phone's browser.
- **License:** [MIT with one added condition](LICENSE): a small copyright notice stays visible. Version 1.2.1 and
  earlier are plain MIT.
- **New name:** Knock Twice will become [Ruentis](ROADMAP.md#renaming-to-ruentis).

If Knock Twice is useful to you, a star helps other people find it. Questions and problems are welcome in the
[issues](https://github.com/Audorix/KnockTwice/issues).

## Features

- **Chat:** direct and group conversations, replies, edits and deletions, delivered/read receipts,
  typing indicators, presence, unread counts and realtime updates (SignalR) across devices.
- **Messages:** reactions, threads, @mentions with an Activity page, pinned and saved messages,
  forwarding, rich text (bold, italic, code, lists, links), drafts, scheduled messages and
  reminders.
- **Files:** images, PDF, Office, text and ZIP attachments.
  - Checked by content and kept private.
  - Stored on disk or in S3-compatible storage.
  - Optional ClamAV scanning.
- **Private chats:** one-to-one chats that live only in server memory for the initiator's session and
  are never saved.
- **Organizations:** members with roles, invitations, workspaces, **channels** (public or private),
  **teams**, **guests** in **partner rooms**, and organization-specific settings.
- **Website chat:** embed a chat on any website with one script tag or a React component.
  - Visitors can be anonymous or identified by a token your server signs.
  - Members answer in their normal chat.
  - Support agents work an inbox with subjects, assignment, internal notes and open, pending or
    closed status.
- **Profiles:** profile photos and links (website, GitHub, LinkedIn, YouTube, Instagram, X) shown to
  contacts, light and dark themes.
- **Administration:** live settings, email/storage/captcha providers, user and organization
  management, roles (Administrator, Auditor) and an audit log.
- **Accounts:** email confirmation, password reset, revocable sessions, Google/Microsoft sign-in,
  Cloudflare Turnstile, rate limits, CSRF protection, account deletion that keeps conversations
  readable ("Deleted user").
- **Notifications:** email when messages stay unread (batched, daily or off) and browser push while
  Knock Twice is closed, following each person's preview setting.
- **Search:** find messages and file names across your conversations (prefix, accent-blind), with
  filters; database full-text by default, OpenSearch optional.
- **Data retention:** inactive website visitors and never confirmed accounts are removed
  automatically; message retention can be switched on.
- **Operations:**
  - Setup wizard on first start.
  - Health endpoints.
  - Explicit migrations.
  - Docker images on [Docker Hub](https://hub.docker.com/u/ikemyle) and Compose profiles.
  - Optional Redis for running several API instances.

## Get started

| You want to… | Read |
| --- | --- |
| Try it on your machine with Docker | [Quick start](docs/quick-start-docker.md): download [`compose.quickstart.yaml`](docker/compose.quickstart.yaml), run `docker compose -f compose.quickstart.yaml up -d`, then open <http://localhost:8080> |
| Run it on a server | [Docker deployment](docs/deployment-docker.md) (PostgreSQL + HTTPS) or [installation without Docker](docs/installation.md) |
| Get the Docker images | [`ikemyle/knocktwice-api`](https://hub.docker.com/r/ikemyle/knocktwice-api) and [`ikemyle/knocktwice-web`](https://hub.docker.com/r/ikemyle/knocktwice-web) on Docker Hub; the [Docker deployment](docs/deployment-docker.md) guide uses them |
| Develop it | [Getting started](docs/development/getting-started.md), [Docker development profiles](docs/development/docker.md) and [contributing](CONTRIBUTING.md) |

Every path starts with the **setup wizard** in the browser. It chooses the database, configures email
and creates the first administrator, after you enter the setup code the server prints
([where to find it](docs/installation.md#finding-the-setup-code)).

## Embed the website chat

```html
<script src="https://chat.example.org/widget.js" data-widget-id="YOUR-WIDGET-ID" async></script>
```

A complete example with server-signed identities is in
[examples/website-chat](examples/website-chat). The React component is in
[web/packages/chat-embed](web/packages/chat-embed).

## Documentation

| Topic | Document |
| --- | --- |
| Installation, upgrades, administrators | [installation.md](docs/installation.md) |
| Quick start on your computer (Docker) | [quick-start-docker.md](docs/quick-start-docker.md) |
| Docker deployment | [deployment-docker.md](docs/deployment-docker.md) |
| Backup and restore (with a restore drill) | [backup-restore.md](docs/backup-restore.md) |
| Database migrations | [database-migrations.md](docs/database-migrations.md) |
| Configuration reference | [development/configuration.md](docs/development/configuration.md) |
| Mobile app (Android and iOS) | [mobile.md](docs/mobile.md) |
| Mobile app: signing, Google Play and TestFlight | [mobile-release.md](docs/mobile-release.md) |
| API (guide + OpenAPI reference) | [api/README.md](docs/api/README.md) · [openapi-v1.json](docs/api/openapi-v1.json) |
| Architecture | [ARCHITECTURE.md](docs/ARCHITECTURE.md) · [solution boundaries](docs/development/architecture-boundaries.md) |
| Architecture decisions | [ADR.md](docs/ADR.md) |
| **Product roadmap** (next five releases) | [ROADMAP.md](ROADMAP.md) |
| Development history (phases) | [IMPLEMENTATION.md](docs/IMPLEMENTATION.md) · delivery records in [docs/releases](docs/releases) (release 0.1.0: [Phase 12](docs/releases/phase-12-open-source-release.md); next: [Phase 13](docs/releases/phase-13-hardening.md), [Phase 14](docs/releases/phase-14-search.md), [Phase 15](docs/releases/phase-15-notifications.md), [Phase 16](docs/releases/phase-16-reactions-threads.md), [Phase 17](docs/releases/phase-17-mentions.md), [Phase 18](docs/releases/phase-18-message-tools.md), [Phase 19](docs/releases/phase-19-rich-text.md), [Phase 20](docs/releases/phase-20-planning.md), [Phase 21](docs/releases/phase-21-release-readiness.md), [Phase 22](docs/releases/phase-22-performance.md), [Phase 23](docs/releases/phase-23-send-path.md), [Phase 24](docs/releases/phase-24-throughput.md), [UI redesign](docs/releases/ui-redesign.md); release 1.0.0: everything above) |
| Testing | [development/testing.md](docs/development/testing.md) |
| Third-party licenses | [third-party-licenses.md](docs/third-party-licenses.md) |

## Repository layout

```text
src/Api/Audorix.KnockTwice.Api                       HTTP host, setup wizard, migrate/grant-role commands
src/Core/Audorix.KnockTwice.Domain                   entities and invariants
src/Core/Audorix.KnockTwice.Application              use cases and ports
src/Core/Audorix.KnockTwice.Contracts                wire DTOs and error codes
src/Infrastructure/Audorix.KnockTwice.Infrastructure EF Core model, Identity, email, storage adapters
src/Infrastructure/Audorix.KnockTwice.Persistence.*  SQLite and PostgreSQL adapters with migrations
tests/                                          unit, architecture and integration tests
web/apps/chat-web                               React web app, embedded chat page, widget loader
web/packages/chat-embed                         React integration for the website chat
mobile/                                         React Native app for Android and iOS (Expo)
examples/website-chat                           example website with server-signed identities
docker/                                         Dockerfiles, nginx config, Compose profiles
scripts/                                        validation, migrations, license report, restore drill
docs/                                           guides, reference, ADRs, release records
```

The .NET code lives in the **Audorix.KnockTwice** namespaces and projects. Some public names still
carry the original name ChatX, for compatibility with existing installations and embeds: the
`ChatXWidget` JavaScript API, `X-ChatX-*` headers, `CHATX_*` variables and the `Audorix.ChatX.Api.dll`
file. They change in 2.0.

## Contributing and security

Contributions are welcome. See [CONTRIBUTING.md](CONTRIBUTING.md).

Please report vulnerabilities privately as described in [SECURITY.md](SECURITY.md), not in public
issues.

## License

[MIT with an attribution condition](LICENSE). Copyright 2026 KnockTwice by audorix.com.

Anyone running Knock Twice must keep the notice "Copyright 2026 KnockTwice by audorix.com", with its
link to audorix.com, visible on every page of the user interface. The web app shows it in the
footer of the signed-out pages, in a strip under the page when signed in, in the setup wizard
and in the open website chat. A branding removal key from Audorix lifts this condition for the
domains it names; see [Branding removal](docs/branding-removal.md). Releases up to and including
1.2.1 were published under the plain MIT license.

The React package in [web/packages/chat-embed](web/packages/chat-embed) is plain MIT
([its license](web/packages/chat-embed/LICENSE)), so it can be used in any website. The chat it opens
comes from a Knock Twice installation and shows the notice.

Third-party components are listed in
[docs/third-party-licenses.md](docs/third-party-licenses.md).
