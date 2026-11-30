# Phase 60: Customer portal in the widget

Eighth Release 2 phase (customer support desk). Customers who are signed in to the host website can
see their earlier conversations in the chat widget, read them and continue one, or start a new
conversation instead of adding to an old one.

## Delivered

- **Your conversations.** For visitors the host website identified (identity token, Phase 10) the
  widget header has a **Your conversations** button. It lists their cases with the case number,
  status (Open, Waiting for you, Resolved), the date of the last activity and their first message;
  the case the chat shows is marked Current.
- **Earlier cases.** Opening one shows its public history: the visitor's messages and the team's
  replies. Internal notes are stored apart from conversations and never reach the visitor.
- **Continue.** **Continue this conversation** makes the case current again; if it was resolved, the
  visitor's next message reopens it (as before) and routing handles it like any reopened case. Cases
  resolved longer ago than `Widgets:CaseResumeWindow` (default 30 days, 0 to 365 days) are read-only.
- **Start a new conversation.** The next message creates a new case with its own number; earlier
  cases stay in the list. Until now a visitor always continued the same conversation.
- **Anonymous visitors** keep one conversation per browser as before and have no portal: an
  anonymous session alone does not prove who someone is.
- **How the current case is kept.** Each visitor has a current conversation, which the chat, its
  realtime connection, messages, files and the reply address use. The migration points existing
  visitors at their latest conversation, so nothing changes for them. A case removed by retention or
  by clearing demo data is no longer current.
- **API** (visitor bearer token, signed-in visitors only, otherwise 403
  `widget_portal_identified_only`):
  - `GET /api/v1/widget/visitor/cases`: `conversationId`, `caseNumber`, `status`, `title`,
    `createdAtUtc`, `lastActivityAtUtc`, `current`, `canResume`;
  - `GET /api/v1/widget/visitor/cases/{id}/history?before=…`;
  - `POST /api/v1/widget/visitor/cases/{id}/resume` (`widget_case_not_resumable`);
  - `POST /api/v1/widget/visitor/cases/new`.
- **Database.** Migration `AddVisitorCurrentConversation` for SQLite and PostgreSQL:
  `visitors.current_conversation_id`, filled with each visitor's latest website conversation.

## Not in this phase

- Email verification of visitors who are not signed in to the host website (a portal by email link).
- Showing the case subject, tags or priority to visitors: they are internal.

## Validation

- New integration tests (SQLite and PostgreSQL 18):
  - `Signed_in_visitors_see_their_cases_read_earlier_ones_and_resume_or_start_new_ones`: the list
    and current case; a new case after the first was resolved; the earlier case's history without
    the internal note; resuming and reopening the earlier case; another visitor cannot read or
    resume it; anonymous visitors are refused.
  - `Cases_resolved_before_the_resume_window_are_read_only` (SQLite).
- New web tests: a signed-in visitor lists cases, reads an earlier one and continues it; anonymous
  visitors see no portal.
