# Phase 58: Priorities, tags and saved replies

Sixth Release 2 phase (customer support desk). Agents can mark how urgent a case is, label cases with
tags, and answer common questions with the team's saved replies.

## Delivered

- **Priority per case.** Low, Normal (new cases), High or Urgent, chosen next to the status and the
  assignee in the conversation. High and Urgent cases are marked in the inbox. The inbox can sort
  **Most urgent first** (then longest waiting) and filter by priority. Automatic routing (Phase 55)
  now hands out more urgent waiting cases first, then the longest waiting.
- **Tags per case.** Up to 10 per case, up to 32 characters each, kept in lower case without
  duplicates (`#` is not allowed, so `#1042` stays a case reference). Tags already used in the
  organization are suggested while typing. The first three show on inbox rows; inbox search also
  matches tags, and the inbox can filter by one tag.
- **Saved replies.** The organization's support team keeps a shared list of replies (up to 200,
  title up to 80 characters, text up to 4000). In the reply box, **Saved replies** lists them with
  a search; picking one inserts it where the cursor is, with `{{customer}}` (the customer's first
  name), `{{agent}}` (your name) and `{{case}}` (`#1042`) filled in. Nothing is sent until the agent
  sends the message. New, Edit and Delete are in the same panel.
- **Who may do what.** Priority and tags: whoever may change the case's subject (support agents,
  administrators and owners, responders taking part, or the `support.cases.manage` permission).
  Saved replies: everyone in the support area reads and inserts them; people who manage all
  support cases (support agents, administrators and owners, or `support.cases.manage`) add, change
  and delete them. Customers never see priorities, tags or which saved reply was used.
- **API:**
  - `PUT /api/v1/support/conversations/{id}/priority { priority }` (`low`, `normal`, `high`,
    `urgent`; `support_priority_invalid`);
  - `PUT /api/v1/support/conversations/{id}/tags { tags }` (`support_tag_invalid`,
    `support_tags_too_many`);
  - `priority` and `tags` on support conversations;
  - inbox: `priority`, `tag` and `sort=priority`; `q` also matches tags;
  - `GET /api/v1/organizations/{orgId}/support/tags`: tags in use with the number of cases;
  - `GET`/`POST /api/v1/organizations/{orgId}/support/saved-replies` and `PUT`/`DELETE …/{replyId}`
    (`saved_reply_title_required`, `saved_reply_title_too_long`, `saved_reply_body_required`,
    `saved_reply_body_invalid`, `saved_replies_too_many`, `saved_reply_not_found`).
- **Database.** Migration `AddSupportPrioritiesTagsAndSavedReplies` for SQLite and PostgreSQL:
  `conversations.support_priority` (existing cases: Normal), `conversations.support_tags` and the
  table `saved_replies` (removed with its organization).

## Not in this phase

- Saved replies per person or per team, and folders: one shared list per organization for now.
- Rules that set priority or tags automatically, and priority-based targets (Phase 59 adds
  first-response targets).

## Validation

- New integration test `Support_cases_take_priorities_and_tags_and_the_team_keeps_saved_replies`
  (SQLite and PostgreSQL 18):
  - priority set and refused when invalid;
  - tags normalized, refused when invalid or too many, listed with their use;
  - the inbox filters by tag and priority, searches tags and sorts the most urgent first;
  - a member outside support cannot change priority or tags, nor add or delete saved replies;
  - saved replies added, validated, changed, listed and deleted.
- New unit tests: priority rules, tag normalization and limits, saved reply validation.
- New web tests: placeholders filled in, priority select and marker, tag editor with suggestions,
  saved replies listed, searched, inserted, added and deleted.
- Routing more urgent cases first is a change to the queue order only; no automated test covers that
  order yet.
