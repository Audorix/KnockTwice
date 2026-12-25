import { useTranslation } from 'react-i18next';
import type { DriveProvider, LinkedDocumentResponse } from '../../shared/api/contracts';
import { NavIcon } from '../../shared/components/NavIcon';

const googleKinds: Record<string, string> = { document: 'Google Docs', spreadsheet: 'Google Sheets', presentation: 'Google Slides', form: 'Google Forms', drawing: 'Google Drawings' };

/** The file's kind for people: Google's own types by product, others by extension ("XLSX"); content types are unreadable. */
export const documentKind = (name: string, contentType: string | null) =>
  googleKinds[/^application\/vnd\.google-apps\.(\w+)$/.exec(contentType ?? '')?.[1] ?? ''] ?? /\.([a-z0-9]{1,5})$/i.exec(name)?.[1]?.toUpperCase() ?? null;

export const driveProvider = (provider: string): DriveProvider => (provider === 'google' ? 'google' : 'microsoft');

/** Phase 81: documents a message links to. They open at Microsoft or Google, with the reader's own access there. */
export function LinkedDocuments({ items }: { items: readonly LinkedDocumentResponse[] | null | undefined }) {
  const { t } = useTranslation();
  if (!items?.length) return null;
  return (
    <ul className="cx-attachments list-unstyled" aria-label={t('drives.documents')}>
      {items.map((d) => (
        <li key={d.url} className="cx-attachment is-file">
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
        </li>
      ))}
    </ul>
  );
}
