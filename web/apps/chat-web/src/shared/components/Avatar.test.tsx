import { describe, expect, it } from 'vitest';
import { render, waitFor } from '@testing-library/react';
import { Avatar } from './Avatar';

const generatedImage = async (style: string, seed: string) => {
  const { container, unmount } = render(<Avatar user={{ id: `u-${style}`, avatar: { initials: 'AL', generatedStyle: style, generatedSeed: seed } }} />);
  let src = '';
  await waitFor(() => {
    src = container.querySelector('img')?.getAttribute('src') ?? '';
    expect(src).toContain('data:image/svg+xml');
  });
  unmount();
  return src;
};

describe('Avatar', () => {
  it('draws a removed generated style with its replacement from the same seed', async () => {
    // Open Peeps was removed (its data was a 93 kB download); profiles that saved it use Lorelei.
    const retired = await generatedImage('open-peeps', 'stable-seed');
    const replacement = await generatedImage('lorelei', 'stable-seed');
    expect(retired).toBe(replacement);
  });
});
