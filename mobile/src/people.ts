import type { ContactRequestResponse, ContactResponse, OrganizationMemberResponse, OrganizationResponse, UserSummary } from '@contracts';

/** Phase 130: who the person can write to, and who they can ask to become a contact. */

export interface Colleague {
  user: UserSummary;
  organization: Pick<OrganizationResponse, 'id' | 'name'>;
}

export type Relation = 'contact' | 'incoming' | 'outgoing' | 'none';

export interface Person {
  user: UserSummary;
  relation: Relation;
  /** The request between you, when there is one. */
  requestId: string | null;
  /** Set for a colleague who is not a contact: the chat opens inside this organization. */
  organization: Colleague['organization'] | null;
}

export interface PeopleLists {
  contacts: Person[];
  colleagues: Person[];
  /** Found on the server, neither contact nor colleague: a contact request comes first. */
  others: Person[];
}

export const incomingRequests = (requests: readonly ContactRequestResponse[]) => requests.filter((r) => r.direction === 'incoming');

/** The members of every organization once each (the first organization shared with them), without yourself. */
export function colleaguesOf(
  groups: readonly { organization: Pick<OrganizationResponse, 'id' | 'name'>; members: readonly OrganizationMemberResponse[] }[],
  meId: string,
): Colleague[] {
  const seen = new Map<string, Colleague>();
  for (const { organization, members } of groups) {
    for (const { user } of members) {
      if (user.id !== meId && !user.deleted && !seen.has(user.id)) seen.set(user.id, { user, organization: { id: organization.id, name: organization.name } });
    }
  }
  return [...seen.values()];
}

/** Lower case without accents, so "jose" finds "José". */
const plain = (text: string) => text.normalize('NFD').replace(/[\u0300-\u036f]/g, '').toLowerCase();

/**
 * Everyone matching what was typed. Contacts and colleagues match by name on the phone; `found` is
 * the server's answer, which also knows exact email addresses. Nobody is listed twice.
 */
export function peopleLists(
  query: string,
  contacts: readonly ContactResponse[],
  colleagues: readonly Colleague[],
  requests: readonly ContactRequestResponse[],
  found: readonly UserSummary[],
): PeopleLists {
  const text = plain(query.trim());
  const foundIds = new Set(found.map((u) => u.id));
  const matches = (user: UserSummary) => !text || plain(user.displayName).includes(text) || foundIds.has(user.id);
  const contactIds = new Set(contacts.map((c) => c.user.id));
  const colleagueIds = new Set(colleagues.map((c) => c.user.id));
  const requestOf = new Map(requests.map((r) => [r.user.id, r]));
  const person = (user: UserSummary, organization: Person['organization'] = null): Person => {
    const request = requestOf.get(user.id);
    return { user, organization, relation: request ? request.direction : 'none', requestId: request?.id ?? null };
  };
  const byName = (a: Person, b: Person) => a.user.displayName.localeCompare(b.user.displayName);
  return {
    contacts: contacts
      .filter((c) => matches(c.user))
      .map((c): Person => ({ user: c.user, relation: 'contact', requestId: null, organization: null }))
      .sort(byName),
    colleagues: colleagues.filter((c) => !contactIds.has(c.user.id) && matches(c.user)).map((c) => person(c.user, c.organization)).sort(byName),
    others: found.filter((u) => !contactIds.has(u.id) && !colleagueIds.has(u.id)).map((u) => person(u)).sort(byName),
  };
}
