# Phase 76: Partner rooms

A partner room is a private channel for working with people outside the organization. See
[ADR-040](../ADR.md#adr-040-partner-rooms) for the decisions.

## Using it

- **Create:** Channels → New channel → **Partner room**. The creator is the host.
- **Invite:** on the room's page, under **Guests**, with an email address and 7, 30, 90 or 365 days
  of access. The invitation is valid for 14 days; access counts from accepting it.
- **Extend or remove:** the same list. Changing access sets a new period from today, longer or
  shorter. Removing takes effect at once.
- **Host:** any manager can make another member the host. The host is always a manager.
- **Organization administrators** see every guest, with the end date per room, on the
  organization's page, can remove them from all rooms, and can switch guests off.

Guests see the room's messages and files from when they join, and who is in it. They do not see
other channels, the member list or anything else in the organization.

## API

| Endpoint | Who |
| --- | --- |
| `POST …/workspaces/{id}/channels` with `partnerRoom: true` | People who may create channels |
| `PUT /api/v1/channels/{id}/host` | Managers |
| `GET /api/v1/channels/{id}/guests/invitations` | Managers |
| `PUT /api/v1/channels/{id}/guests/{userId}` with `accessDays` | Managers |
| `DELETE /api/v1/channels/{id}/members/{userId}` | Managers |
| `POST` and `DELETE /api/v1/organizations/{id}/guests/invitations` | The room's managers, and people who manage the organization's members |

New error codes: `partner_room_required`, `partner_room_private`, `partner_room_host`,
`access_days_invalid`. History entries: `host_changed`, and `member_left` with the text
`access_expired`.

## Upgrading

The migration `AddPartnerRooms` turns every channel with an active guest or an open guest invitation
into a partner room. **A public channel among them becomes private**: people in it stay, others in
the workspace no longer find it. Guests keep the end date they had.
