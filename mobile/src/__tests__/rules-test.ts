import { canPinIn, hasReacted, withReactions } from '../chat/rules';

describe('chat rules', () => {
  it('lets both people pin in a direct chat and only owners and administrators elsewhere', () => {
    expect(canPinIn({ type: 'direct', myRole: 'member' })).toBe(true);
    expect(canPinIn({ type: 'group', myRole: 'member' })).toBe(false);
    expect(canPinIn({ type: 'group', myRole: 'administrator' })).toBe(true);
    expect(canPinIn({ type: 'channel', myRole: 'owner' })).toBe(true);
    expect(canPinIn({ type: 'website', myRole: 'owner' })).toBe(false);
    expect(canPinIn(null)).toBe(false);
  });

  it('knows your reactions and replaces a message\'s reactions', () => {
    const reactions = [{ emoji: '👍', count: 2, userIds: ['u1', 'u2'] }];
    expect(hasReacted(reactions, '👍', 'u1')).toBe(true);
    expect(hasReacted(reactions, '🎉', 'u1')).toBe(false);
    expect(hasReacted(reactions, '👍', undefined)).toBe(false);
    const entries = [{ id: 'm1', reactions: [] }, { id: 'm2', reactions: null }];
    expect(withReactions(entries, 'm2', reactions)).toEqual([{ id: 'm1', reactions: [] }, { id: 'm2', reactions }]);
  });
});
