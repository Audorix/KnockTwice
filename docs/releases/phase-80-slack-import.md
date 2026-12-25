# Phase 80: Importing from Slack

Organization owners can bring in the channels of a Slack workspace. The export file is checked first
and a report shows what would be imported and what is left out. Nothing changes until an owner starts
the import. See [ADR-044](../ADR.md#adr-044-importing-a-slack-export) for the decisions.

## Using it (web)

1. In Slack, a workspace owner exports the workspace data and downloads the ZIP file.
2. Here, open the organization → **Settings** → **Import from Slack** and choose that ZIP file as it is.
3. Read the report: messages, period and records left out for each channel, and how many authors are
   members here.
4. Choose the workspace and the channels, and select **Import**. The page shows the progress. You can
   leave it; the import continues on the server.

Invite people **before** starting the import. Authors are matched when it runs, and messages already
imported are not changed later.

The mobile app shows imported channels and messages, but cannot start an import.

## What is imported

| In Slack | Here |
| --- | --- |
| Public channel | A new public channel |
| Private channel (only if the export has it) | A new private channel |
| Archived channel | A new archived channel |
| Message, with its time and "edited" | The same, marked "imported from Slack" |
| Thread | A thread. A reply whose first message is missing becomes a normal message |
| Bold, strikethrough, code, links and mentions | The same. Mentions become text and notify nobody |
| File | Only its name: a Slack export holds links, not files |
| Direct and group messages, reactions, joins and other system notes, deleted messages | Not imported; the report counts them |

- Existing channels never change. If the name is taken, the new channel gets `-2`, `-3` and so on.
- Messages longer than 20,000 characters are split.
- Old messages do not notify anyone and are not unread. They can be searched.

## People

An author is matched to an active member of the organization by confirmed email address. All others
appear with their Slack name. For them the server keeps a name only: no email address, no sign-in, and
they are in no list of people. Nobody is invited.

The person who starts the import becomes administrator of every new channel. Matched people who were
in the Slack channel and are in the chosen workspace join it and see all of its history. People who
join later see messages from then on, as in every channel.

The mark "imported from Slack" is on every imported message, and in conversation exports. A ZIP file
can be edited before it is uploaded, so an imported message is no proof that the person wrote it.

## If it stops

Messages are saved in groups of 200, each together with the position it reached. After an error, a
restart or a crash the import continues after the last saved group, so nothing is written twice. It is
tried three times without progress, then shown as "Stopped"; **Try again** continues it.

A channel stays hidden until it is complete. A channel that was imported is not imported again in the
same organization, also not from a newer export. Deleting a stopped import removes the channel that was
only partly imported. Complete channels stay.

## Settings and limits

| Setting | Default | Meaning |
| --- | --- | --- |
| `Imports:MaxFileBytes` | 1 GB | Largest ZIP file (at most 10 GB; 0 turns importing off). Under **Administration → Settings** |

- One unfinished import at a time for each organization and each person.
- The ZIP file is stored in the attachment storage under `imports/`. It is erased within minutes after
  the import completes, or 7 days after the upload if it was not completed.
- While checking and importing, the server needs the size of the ZIP file in its temporary folder.
- The bundled nginx allows 1 GB for these uploads. **A reverse proxy of your own needs the same**: see the
  example in [Docker deployment](../deployment-docker.md). Otherwise larger files are refused.
- If `Retention:MessageDays` is on, old imported messages are deleted by it like all others. The report
  warns about this.
- A storage migration does not move ZIP files of unfinished imports: keep the old storage configured
  until they are finished or deleted.

## API

| Endpoint | What it does |
| --- | --- |
| `GET /api/v1/organizations/{id}/imports` | The organization's imports, `maxFileBytes` and `messageRetentionDays` |
| `POST /api/v1/organizations/{id}/imports` | Uploads the ZIP (multipart, field `file`) and checks it; answers 202 |
| `GET /api/v1/organizations/{id}/imports/{importId}` | One import with its report |
| `POST /api/v1/organizations/{id}/imports/{importId}/start` | `{ workspaceId, channelIds }`; answers 202 |
| `POST /api/v1/organizations/{id}/imports/{importId}/retry` | Continues a stopped import; answers 202 |
| `DELETE /api/v1/organizations/{id}/imports/{importId}` | Stops and removes it |

New history entry kind: `imported`. New field on messages: `importedFrom` (`slack` or empty). New error
codes: `import_in_progress`, `import_unfinished`, `import_not_ready` (409), `import_not_found` (404),
`import_too_large` (413), `import_not_slack_export`, `import_file_unreadable`, `import_too_many_files`
and `import_channels_invalid` (400), `imports_disabled`. The audit log records
`organization.import_started`, `organization.import_completed` and `organization.import_deleted`.

## Upgrading

The migration `AddWorkspaceImports` adds the empty tables `workspace_imports`, `imported_channels` and
`imported_people`, and the empty column `imported_from` on `conversation_events`.
