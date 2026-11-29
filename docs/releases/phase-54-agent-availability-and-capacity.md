# Phase 54: Agent availability and capacity

Second Release 2 phase (customer support desk). Automatic routing (Phase 55) needs to know who
takes new conversations and how many each person can handle; this phase records both and shows the
current load.

## Delivered

- **Availability per organization.** Each support agent sets themselves `available`, `away` or
  `offline` for new conversations in an organization. It starts as `offline`, so nobody receives
  conversations without opting in, and returns to `offline` when the person stops being a support
  agent or leaves the organization.
- **Capacity.** The most open conversations an agent handles at once (1-50, default 5), set by
  people who manage support in the organization (`support.cases.manage`, or the legacy
  administrator and support-agent roles until that permission is configured).
- **Load.** Counted from the organization's website conversations assigned to the agent: `open`
  ones count towards capacity, `pending` ones (waiting for the customer) are shown apart.
- **API** (support staff only; others get 403, non-members 404 `organization_not_found`):
  - `GET /api/v1/organizations/{orgId}/support/agents` lists agents with availability, whether
    they are connected right now (`online`), capacity, `openCases` and `pendingCases`, plus
    `canManage` for the caller.
  - `PUT /api/v1/organizations/{orgId}/support/me/availability { availability }` sets your own
    availability (`support_availability_invalid` for other values).
  - `PUT /api/v1/organizations/{orgId}/support/agents/{userId} { capacity }` sets an agent's
    capacity (`support_capacity_invalid` outside 1-50, `support_agent_not_found` for someone who is
    not a support agent).
- **Support page.** Next to the organization picker (mobile and desktop layouts): your status for
  new conversations, and an agents panel ("Agents: 2 of 3 available") listing each agent with
  availability, "not connected" when they are available or away but have no open connection, and
  "3 of 5 open · 1 pending" (highlighted at capacity). People who manage support change capacity
  there. Refreshed every 30 seconds and after each change. English and Spanish.
- **Database.** Two columns on `organization_members`: `support_availability` (existing members:
  `Offline`) and `support_capacity` (existing members: 5). SQLite and PostgreSQL migrations
  `AddSupportAgentAvailability`.

## Fixed: deadlocks between concurrent writers on PostgreSQL

Running the Phase 53 simultaneous-claim test under heavier parallel load occasionally returned 500
to the losing agent. The server log showed PostgreSQL `40P01 deadlock detected`: both claims insert
a conversation event and update the conversation row, in different orders. EF Core reports a
deadlock victim as a "transient failure" (`InvalidOperationException` wrapping the
`DbUpdateException`), which the shared save helper did not treat as a lost write. It now does: the
victim's transaction was rolled back entirely, so the change is discarded and retried like any other
lost race, and a claim that lost answers `409 support_case_already_claimed`. This applies to every
use case saving through that helper, not only support.

## Validation

- New integration test `Support_agents_set_their_availability_managers_set_capacity_and_load_is_counted`
  (SQLite and PostgreSQL): agents and the owner start offline with capacity 5 and no load; members
  outside support get 403 and outsiders 404; availability changes and invalid values; capacity
  bounds, managers only, agents only; load with one open and one pending conversation; removing the
  agent role resets availability to offline.
- The Phase 53 claim test now also fires 16 simultaneous claims on 8 new cases (two agents each)
  and checks that every case ends with exactly one winner and one `409`. On PostgreSQL a deadlock
  occurred in one of these runs and was answered with 409, not 500; 5 further consecutive runs
  passed on both databases.
- Business, organization and persistence integration tests: 43/43 on SQLite and PostgreSQL 18.
- New unit test for the availability and capacity rules; unit tests 299/299.
- New web tests (`SupportAgents.test.tsx`): your status, the load lines and the at-capacity
  highlight, capacity saving for managers, and nothing shown to non-staff. Web suite 138/138, type
  check (`tsconfig.app.json`) clean, build and bundle budget pass (175.7 kB initial).
