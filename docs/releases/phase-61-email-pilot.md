# Phase 61: Email pilot (inbound email and threaded replies)

Ninth and last planned Release 2 phase (customer support desk). Customers can write to a support
email address and get the team's answers by email, in the same case as the chat. This is a pilot:
it is off by default, and the live check with an inbound email provider is deferred until an account
is available (like the Azure Blob check).

## Delivered

- **Support email address per widget.** Owners and administrators set an address such as
  `support@shop.example` in the widget settings. Each address belongs to one widget
  (`widget_inbound_email_taken`).
- **Inbound email becomes a case.** The email provider forwards each email for that address to
  `POST /api/v1/support/email/inbound`. The webhook takes the raw email (RFC 5322) in any of these
  forms:
  - as the request body (`message/rfc822` or `text/plain`);
  - as the form field `email` (SendGrid Inbound Parse with "post the raw, full MIME message");
  - as the form field `body-mime` (Mailgun routes that forward the MIME message);
  - as JSON with `RawEmail` (Postmark inbound with the raw email included).

  It authenticates with `SupportEmail:InboundSecret`, sent as the HTTP Basic password (put it in the
  webhook URL), as a Bearer token, or in an `X-ChatX-Inbound-Secret` header.

  A new email starts a case of that widget:
  - the sender becomes an email visitor, with their name and address. The address is not proof of
    identity, so email visitors have no customer portal;
  - the sender's address becomes the case's reply address;
  - the case is marked **Email** in the inbox;
  - routing (Phase 55), business hours, priorities and targets work as for chat cases.
- **Threading.** An email continues an existing case when:
  - its `In-Reply-To` or `References` name one of our replies, or
  - its subject contains the case number (`[#1042]`) and it comes from the case's reply address.

  Otherwise it is a new case. A repeated delivery of the same email (same Message-ID) is ignored.
  The quoted earlier conversation under a reply is cut off ("On … wrote:", `>` lines, signatures
  after `-- `).
- **Team replies by email.** When someone from the team replies on a case that has a reply address
  (an email case, or a chat where the visitor left an address, Phase 56), the reply is also emailed.
  This happens if the widget has a support address and the pilot is on. The email:
  - is sent through the configured provider (`Email:Provider`, SMTP or Postmark) from
    `Email:FromAddress`, named after the agent and the chat;
  - has the widget's address as Reply-To;
  - has the subject `[#1042] Re: <first subject>`;
  - carries `Message-ID`, `In-Reply-To` and `References`, so it threads in the customer's mail
    program.

  Internal notes are never emailed. Sending runs in the background, with retries, and the reply stays
  in the conversation either way.
- **Ignored mail** (answered 200 so the provider does not retry):
  - mail to addresses no widget uses;
  - mail from the support address itself;
  - auto-replies (`Auto-Submitted`, `X-Autoreply`, `Precedence: bulk`).
- **Settings** (`SupportEmail` section):
  - `Enabled` (default false);
  - `InboundSecret` (at least 32 characters when enabled);
  - `MaxInboundBytes` (10 MB);
  - `MessageIdDomain` (default: the domain of the widget's support address);
  - `PollInterval`, `MaxAttempts` and `RetryDelay` for sending replies.
- **API:**
  - `inboundEmail` on widgets (`widget_inbound_email_invalid`, `widget_inbound_email_taken`);
  - `viaEmail` on support conversations;
  - the inbound webhook above, which answers `outcome` (`created`, `appended`, `ignored`) with
    `conversationId` and `caseNumber`.
- **Database.** Migration `AddSupportEmailPilot` for SQLite and PostgreSQL:
  - `widgets.inbound_email` (unique);
  - `visitors.via_email`;
  - `conversations.started_by_email`, `email_subject` and `last_email_message_id`;
  - the table `support_email_outbox`.

## Setting up a provider (when an account is available)

1. Point the support address's mail (MX or a forwarding rule) at the provider's inbound service.
2. Create an inbound route or webhook to `https://<your installation>/api/v1/support/email/inbound`
   that posts the raw MIME message, with `inbound:<InboundSecret>@` in the URL (HTTP Basic).
3. Set `SupportEmail:Enabled=true` and the secret, and the support address on the widget.
4. Send a test email and check that a case appears with the Email marker; answer it and check the
   reply arrives threaded.

## Not in this phase

- Importing attachments from emails (the text is imported; the pilot notes nothing else).
- Checking SPF, DKIM or DMARC of inbound mail; the provider's own filtering is relied on.
- The live check with a real provider account (deferred).

## Validation

- New integration tests (SQLite and PostgreSQL 18):
  - `Emails_to_the_support_address_become_cases_and_team_replies_go_back_threaded`:
    - support address saved, refused when taken or invalid;
    - the webhook refuses a missing or wrong secret;
    - a new email starts case #1 with the sender as reply address; a repeated delivery changes nothing;
    - the team's reply is emailed with the case number, Reply-To and threading headers;
    - the customer's answer by headers and by subject joins the case, without the quoted text;
    - another sender quoting the number starts their own case;
    - auto-replies and unknown addresses are ignored;
    - form and JSON posts work, and an unreadable body is refused.
  - `Without_the_pilot_switched_on_the_inbound_address_does_not_exist`.
- New unit tests: support address rules, inbound email on a case, cutting quoted text.
- Web test: the widget settings save the support address.
- Checked by hand on a local installation:
  - an email posted to the webhook became a case marked Email in the desk;
  - the agent's reply was delivered over SMTP (Mailpit) as `[#7] Re: Damaged item`, with Reply-To and
    threading headers;
  - the customer's answer to it, quoting the reply, joined the same case without the quote.
- Not covered: a real inbound provider and mail program (no account yet).
