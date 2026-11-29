# Phase 53: Safe claiming and handoffs

First Release 2 phase (customer support desk). It closes the "simultaneous pickup by two agents"
gap of the pilot gate and adds transfers with a handoff note.

## Delivered

- **Claiming never takes over.** `POST /api/v1/support/conversations/{id}/claim` now only takes a
  conversation nobody else has. When someone else already has it, it answers
  `409 support_case_already_claimed`; claiming your own conversation again changes nothing. The
  check runs on the current row inside the save that is retried on a concurrency conflict (every
  assignment adds a conversation event, which advances the conversation's concurrency token), so
  when two agents claim at the same moment exactly one wins and the other is told.
- **Guarded assignment.** `PUT /api/v1/support/conversations/{id}/assignee` accepts
  `expectedAssigneeId` or `expectUnassigned: true`: the change only applies when that is still the
  assignee, otherwise `409 support_case_assignment_changed`. The support page always sends the
  assignee it shows, so a change decided on an outdated view never overwrites someone else's.
- **Transfers with a handoff note.** The same request accepts an optional `note` (up to 4,000
  characters, checked before anything changes). It is saved as an internal note in the same save
  as the new assignment, so it appears in the case timeline right after the "assigned" event and is
  never shown to the customer.
- **Who may transfer.** Support staff (`support.cases.manage`, or the legacy support-agent and
  administrator roles) assign anyone eligible, as before. A responder who is not staff may take a
  conversation themselves, as before, and may now also hand over a conversation they currently own
  to an eligible agent. Handing over someone else's conversation stays forbidden.
- **Support page.** "Take conversation" is offered only for unassigned conversations. Choosing
  another person in the assignee list opens a transfer dialog with an optional handoff note.
  After a conflict the page shows the reason and reloads, so the current owner is visible.
- Error titles for the new codes in English and Spanish (API and web app).

## Validation

- New integration test `Support_claims_never_take_over_and_transfers_carry_a_private_handoff_note`
  (SQLite and PostgreSQL): two agents claim the same new case concurrently (`Task.WhenAll`) and exactly one gets
  it while the other receives `support_case_already_claimed`; repeat claims; stale
  `expectUnassigned` refused; an over-long note fails without changing the assignee; staff hand the
  case to a responder, who transfers it on with a note; the responder can no longer hand it to
  others; the note is in the staff notes and absent from the visitor's conversation; three
  "assigned" events in the history. All support tests pass on SQLite and on PostgreSQL 18 (a
  disposable Docker server); the simultaneous-claim test passed five consecutive runs on both.
- New web test: a lost claim shows the message and reloads the inbox with the current owner; a
  transfer sends `expectedAssigneeId` and the note. Web suite 136/136, type check
  (`tsconfig.app.json`) clean, build and bundle budget pass (175.4 kB initial). Unit tests 298/298.

