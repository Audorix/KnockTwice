# Phase 85: Service accounts and webhooks

Other systems of an organization, such as a CRM, a ticket system or a report, can now read its support cases and
hear about changes. See [ADR-049](../ADR.md#adr-049-service-accounts-and-webhooks) for the decisions.

> **Not yet used with a customer's system.** It is tested against a simulated receiver. The roadmap asks for one
> integration with a pilot customer before this is extended; see the end of this page.

Owners and administrators of the organization find both under **Settings** → **Connections to other systems**.
Everything done there is in the audit log.

## Service accounts

A service account reads support cases and can change nothing.

- **Two rights:** cases, or cases and their messages. Private notes are never included.
- **Cases contain personal data:** the customer's name, and the email address if they left one.
- **The key is shown once.** The server stores only a hash of it. It is valid for 90 days, a year or without end.
- **New key** and **Remove** end the old key at once.
- An organization can have 20 service accounts.

The key goes into the `Authorization` header. It opens these addresses only:

| Endpoint | What it returns |
| --- | --- |
| `GET /api/v1/integration/cases?status=open&limit=50` | Cases, highest number first. For the next page pass `nextBefore` as `before` |
| `GET /api/v1/integration/cases/{id}` | One case |
| `GET /api/v1/integration/cases/{id}/messages?limit=50` | The newest messages, oldest first. For earlier ones pass `nextBefore` as `before`. Needs the right to read messages |

```bash
curl -H "Authorization: Bearer ktsa_…" https://chat.example.com/api/v1/integration/cases?status=open
```

An unknown, expired or removed key gets `401`, a missing right `403`, and more than 300 requests a minute from one
address `429`. Attachments are listed with name, type and size; they cannot be downloaded this way.

## Webhooks

Knock Twice posts each chosen event as JSON to an `https` address.

| Event | When |
| --- | --- |
| `case.created` | A customer started a case |
| `case.assigned` | It was assigned to someone, or to no one |
| `case.status_changed` | Opened, waiting or closed |
| `case.priority_changed`, `case.tags_changed` | As the name says |
| `case.message_added` | The customer or the team wrote. `messageId` and `from` (`customer` or `team`) say which |
| `webhook.test` | Sent with **Send test** |

```json
{
  "type": "case.status_changed",
  "timestamp": "2026-12-26T10:15:00+00:00",
  "data": {
    "organizationId": "…", "caseId": "…", "caseNumber": 1042,
    "status": "closed", "priority": "high", "tags": ["refund"], "assigneeId": "…",
    "widgetId": "…", "test": false, "createdAt": "2026-12-26T09:58:12+00:00"
  }
}
```

**IDs and states only:** no message text, names or email addresses. A receiver that needs more asks with a service
account. The states are those right after the change. Without an assignee, `assigneeId` is missing. `test` is true
for cases from a widget's installation check. New fields can be added; ignore those you do not know.

### Checking the signature

Deliveries are signed as described by [Standard Webhooks](https://www.standardwebhooks.com), so its libraries work.
The secret starts with `whsec_` and is shown once. Without a library, for example in Node.js:

```js
import { createHmac, timingSafeEqual } from 'node:crypto';

// body: the request body as text, exactly as received, before parsing it
export function isFromKnockTwice(headers, body, secret) {
  const timestamp = headers['webhook-timestamp'];
  if (!(Math.abs(Date.now() / 1000 - Number(timestamp)) < 300)) return false;
  const key = Buffer.from(secret.slice('whsec_'.length), 'base64');
  const expected = createHmac('sha256', key).update(`${headers['webhook-id']}.${timestamp}.${body}`).digest();
  return String(headers['webhook-signature']).split(' ').some((signature) => {
    const given = Buffer.from(signature.replace(/^v1,/, ''), 'base64');
    return given.length === expected.length && timingSafeEqual(given, expected);
  });
}
```

After **New secret**, deliveries carry both signatures for one day, so none is refused while you enter the new one.

### What a receiver must do

- **Answer with 2xx within 10 seconds.** Do longer work afterwards. Redirects are not followed.
- **Ignore repetitions.** Remember the `webhook-id` header. It stays the same when a delivery is repeated or sent
  again by hand. A repetition can also come after a success, for example when the answer was lost.
- **Do not rely on the order.** A delivery that failed is repeated later than newer ones. Compare `timestamp`, or
  read the current case with a service account.

### Repetitions and history

- Failed deliveries are repeated after 30 seconds, then less and less often, up to every 6 hours. After 3 days
  they are given up.
- **History** shows every delivery of the last 30 days: state, attempts, the answer's status and the content sent.
  The answer's content is not stored.
- **Send again** repeats one delivery, **Send all failed again** all that were given up.
- While a webhook is switched off, nothing is recorded and nothing is sent. Removing it deletes its history.
- An organization can have 10 webhooks. A slow one does not hold up the others.

### Addresses that are not allowed

Webhooks reach public addresses only. The server checks the address it really connects to, so a name that leads into
the internal network is refused as well. Only if you trust every organization on the installation with your internal
network, set `Integrations:AllowPrivateNetworks`. It also allows plain `http`.

Webhooks do not use a proxy: the server must be able to reach the receivers directly.

## API for managing them

For owners and administrators, under `/api/v1/organizations/{id}`:

| Endpoint | What it does |
| --- | --- |
| `GET`, `POST /service-accounts` | List them; create one: `name`, `readMessages`, `expiresInDays`. The answer has the `key` |
| `POST /service-accounts/{id}/key`, `DELETE /service-accounts/{id}` | New key; remove |
| `GET`, `POST /webhooks` | List them; create one: `name`, `url`, `events`. The answer has the `secret` |
| `PUT`, `DELETE /webhooks/{id}` | Change or switch off (`active`); remove |
| `POST /webhooks/{id}/secret`, `POST /webhooks/{id}/test` | New secret; send a test |
| `GET /webhooks/{id}/deliveries?state=failed&skip=0&take=20` | The history |
| `POST /webhooks/{id}/deliveries/{deliveryId}/replay`, `POST /webhooks/{id}/replay` | Send one again; all failed ones again |

## Upgrading

- The migration `Integrations` adds the empty tables `service_accounts`, `webhooks`, `webhook_deliveries` and
  `support_events`.
- New settings, all optional: [`Integrations:*`](../development/configuration.md).
- **Backups:** webhook secrets need the Data Protection keys, like other stored secrets. After restoring an older
  backup, deliveries that were waiting then are sent again, with the same `webhook-id`.

## Pilot with a customer (open)

1. Connect one real system: webhook, signature check and service account.
2. Stop the receiver for an hour, start it, and see the missed events arrive without duplicates.
3. Change the secret and the key while it is running.
4. Ask which events and fields were missing before anything is added.
