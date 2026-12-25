import { useEffect } from 'react';
import { useTranslation } from 'react-i18next';
import { useLocation } from '../../app/router';
import { FormAlert } from '../../shared/components/Field';
import { announceConnected } from './drivesApi';

/** Phases 81 and 82: where the sign-in at Microsoft or Google ends, in the window opened for it. */
export function DriveConnectedPage() {
  const { t } = useTranslation();
  const { query } = useLocation();
  const error = query.get('error');
  const provider = query.get('provider') === 'google' ? 'google' : 'microsoft';
  useEffect(() => {
    if (!error) announceConnected();
  }, [error]);
  const key = `errors.${error}`;
  const text = error && /^[a-z_]+$/.test(error) ? t(key) : '';
  return (
    <section className="cx-card">
      <h1 className="h4">{t(`drives.${provider}.name`)}</h1>
      <FormAlert tone={error ? 'danger' : 'success'}>{error ? (text && text !== key ? text : t('errors.drive_connect_failed')) : t('drives.connectedDone')}</FormAlert>
      <p className="cx-muted mb-0">{t(error ? 'drives.closeAndRetry' : 'drives.closeWindow')}</p>
    </section>
  );
}
