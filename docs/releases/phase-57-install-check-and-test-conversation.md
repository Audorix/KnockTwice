# Phase 57: Install check per allowed site and an owner test conversation

Fifth Release 2 phase (customer support desk). Owners can now see whether the embed code works on
each of their websites, and try the chat themselves from the widget settings, following the
conversation into the support inbox.

## Delivered

- **Install check per allowed site.** The widget settings list every allowed website with
  "Chat loaded 3 minutes ago" or "Not seen yet", a link to open the site, and **Check again**.
  - When the embedded chat loads, it sends the embedding page's origin with the public widget
    configuration (`GET /api/v1/widget/{id}/config?origin=…`). Only origins on the widget's list are
    recorded; anything else is ignored, so the list cannot grow past the widget's
    allowed sites (at most 20).
  - The time is refreshed at most every 5 minutes per site, and each server skips the database for
    sites it recorded within that time, so page views do not cause a write each.
  - The origin is reported by the visitor's browser, so the check is a diagnosis ("the snippet works
    there"), not a proof. Sites removed from the list drop out of the check.
  - While the widget is off, the chat loads nowhere and the settings say so.
- **Owner test conversation.** **Start a test conversation** in the widget settings opens the real
  embedded chat inside the page, as a new anonymous *Test visitor*:
  - the conversation goes through routing (Phase 55) and the support inbox like any other, with its
    case number, and is marked **Test** in the inbox and the conversation header;
  - a link leads to the case in the support inbox as soon as the first message is sent (opening the
    desk's Waiting list while nobody has it: `/support?…&queue=waiting`);
  - it works when the widget only accepts signed-in customers, but the widget must be on (switching
    it on needs an allowed site and a responder);
  - the test session is handed to the frame by message (never in the address or browser storage)
    and ends with **End the test**, **Start over** or leaving the page.
- **Framing.** An enabled widget's embed page may now also be framed by the installation's own
  pages (`frame-ancestors 'self' https://…`), for the test. Disabled and unknown widgets still allow
  no one; the visitor session check of the allowed sites is unchanged.
- **API:**
  - `POST /api/v1/organizations/{orgId}/widgets/{widgetId}/test-session { language }` (owners and
    administrators): a test visitor session (`widget_test_needs_enabled` while the widget is off);
  - `installations` (`origin`, `firstSeenAtUtc`, `lastSeenAtUtc`) on widgets, for allowed sites only;
  - `origin` query parameter on the public widget configuration;
  - `isTest` on support conversations.
- **Database.** Migration `AddWidgetInstallationsAndTestConversations` for SQLite and PostgreSQL:
  table `widget_installations` (one row per widget and site, removed with the widget),
  `visitors.is_test` and `conversations.is_test`.

## Not in this phase

- Excluding test conversations from metrics: metrics arrive in Phase 59, which should leave them out (`isTest`).
- Reporting websites that load the snippet without being allowed: the browser blocks the frame
  there before the chat can report anything.

## Validation

- New integration test `Widgets_report_the_sites_they_load_on_and_owners_follow_a_test_conversation_to_the_inbox`
  (SQLite and PostgreSQL 18):
  - a test is refused while the widget is off, and for members who do not manage it;
  - the frame policy includes `'self'`;
  - a page view on an allowed site is recorded (normalized), other sites and page views without an
    origin are not, and a repeat within minutes does not change the time;
  - the test visitor's case reaches the inbox marked as a test, a real visitor's case is not;
  - tests work for widgets that need signed-in customers; an ended test session is refused;
  - a site removed from the list drops out of the check.
- New unit tests: matching a page's origin to an allowed one, installations keep normalized origins
  and refresh at most every few minutes, test visitors and test conversations.
- New web tests:
  - the install check shows seen and not-seen sites and refreshes;
  - the test panel frames the embedded chat in test mode and ends the test;
  - testing is not offered while the widget is off;
  - the embedded chat in test mode uses the handed-over session, never stores it, reports the
    conversation to the settings and shows the test note; outside test mode the command is ignored;
  - the inbox marks test conversations.
