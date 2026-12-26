import type { ContactRequestResponse, UserSummary } from '@contracts';
import { ApiClient } from '../api/client';
import { knockTwice } from '../api/knockTwice';
import { colleaguesOf, incomingRequests, peopleLists } from '../people';

const user = (id: string, displayName: string, deleted = false) => ({ id, displayName, avatar: { initials: displayName[0]! }, deleted }) as UserSummary;
const contact = (u: UserSummary) => ({ user: u, sinceUtc: '2026-12-01T10:00:00Z' });
const member = (u: UserSummary) => ({ user: u, role: 'member' as const, joinedAtUtc: '2026-12-01T10:00:00Z' });
const request = (id: string, u: UserSummary, direction: 'incoming' | 'outgoing') => ({ id, user: u, direction, createdAtUtc: '2026-12-01T10:00:00Z' }) as ContactRequestResponse;

const jose = user('u1', 'José Pérez');
const ben = user('u2', 'Ben');
const carl = user('u3', 'Carl');
const eve = user('u4', 'Eve');
const acme = { id: 'o1', name: 'Acme' };
const beta = { id: 'o2', name: 'Beta' };

describe('colleaguesOf', () => {
  it('lists each member once, without yourself and deleted accounts', () => {
    const list = colleaguesOf(
      [
        { organization: acme, members: [member(user('me', 'Me')), member(ben), member(user('x', 'Gone', true))] },
        { organization: beta, members: [member(ben), member(carl)] },
      ],
      'me',
    );
    expect(list).toEqual([
      { user: ben, organization: acme },
      { user: carl, organization: beta },
    ]);
  });
});

describe('peopleLists', () => {
  const contacts = [contact(jose), contact(ben)];
  const colleagues = colleaguesOf([{ organization: acme, members: [member(ben), member(carl)] }], 'me');

  it('shows contacts and colleagues by name, nobody twice', () => {
    const lists = peopleLists('', contacts, colleagues, [], []);
    expect(lists.contacts.map((p) => [p.user.displayName, p.relation, p.organization])).toEqual([
      ['Ben', 'contact', null],
      ['José Pérez', 'contact', null],
    ]);
    expect(lists.colleagues.map((p) => [p.user.displayName, p.relation, p.organization?.id])).toEqual([['Carl', 'none', 'o1']]);
    expect(lists.others).toEqual([]);
  });

  it('matches names without accents or capitals', () => {
    expect(peopleLists(' jose ', contacts, colleagues, [], []).contacts.map((p) => p.user.id)).toEqual(['u1']);
    expect(peopleLists('CAR', contacts, colleagues, [], []).colleagues.map((p) => p.user.id)).toEqual(['u3']);
  });

  it('puts someone found by email where they belong', () => {
    expect(peopleLists('b@example.org', contacts, colleagues, [], [ben])).toMatchObject({ contacts: [{ user: ben }], colleagues: [], others: [] });
    expect(peopleLists('c@example.org', contacts, colleagues, [], [carl])).toMatchObject({ contacts: [], colleagues: [{ user: carl }], others: [] });
    expect(peopleLists('e@example.org', contacts, colleagues, [], [eve])).toMatchObject({ contacts: [], colleagues: [], others: [{ user: eve, relation: 'none' }] });
  });

  it('knows the request between you', () => {
    const requests = [request('r1', eve, 'outgoing'), request('r2', carl, 'incoming')];
    expect(peopleLists('e@example.org', [], [], requests, [eve]).others).toMatchObject([{ relation: 'outgoing', requestId: 'r1' }]);
    expect(peopleLists('', contacts, colleagues, requests, []).colleagues).toMatchObject([{ relation: 'incoming', requestId: 'r2' }]);
    expect(incomingRequests(requests).map((r) => r.id)).toEqual(['r2']);
  });
});

describe('calls', () => {
  it('searches with the text encoded and opens a colleague chat inside the organization', async () => {
    const get = jest.fn(async () => undefined);
    const send = jest.fn(async () => ({ id: 'c1', title: 'Carl' }));
    const api = { get, send } as unknown as ApiClient;
    expect(await knockTwice.findPeople(api, 'a+b@example.org')).toEqual([]);
    expect(get).toHaveBeenCalledWith('/api/v1/users/search?q=a%2Bb%40example.org');
    await knockTwice.openDirect(api, 'u3', 'o1');
    expect(send).toHaveBeenCalledWith('POST', '/api/v1/conversations/direct', { userId: 'u3', organizationId: 'o1' });
  });
});
