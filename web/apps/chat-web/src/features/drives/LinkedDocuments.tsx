import { useState } from 'react';
import { createPortal } from 'react-dom';
import { useTranslation } from 'react-i18next';
import type { DriveProvider, LinkedDocumentResponse } from '../../shared/api/contracts';
import { useConfirm } from '../../shared/components/ConfirmDialog';
import { FormAlert } from '../../shared/components/Field';
import { NavIcon } from '../../shared/components/NavIcon';
import { errorMessage } from '../auth/errors';

const googleKinds: Record<string, string> = { document: 'Google Docs', spreadsheet: 'Google Sheets', presentation: 'Google Slides', form: 'Google Forms', drawing: 'Google Drawings' };

/** The file's kind for people: Google's own types by product, others by extension ("XLSX"); content types are unreadable. */
export const documentKind = (name: string, contentType: string | null) =>
  googleKinds[/^application\/vnd\.google-apps\.(\w+)$/.exec(contentType ?? '')?.[1] ?? ''] ?? /\.([a-z0-9]{1,5})$/i.exec(name)?.[1]?.toUpperCase() ?? null;

export const driveProvider = (provider: string): DriveProvider => (provider === 'google' ? 'google' : 'microsoft');

/**
 * Phase 81: documents a message links to. They open at Microsoft or Google, with the reader's own access there.
 * Phase 84: whoever linked one can save a copy for everyone in the conversation (onSaveCopy).
 */
export function LinkedDocuments({ items, onSaveCopy }: { items: readonly LinkedDocumentResponse[] | null | undefined; onSaveCopy?: ((index: number) => Promise<void>) | undefined }) {
  const { t } = useTranslation();
  const [confirm, dialog] = useConfirm();
  const [saving, setSaving] = useState<number | null>(null);
  const [error, setError] = useState<unknown>(null);
  if (!items?.length) return null;
  const save = async (index: number, name: string) => {
    if (!onSaveCopy || !(await confirm({ title: t('drives.copy.title', { name }), text: t('drives.copy.text'), confirmLabel: t('drives.copy.action'), tone: 'primary' }))) return;
    setSaving(index);
    setError(null);
    try {
      await onSaveCopy(index);
    } catch (reason) {
      setError(reason);
    } finally {
      setSaving(null);
    }
  };
  return (
    <>
    <ul className="cx-attachments list-unstyled" aria-label={t('drives.documents')}>
      {items.map((d, index) => (
        <li key={d.url} className="cx-attachment is-file is-linked">
          <span className="cx-attachment-glyph"><NavIcon name="file" size={20} /></span>
          <span className="cx-attachment-text">
            <span className="cx-attachment-name" title={d.name}>{d.name}</span>
            <span className="cx-meta">{[documentKind(d.name, d.contentType), t(`drives.${driveProvider(d.provider)}.name`)].filter(Boolean).join(' · ')}</span>
          </span>
          {/^https:\/\//i.test(d.url) && (
            <a className="btn btn-sm btn-outline-primary" href={d.url} target="_blank" rel="noopener noreferrer" title={t('drives.openHint')}
              aria-label={t(`drives.${driveProvider(d.provider)}.openNamed`, { name: d.name })}>
              {t('drives.open')}
            </a>
          )}
          {onSaveCopy && !d.copied && (
            <button type="button" className="btn btn-sm btn-outline-primary" disabled={saving !== null} title={t('drives.copy.hint')}
              aria-label={t('drives.copy.named', { name: d.name })} onClick={() => void save(index, d.name)}>
              {t(saving === index ? 'drives.copy.saving' : 'drives.copy.action')}
            </button>
          )}
        </li>
      ))}
    </ul>
    {error !== null && <FormAlert tone="danger">{errorMessage(error, t)}</FormAlert>}
    {/* Not inside the message: the list would cut it off. */}
    {dialog && createPortal(dialog, document.body)}
    </>
  );
}
