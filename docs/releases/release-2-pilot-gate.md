# Release 2 pilot gate: local run (2026-11-30)

The roadmap's Release 2 pilot gate, run on a local installation with the code of `a3b110e`. This
covers the gate's checks end to end on one machine; a pilot with real agents and visitors over time
is still to come.

## Setup

- A fresh installation (SQLite, development settings): an owner and a support agent in one
  organization, and a website chat allowed on a second local site (`http://localhost:5174`) with both
  of them answering. The email pilot was on, with a support address on the chat.
- The checks ran as a script against the HTTP API, with the browser used where a real person or page
  is needed:
  - the owner had the support desk open, so they counted as a connected agent;
  - the chat was embedded on the second site for the visitor checks.

## Gate checks

| Check | Result | What was verified |
| --- | --- | --- |
| Setup | Passed | The agent joined and became a support agent. The chat was switched on with an allowed site, responders and a support address. The install check marked the site as seen. The owner's test conversation reached the inbox marked Test. |
| After-hours intake | Passed | With business hours set, the chat said it was closed and when it opens. An offline message and reply address were accepted, and the visitor got a case reference and queue place 1. Staff saw the case with the reply address and a reply-due time. Removing the hours opened the chat again. An email to the support address became a case. |
| Visitor reconnects | Passed | The same visitor session returned the same case and history. In the embedded chat, after a page reload, case #7 came back with its history, the agent's reply arrived live, and the header showed who was answering. |
| Agent handoffs | Passed | The owner transferred a case to the agent with a note. The agent saw the internal note and the customer did not. A stale transfer was refused (`support_case_assignment_changed`) instead of overwriting. |
| Capacity limits | Passed | With capacity 1, the first case went to the available, connected owner and the second waited at queue place 1. When the owner resolved the first case, the waiting one was assigned to them. |
| Simultaneous pickup by two agents | Passed | Both agents claimed the same new case at the same moment. Exactly one got it; the other was told `support_case_already_claimed`, and the case belonged to the winner. |

## Tracked numbers

The supervisor view for the day, with the owner's test conversation left out:

| Measure | Value |
| --- | --- |
| Cases | 5 |
| Answered (first response) | 2, median 7 seconds, both within target |
| Abandoned | 2 (resolved without a reply: the after-hours case and the email case) |
| Handoffs | 1 |
| Waiting now | 0 |

## Automated tests (same commit)

- .NET unit tests: 321 passed.
- Web type-check passed, and the web tests: 156 passed.
- Integration tests on SQLite and PostgreSQL 18: 233 passed, 4 skipped (Redis tests).
  - 3 PostgreSQL tests failed with database read timeouts while Docker restarted the database
    container during the run.
  - All three passed when run again on their own: change feed, attachments, thread replies.
- CI run #57 for this commit passed; code scanning has no open alerts.

## Not covered by this run

- Real people over days: first-response times, abandonment and handoffs under a real workload.
- The email pilot with a real inbound provider (no account yet); outbound mail was checked with a
  local SMTP server in Phase 61.
- Several installations behind a load balancer for the support desk (multi-node SignalR was checked
  in Phase 52).
