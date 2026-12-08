import { afterEach, beforeAll, describe, expect, it, vi } from 'vitest';
import { render, screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import i18n, { initI18n } from '../../i18n/i18n';
import type { SharedFileResponse } from '../../shared/api/contracts';
import { json, mockFetch } from '../../test/fetchRoutes';
import { SharedFiles } from './SharedFiles';

const ana = { id: 'u1', displayName: 'Ana', avatar: { initials: 'A' } };
const shared = (id: string, fileName: string, kind: string, extra: Partial<SharedFileResponse> = {}): SharedFileResponse => ({
  file: { id, fileName, contentType: 'x', kind, size: 2048 },
  messageId: `m-${id}`,
  sequence: 1,
  author: ana as SharedFileResponse['author'],
  sharedAtUtc: '2026-12-08T10:00:00Z',
  ...extra,
});

const page = (items: SharedFileResponse[], nextCursor: string | null = null) => json(200, { items, nextCursor, hasMore: nextCursor !== null });

describe('SharedFiles gallery (Phase 68)', () => {
  beforeAll(async () => {
    await initI18n();
    await i18n.changeLanguage('en');
  });
  afterEach(() => vi.restoreAllMocks());

  it('filters to media, shows previews and opens a viewer that leads back to the message', async () => {
    const photo = shared('p1', 'photo.png', 'image');
    const clip = shared('v1', 'clip.mp4', 'video', { threadRootId: 'root-1' });
    const song = shared('a1', 'song.mp3', 'audio');
    mockFetch({
      'GET /api/v1/conversations/c1/files': () => page([photo, shared('f1', 'plan.pdf', 'file')]),
      'GET /api/v1/conversations/c1/files?kind=media': () => page([photo, clip], 'cur1'),
      'GET /api/v1/conversations/c1/files?kind=media&before=cur1': () => page([song]),
      'GET /api/v1/conversations/c1/files?kind=files': () => page([shared('f1', 'plan.pdf', 'file')]),
    });
    const onShow = vi.fn();
    const user = userEvent.setup();
    render(<SharedFiles conversationId="c1" language="en" onShow={onShow} />);

    // All: a list with an image thumbnail and Show in chat on every row.
    expect(await screen.findByText('plan.pdf')).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'All' })).toHaveAttribute('aria-pressed', 'true');
    await user.click(screen.getByRole('button', { name: 'Show in chat: plan.pdf' }));
    expect(onShow).toHaveBeenLastCalledWith(expect.objectContaining({ messageId: 'm-f1' }));

    // Media: a grid of previews, a page at a time.
    await user.click(screen.getByRole('button', { name: 'Media' }));
    const grid = await screen.findByRole('list', { name: 'Photos, videos and audio' });
    const photoTile = within(grid).getByRole('button', { name: 'Open photo.png' });
    expect(photoTile.querySelector('img')).toHaveAttribute('src', '/api/v1/attachments/p1/content');
    const clipTile = within(grid).getByRole('button', { name: 'Open clip.mp4' });
    expect(clipTile.querySelector('video')).toHaveAttribute('preload', 'metadata');
    await user.click(screen.getByRole('button', { name: 'Older files' }));
    expect(await within(grid).findByRole('button', { name: 'Open song.mp3' })).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Older files' })).not.toBeInTheDocument();

    // The viewer: full size, previous and next by button or arrow key, Download and Show in chat.
    await user.click(photoTile);
    const viewer = screen.getByRole('dialog', { name: 'photo.png' });
    expect(within(viewer).getByRole('img', { name: 'photo.png' })).toHaveAttribute('src', '/api/v1/attachments/p1/content');
    expect(within(viewer).getByText('1 of 3')).toBeInTheDocument();
    expect(within(viewer).getByRole('button', { name: /Previous/ })).toBeDisabled();
    await user.keyboard('{ArrowRight}');
    const next = screen.getByRole('dialog', { name: 'clip.mp4' });
    expect(within(next).getByLabelText('clip.mp4').tagName).toBe('VIDEO');
    expect(within(next).getByRole('link', { name: 'Download' })).toHaveAttribute('href', '/api/v1/attachments/v1/content?download=true');
    await user.click(within(next).getByRole('button', { name: 'Show in chat' }));
    expect(onShow).toHaveBeenLastCalledWith(expect.objectContaining({ messageId: 'm-v1', threadRootId: 'root-1' }));
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();

    // Escape closes the viewer.
    await user.click(within(grid).getByRole('button', { name: 'Open song.mp3' }));
    expect(screen.getByRole('dialog', { name: 'song.mp3' })).toBeInTheDocument();
    await user.keyboard('{Escape}');
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();

    // Files: everything else.
    await user.click(screen.getByRole('button', { name: 'Files' }));
    expect(await screen.findByText('plan.pdf')).toBeInTheDocument();
    expect(screen.queryByText('photo.png')).not.toBeInTheDocument();
  });

  it('says when no media has been shared', async () => {
    mockFetch({
      'GET /api/v1/conversations/c1/files': () => page([]),
      'GET /api/v1/conversations/c1/files?kind=media': () => page([]),
    });
    const user = userEvent.setup();
    render(<SharedFiles conversationId="c1" language="en" onShow={() => undefined} />);
    expect(await screen.findByText('No files shared yet.')).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Media' }));
    expect(await screen.findByText('No photos, videos or audio shared yet.')).toBeInTheDocument();
  });
});
