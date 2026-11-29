# Phase 55: Automatic routing

Third Release 2 phase (customer support desk). New website conversations now go to an agent on
their own; when nobody can take them they wait in the queue and are assigned as soon as someone can.

## Delivered

- **Who receives a conversation.** An open, unassigned website conversation goes to a support agent
  of its organization who is:
  - **available** (Phase 54; away and offline agents keep their conversations but receive no new
    ones);
  - **connected** right now (an open app connection on any node, including the short grace period
    after a reconnect);
  - **below capacity** (fewer open conversations than their capacity; pending ones do not count).

  Among those, the agent with the fewest open conversations gets it, then the one who has waited
  longest since their last routed conversation. The agent joins the conversation with its whole
  history, like when a person assigns it. The history shows "The conversation was assigned
  automatically to …" (English and Spanish).
- **Queue.** When nobody qualifies, the conversation stays unassigned and waits, the longest-waiting
  first. It is assigned as soon as:
  - a conversation is resolved, set to pending or unassigned (capacity is freed);
  - an agent becomes available or a manager raises a capacity (routed straight away);
  - an available agent connects (the periodic sweep, every 15 seconds by default).

  Agents can still claim a waiting conversation themselves, and people who manage support can still
  assign or transfer any conversation; capacity limits automatic routing only.
- **On the existing routing transport.** Every change to a website conversation already writes a
  routing event to the database outbox in the same transaction (Phase 28), delivered by the
  `Database` or `Redis` queue provider. Processing an event now also routes the organization's
  queue. A new background job sweeps every organization with waiting conversations at
  `SupportQueue:RoutingSweepInterval` (1 second to 10 minutes, default 15 seconds).
- **Safe on several nodes.** Routing only assigns a conversation that is still open and unassigned
  when its change is saved, so a conversation is never given to two agents and never taken from
  someone who claimed it. Each agent's membership row has a "last routed" marker that is also a
  concurrency token: when two nodes give the same agent a conversation at the same moment, one save
  fails and is retried with the new load, so an agent is not filled past capacity.
- **Support page.** The agents panel explains who receives new conversations.
- **Database.** One column on `organization_members`: `support_last_routed_ticks` (existing
  members: 0). SQLite and PostgreSQL migrations `AddSupportRoutedTicks`.

## Not in this phase

- Visitors do not yet see that they are waiting for an agent, and there are no business hours or
  offline intake: Phase 56.
- Routing does not look at skills, languages or priorities (priorities are Phase 58).

## Validation

- New integration test `New_support_conversations_are_routed_to_available_connected_agents_within_capacity`
  (SQLite and PostgreSQL 18), with real hub connections:
  - nobody available: the conversation waits;
  - available but not connected: it still waits;
  - the agent connects: the sweep assigns it, recorded as automatic;
  - a second agent becomes available and takes the next one;
  - both at capacity: the next one waits across sweeps;
  - resolving a conversation hands the freed place to the waiting one;
  - an away agent receives nothing new but keeps their pending conversation;
  - raising a capacity routes at once.
- Business integration tests 20/20 on SQLite and PostgreSQL 18.
- New unit test for the routing rules on a member; unit tests 300/300.
- New web test for the automatic-assignment history line (English and Spanish). Web suite 139/139,
  type check (`tsconfig.app.json`) clean, build and bundle budget pass (175.8 kB initial).
