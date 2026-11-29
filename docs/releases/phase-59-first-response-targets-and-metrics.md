# Phase 59: First-response targets, metrics and the supervisor view

Seventh Release 2 phase (customer support desk). Each case now shows when the team's first reply is
due, and supervisors see the queue, first-reply times, abandonment and handoffs. With this phase the
Release 2 pilot gate checks can run.

## Delivered

- **First reply.** A case records when someone from the team (anyone but the visitor) first sends a
  message in it. Existing cases are filled in by the migration from their history.
- **First-reply targets per priority.** Defaults: Urgent 15 minutes, High 1 hour, Normal 4 hours,
  Low 1 day. Owners and administrators change them (1 minute to 7 days) in the support overview.
  Targets count wall-clock time; business hours (Phase 56) are not taken into account yet.
- **Due times in the desk.** Until the team answers, an open or pending case shows "Reply due in
  12 min" in the inbox and the conversation, and "Reply overdue by 5 min" in red once the target has
  passed. Test conversations (Phase 57) get no due time.
- **Supervisor view.** A **Queue** panel next to the agents panel on the support page, for people who
  see the whole inbox:
  - right now: cases waiting for an agent, the longest wait, cases past their first-reply target, and
    waiting cases per priority;
  - for cases started in the last day, 7, 30 or 90 days: number of cases, median first reply, the
    share answered within target, abandoned cases and handoffs;
  - the targets, with Change for owners and administrators.

  Agent load (open cases against capacity, availability, connection) stays in the agents panel
  (Phase 54).
- **Definitions.** Test conversations are left out.
  - *Abandoned*: the team never replied, and the case was resolved or has had no activity for 30
    minutes. This is an approximation; the widget does not report when a visitor closes the page.
  - *Handoff*: a case assigned to one person is assigned to another (transfers in the period).
- **API:**
  - `firstResponseAtUtc` and `firstResponseDueAtUtc` on support conversations;
  - `GET /api/v1/organizations/{orgId}/support/metrics?days=7` (1-90): `cases`, `responded`,
    `medianFirstResponseSeconds`, `withinTarget`, `abandoned`, `handoffs`, `queue` (`waiting`,
    `oldestWaitingSinceUtc`, `overdue`, `byPriority`) and `targets`. It is for people who see the
    whole inbox; others get 403;
  - `GET`/`PUT /api/v1/organizations/{orgId}/support/targets { low, normal, high, urgent }` in minutes
    (`support_target_invalid`). Everyone in support may read them; owners and administrators change
    them.
- **Database.** Migration `AddSupportFirstResponseAndTargets` for SQLite and PostgreSQL:
  - `conversations.first_response_at_utc`, filled for existing website conversations;
  - four `organizations.support_target_*_minutes` columns with the defaults.

## Not in this phase

- Targets that pause outside business hours, and alerts when a case becomes overdue.
- Charts over time and exports; the view shows totals for the chosen period.

## Pilot gate

The Release 2 pilot gate in the roadmap can now be checked: setup (Phase 57), after-hours intake
(56), visitor reconnects, agent handoffs (53), capacity limits (54), simultaneous pickup (53). Those
checks track first-response time, queue abandonment and successful handoffs with this view.

## Validation

- New integration test `Supervisors_see_first_replies_abandonment_handoffs_and_the_queue_against_targets`
  (SQLite and PostgreSQL 18):
  - due times follow the priority's target;
  - the first reply is recorded;
  - a handoff, an abandoned case, the waiting queue per priority and a test conversation left out;
  - who may read the numbers and change the targets, and invalid targets refused.
- New unit tests: target defaults and limits, the first reply recorded once and only for website cases.
- New web tests: durations and due markers, the overview's numbers, period choice and target
  change, nothing shown without access.
- Not covered: an automated test for a case becoming overdue (the integration test cannot wait for a
  target to pass).
