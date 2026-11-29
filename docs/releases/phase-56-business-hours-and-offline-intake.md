# Phase 56: Business hours, offline intake, case references, waiting in the widget

Fourth Release 2 phase (customer support desk). Visitors now know whether someone is there, where
they are in line, and how to refer to their case; outside business hours they leave a message and an
email address instead of waiting for a live answer.

## Delivered

- **Readable case references.** Every website conversation gets a number, counted per organization
  from 1 and shown as `#1042`:
  - in the visitor's widget ("Your case: #1042");
  - in the support inbox and in the conversation header;
  - in inbox search: `#1042` finds that case; `1042` also matches names that contain it.

  Numbers are given out with one atomic database update per organization when the conversation is
  first saved, so two conversations never share a number (a failed save can leave a gap). Existing
  conversations are numbered by the migration in the order they were created.
- **Business hours per widget.** Owners and administrators choose a time zone (IANA, for example
  `Europe/Madrid`) and opening hours per weekday on the widget settings (one interval per day; days
  without hours are closed; `24:00` closes at midnight). Without business hours the team answers at
  any time, as before. An opening that falls in a daylight-saving gap moves to the first valid time.
- **Offline intake.** Outside business hours the widget says the team is away and when it is back
  ("we answer from Monday 09:00", in the visitor's time and language). Anonymous visitors must leave
  an email address with their message; while waiting for an agent they may leave one too. Support
  staff see it on the case as "Reply by email: …", marked as given by the visitor (it is not
  verified). Sending replies by email belongs to the email pilot (Phase 61); until then agents answer
  from their own mail program with the link. The conversation is queued and routed like any other
  (Phase 55) when agents become available.
- **Waiting for an agent.** While a conversation is open and unassigned the widget shows "Waiting for
  an agent. You are number 2 in line." (the place among the organization's waiting conversations,
  oldest first). When someone is assigned, by routing or by a person, the widget changes to "Ben is
  answering you" straight away: the visitor's connection now listens to conversation updates.
- **API:**
  - widget `businessHours` (`enabled`, `timeZone`, `days` with `day`, `opens`, `closes`) in widget
    responses and updates;
  - `open` and `opensAtUtc` in the public widget configuration;
  - `case` (`caseNumber`, `status`, `assignedTo`, `queuePosition`, `replyEmail`) in the visitor
    conversation;
  - `PUT /api/v1/widget/visitor/reply-address { email }`;
  - `caseNumber` and `replyEmail` on support conversations;
  - new error codes `widget_business_hours_invalid`, `widget_business_hours_empty`,
    `widget_time_zone_invalid` and `reply_email_invalid`.
- **Database.** Migration `AddCaseNumbersAndBusinessHours` for SQLite and PostgreSQL:
  - `conversations.case_number`, unique per organization;
  - `conversations.reply_email`;
  - `organizations.support_case_counter`;
  - `widgets.time_zone` (existing widgets: `UTC`) and `widgets.business_hours`.

  The migration numbers existing website conversations and sets each organization's counter.

## Not in this phase

- Email replies to the reply address, and verifying it (Phase 61, email pilot).
- More than one interval per day, holidays and per-team schedules.

## Validation

- New integration test `Widgets_keep_business_hours_and_visitors_see_their_case_reference_queue_place_and_agent`
  (SQLite and PostgreSQL 18):
  - hours saved and returned;
  - the widget closed with the next opening, and open again without hours;
  - invalid hours, days and time zones refused;
  - case numbers 1 and 2 with queue places 1 and 2;
  - the reply address validated, saved and shown to staff, and refused before a conversation exists;
  - search by `#2`;
  - after a claim the visitor sees who answers and the next case moves up.
- New unit tests: hours in a time zone, the next opening (including over a weekend and a
  daylight-saving gap), parsing and invalid input, widgets without hours, case numbers given once,
  reply address validation.
- New web tests:
  - the widget refuses an offline message without an email, then sends the message and the address
    and shows the case reference;
  - the widget shows the queue place and switches to the assigned agent on a realtime update;
  - the hours editor;
  - the case number and reply link on the desk.
