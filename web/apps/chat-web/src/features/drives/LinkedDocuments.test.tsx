import { render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { beforeAll, beforeEach, describe, expect, it, vi } from 'vitest';
import i18n, { initI18n } from '../../i18n/i18n';
import { ApiError } from '../../shared/api/httpClient';
import { LinkedDocuments } from './LinkedDocuments';

const document = (name: string, copied = false) => ({ provider: 'google', name, contentType: null, size: null, url: `https://docs.google.com/${name}`, copied });

describe('Saving a copy of a linked document (Phase 84)', () => {
  beforeAll(async () => {
    await initI18n();
  });
  beforeEach(async () => {
    await i18n.changeLanguage('en');
  });

  it('is offered to its author only, for documents without a copy', () => {
    const { rerender } = render(<LinkedDocuments items={[document('A.pdf'), document('B.pdf', true)]} />);
    expect(screen.queryByRole('button')).not.toBeInTheDocument();
    rerender(<LinkedDocuments items={[document('A.pdf'), document('B.pdf', true)]} onSaveCopy={() => Promise.resolve()} />);
    expect(screen.getAllByRole('button').map((b) => b.getAttribute('aria-label'))).toEqual(['Save a copy of A.pdf in the chat']);
  });

  it('asks first, then saves the right one and explains a refusal', async () => {
    const save = vi.fn(() => Promise.reject(new ApiError('http', { status: 409, code: 'document_not_downloadable' })));
    const user = userEvent.setup();
    const { container } = render(<LinkedDocuments items={[document('A.pdf'), document('B.pdf')]} onSaveCopy={save} />);
    await user.click(screen.getByRole('button', { name: 'Save a copy of B.pdf in the chat' }));
    expect(screen.getByText(/even without access to the original/)).toBeInTheDocument();
    expect(container).not.toContainElement(screen.getByRole('alertdialog')); // The message list would cut it off.
    expect(save).not.toHaveBeenCalled();
    await user.click(screen.getAllByRole('button', { name: 'Save a copy in the chat' }).at(-1)!);
    expect(save).toHaveBeenCalledExactlyOnceWith(1);
    expect(await screen.findByText(/may not allow downloads/)).toBeInTheDocument();
  });
});
