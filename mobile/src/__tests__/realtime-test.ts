import { HubConnectionState } from '@microsoft/signalr';
import { Realtime, type HubLike } from '../realtime/realtime';

function fakeHub() {
  const handlers = new Map<string, (...args: unknown[]) => void>();
  let reconnected: (() => Promise<void> | void) | undefined;
  const invoke = jest.fn(async () => undefined);
  const hub = {
    state: HubConnectionState.Disconnected,
    start: jest.fn(async () => {
      hub.state = HubConnectionState.Connected;
    }),
    stop: jest.fn(async () => undefined),
    on: (name: string, handler: (...args: unknown[]) => void) => void handlers.set(name, handler),
    invoke,
    onreconnecting: () => undefined,
    onreconnected: (cb: () => void) => void (reconnected = cb),
    onclose: () => undefined,
  };
  return { hub: hub as unknown as HubLike, handlers, invoke, reconnect: () => reconnected?.(), url: '' };
}

describe('Realtime', () => {
  it('connects to the hub on the server, drops duplicate events and rejoins after a reconnect', async () => {
    const fake = fakeHub();
    let url = '';
    const realtime = new Realtime('https://chat.example.com', (u) => {
      url = u;
      return fake.hub;
    });
    const seen: string[] = [];
    let reconnects = 0;
    realtime.onMessage((type, event) => seen.push(`${type} ${event.entry.id}`));
    realtime.onReconnected(() => reconnects++);
    await realtime.start();
    expect(url).toBe('https://chat.example.com/hubs/chat');
    await realtime.join('c1');
    expect(fake.invoke).toHaveBeenCalledWith('JoinConversation', 'c1');

    const event = { eventId: 'e1', conversationId: 'c1', entry: { id: 'm1' } };
    fake.handlers.get('MessageCreated')!(event);
    fake.handlers.get('MessageCreated')!(event);
    expect(seen).toEqual(['MessageCreated m1']);

    fake.invoke.mockClear();
    await fake.reconnect();
    expect(fake.invoke).toHaveBeenCalledWith('JoinConversation', 'c1');
    expect(reconnects).toBe(1);
  });

  it('says when contacts or requests changed', async () => {
    const fake = fakeHub();
    const realtime = new Realtime('https://x', () => fake.hub);
    let changes = 0;
    const off = realtime.onContactsChanged(() => changes++);
    await realtime.start();
    fake.handlers.get('ContactsChanged')!({ version: 1 });
    off();
    fake.handlers.get('ContactsChanged')!({ version: 1 });
    expect(changes).toBe(1);
  });

  it('passes reaction changes on', async () => {
    const fake = fakeHub();
    const realtime = new Realtime('https://x', () => fake.hub);
    const seen: string[] = [];
    const off = realtime.onReaction((e) => seen.push(`${e.messageId} ${e.reactions.length}`));
    await realtime.start();
    fake.handlers.get('ReactionChanged')!({ version: 1, conversationId: 'c1', messageId: 'm1', reactions: [{ emoji: '👍', count: 1, userIds: ['u1'] }] });
    off();
    fake.handlers.get('ReactionChanged')!({ version: 1, conversationId: 'c1', messageId: 'm1', reactions: [] });
    expect(seen).toEqual(['m1 1']);
  });
});
