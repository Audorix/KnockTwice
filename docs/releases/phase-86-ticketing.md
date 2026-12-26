# Phase 86: Ticketing connector (Zendesk)

An agent can create a Zendesk ticket from a support case, or link one that exists, and sees its number and status
beside the conversation. See [ADR-050](../ADR.md#adr-050-ticketing-connector) for the decisions.

> **Not yet used with a real Zendesk account.** It is tested against a simulation written from Zendesk's
> documentation. The checks to make with a pilot customer are at the end of this page.

## Connecting Zendesk

Owners and administrators connect the organization once. Agents need no Zendesk account for this.

1. In the Zendesk Admin Center, under **Apps and integrations**, add an OAuth client of the kind **Confidential**.
   Tickets are created as the client's user, so that user must be allowed to see and create tickets.
2. In Knock Twice, open the organization's **Settings** → **Zendesk tickets**. Enter the Zendesk address, the client
   identifier and the client secret.
3. Choose what else may be sent, then **Check and save**. The connection is tried before it is saved.

Knock Twice asks Zendesk for the scopes `tickets:read` and `tickets:write` only. Zendesk's older API tokens are not
supported: Zendesk has deprecated them.

## What is sent

| Content | When |
| --- | --- |
| Subject and summary | Always. The agent sees and edits both first. They start with the case's subject and the beginning of the customer's first message |
| Case number, the agent's name and a link to the case | Always |
| Priority, tags, the customer's name, the customer's email address | Each only if administrators approved it. All are off at first |

The agent sees all of it before sending. **Private notes and the conversation are never added.** The text becomes an
internal note of the ticket, not a public reply.

With the email address, the customer becomes the ticket's requester. Zendesk may then send them emails, depending on
the account's rules. The address was given by the customer and is not verified. Without it, the requester is the
connection's user.

## Working with tickets

- **One ticket per case.** Creating or linking one needs the right to change the case; whoever can read the case sees
  the ticket.
- **Link ticket** accepts a number or the ticket's address in the connected account.
- **The status is Zendesk's.** It is read about every 5 minutes and only shown. The case keeps its own status, and
  Knock Twice changes nothing in a ticket after creating it.
- **Unlink** removes the link only. The ticket stays in Zendesk.
- When the connection is removed or changed to another account, links stay with the status read last.

## No duplicate tickets

Every request gets an ID and is saved before it is sent. If Zendesk refuses it, nothing is kept and the agent can
correct the text. If no answer comes, nobody knows whether the ticket exists. The case then shows that the ticket is
not confirmed yet, and the server repeats the request:

- It first looks for a ticket with the request's ID (`external_id`). If there is one, it is used.
- Otherwise it sends the same content again with the same `Idempotency-Key`. Zendesk recognizes the key for two hours.
- Attempts are made for one day, at growing intervals. After that, **Try again now** and **Discard** remain.

The content is deleted from Knock Twice's database once the ticket exists.

## API

| Endpoint | What it does |
| --- | --- |
| `GET`, `PUT`, `DELETE /api/v1/organizations/{id}/ticket-system` | The connection (owners and administrators): `account`, `clientId`, `clientSecret`, `fields`. The secret is never returned |
| `GET /api/v1/support/conversations/{id}/ticket` | The case's ticket |
| `GET …/ticket/draft` | What would be sent |
| `POST …/ticket` | Create one: `subject`, `summary` |
| `PUT …/ticket` | Link one: `reference` |
| `POST …/ticket/retry`, `DELETE …/ticket` | Try again now; unlink or discard |

Connecting, creating, linking and unlinking are in the audit log, with the ticket number but without its content.

## Upgrading

- The migration `AddTickets` adds the empty tables `ticket_connections` and `external_tickets`. There are no new
  settings. The server must reach `https://<account>.zendesk.com`.
- **Backups:** the client secret needs the Data Protection keys, like other stored secrets.
- **Deleting data:** erasing a case here deletes the link, not the ticket. Delete that in Zendesk.

## Pilot with a customer (open)

1. Connect a real account and create a ticket with every field, and one with none of them.
2. Check that the text is an internal note, and which emails Zendesk's triggers send.
3. Check how required fields and custom statuses of the account behave.
4. Interrupt the network while creating a ticket, and see that there is one ticket afterwards.
5. Merge, delete and archive tickets, and see which status is shown.
