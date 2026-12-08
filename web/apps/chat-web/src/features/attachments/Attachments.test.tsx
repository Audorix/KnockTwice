import { beforeAll, describe, expect, it } from 'vitest';
import { fireEvent, render, screen, within } from '@testing-library/react';
import i18n, { initI18n } from '../../i18n/i18n';
import { AttachmentList, type ShownAttachment } from './Attachments';

const urlFor = (item: ShownAttachment, download: boolean) => `/api/v1/attachments/${item.id}/content${download ? '?download=true' : ''}`;

describe('AttachmentList (Phase 67)', () => {
  beforeAll(async () => {
    await initI18n();
    await i18n.changeLanguage('en');
  });

  it('plays audio and video inline, loading only metadata, and keeps Download', () => {
    render(
      <AttachmentList
        urlFor={urlFor}
        items={[
          { id: 'a1', fileName: 'note.mp3', contentType: 'audio/mpeg', kind: 'audio', size: 2048 },
          { id: 'v1', fileName: 'clip.mp4', contentType: 'video/mp4', kind: 'video', size: 4096 },
          { id: 'f1', fileName: 'plan.pdf', contentType: 'application/pdf', kind: 'file', size: 10 },
        ]}
      />,
    );

    const audio = screen.getByLabelText('note.mp3');
    expect(audio.tagName).toBe('AUDIO');
    expect(audio).toHaveAttribute('src', '/api/v1/attachments/a1/content');
    expect(audio).toHaveAttribute('preload', 'metadata');
    expect(audio).toHaveAttribute('controls');
    const video = screen.getByLabelText('clip.mp4');
    expect(video.tagName).toBe('VIDEO');
    expect(screen.getByRole('link', { name: 'Download clip.mp4' })).toHaveAttribute('href', '/api/v1/attachments/v1/content?download=true');
    expect(screen.getByText('plan.pdf').closest('li')).toHaveClass('is-file');
  });

  it('falls back to Download when the browser cannot play the format', () => {
    render(<AttachmentList urlFor={urlFor} items={[{ id: 'q1', fileName: 'old.mov', contentType: 'video/quicktime', kind: 'video', size: 4096 }]} />);
    fireEvent.error(screen.getByLabelText('old.mov'));
    const card = screen.getByText('old.mov').closest('li')!;
    expect(card.querySelector('video')).toBeNull();
    expect(within(card).getByText(/cannot be played in this browser/)).toBeInTheDocument();
    expect(within(card).getByRole('link', { name: 'Download old.mov' })).toBeInTheDocument();
  });
});