import type { ConversationEntryResponse } from '@contracts';
import { inMainTimeline, newClientMessageId, receiveEntry, upsertEntry } from '../timeline';

const entry = (id: string, sequence: number, extra: Partial<ConversationEntryResponse> = {}): ConversationEntryResponse => ({
  id,
  sequence,
  kind: 'message',
  actor: null,
  subject: null,
  text: null,
  createdAtUtc: '2026-12-09T10:00:00Z',
  body: id,
  version: 1,
  ...extra,
});

describe('timeline', () => {
  it('keeps sequence order and the highest version', () => {
    let list = [entry('a', 1), entry('c', 3)];
    list = upsertEntry(list, entry('b', 2));
    expect(list.map((e) => e.id)).toEqual(['a', 'b', 'c']);
    list = upsertEntry(list, entry('b', 2, { version: 3, body: 'edited' }));
    list = upsertEntry(list, entry('b', 2, { version: 2, body: 'late' }));
    expect(list[1]!.body).toBe('edited');
  });

  it('leaves thread replies in their thread unless shown in the conversation', () => {
    expect(inMainTimeline(entry('a', 1))).toBe(true);
    expect(inMainTimeline(entry('r', 2, { threadRootId: 'a' }))).toBe(false);
    expect(inMainTimeline(entry('r', 2, { threadRootId: 'a', shownInConversation: true }))).toBe(true);
  });

  it('makes version 4 client message ids', () => {
    expect(newClientMessageId()).toMatch(/^[0-9a-f]{8}-[0-9a-f]{4}-4[0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$/);
    expect(newClientMessageId()).not.toBe(newClientMessageId());
  });
});

describe('receiveEntry', () => {
  it('counts a new thread reply on its first message once', () => {
    const root = { id: 'r', sequence: 1, kind: 'message', thread: null } as unknown as ConversationEntryResponse;
    const reply = { id: 'x', sequence: 2, kind: 'message', threadRootId: 'r', createdAtUtc: '2026-12-09T12:00:00Z' } as unknown as ConversationEntryResponse;
    const once = receiveEntry([root], reply);
    expect(once.find((e) => e.id === 'r')!.thread).toMatchObject({ replyCount: 1, lastReplyAtUtc: '2026-12-09T12:00:00Z' });
    const twice = receiveEntry(once, reply);
    expect(twice.find((e) => e.id === 'r')!.thread!.replyCount).toBe(1);
  });
});
