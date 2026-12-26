import { pushTarget, quietTime } from '../push';

describe('pushTarget', () => {
  it('opens the conversation of a message notification', () => {
    expect(pushTarget('/conversations?id=c1')).toEqual({ pathname: '/conversations/[id]', params: { id: 'c1' } });
  });

  it('opens the message a reminder is about', () => {
    expect(pushTarget('/conversations?id=c1&message=m2')).toEqual({ pathname: '/conversations/[id]', params: { id: 'c1', messageId: 'm2' } });
  });

  it('opens the thread when the message is in one', () => {
    expect(pushTarget('/conversations?id=c1&message=m2&thread=t3')).toEqual({
      pathname: '/conversations/[id]/thread/[messageId]',
      params: { id: 'c1', messageId: 't3' },
    });
  });

  it('opens a support case as its conversation', () => {
    expect(pushTarget('/support?org=o1&id=c9')).toEqual({ pathname: '/conversations/[id]', params: { id: 'c9' } });
  });

  it('opens the contact requests', () => {
    expect(pushTarget('/contacts?tab=requests')).toEqual({ pathname: '/contacts', params: { tab: 'requests' } });
    expect(pushTarget('/contacts?tab=blocked')).toBeNull();
  });

  it('decodes values', () => {
    expect(pushTarget('/conversations?id=a%2Fb')).toEqual({ pathname: '/conversations/[id]', params: { id: 'a/b' } });
  });

  it('ignores anything else', () => {
    expect(pushTarget(undefined)).toBeNull();
    expect(pushTarget(42)).toBeNull();
    expect(pushTarget('https://evil.example/conversations?id=c1')).toBeNull();
    expect(pushTarget('/conversations')).toBeNull();
    expect(pushTarget('/settings?id=c1')).toBeNull();
  });
});

describe('quietTime', () => {
  it.each([
    ['22:00', '22:00'],
    ['7:30', '07:30'],
    ['7', '07:00'],
    ['0730', '07:30'],
    [' 23.59 ', '23:59'],
    ['0:00', '00:00'],
  ])('reads %p as %p', (text, expected) => expect(quietTime(text)).toBe(expected));

  it.each(['24:00', '12:60', 'noon', '', '1:2', '123:00'])('refuses %p', (text) => expect(quietTime(text)).toBeNull());
});
