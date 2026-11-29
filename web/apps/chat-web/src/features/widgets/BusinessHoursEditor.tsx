import { useMemo } from 'react';
import { useTranslation } from 'react-i18next';
import type { Weekday, WidgetBusinessDay, WidgetBusinessHours } from '../../shared/api/contracts';

export const weekdays: Weekday[] = ['monday', 'tuesday', 'wednesday', 'thursday', 'friday', 'saturday', 'sunday'];

/** Editor state: every weekday, open or not, with its times. */
export interface HoursForm {
  enabled: boolean;
  timeZone: string;
  days: Record<Weekday, { open: boolean; opens: string; closes: string }>;
}

function browserTimeZone(): string {
  try {
    return Intl.DateTimeFormat().resolvedOptions().timeZone || 'UTC';
  } catch {
    return 'UTC';
  }
}

/** The form for a widget's hours; without hours yet: weekdays 09:00-17:00 in the browser's time zone, switched off. */
export function hoursForm(hours: WidgetBusinessHours | undefined): HoursForm {
  const configured = !!hours?.enabled;
  const byDay = new Map((hours?.days ?? []).map((d) => [d.day, d]));
  const days = Object.fromEntries(weekdays.map((day, index) => {
    const set = byDay.get(day);
    return [day, set
      ? { open: true, opens: set.opens, closes: set.closes }
      : { open: !configured && index < 5, opens: '09:00', closes: '17:00' }];
  })) as HoursForm['days'];
  const timeZone = configured ? hours!.timeZone : hours?.timeZone && hours.timeZone !== 'UTC' ? hours.timeZone : browserTimeZone();
  return { enabled: configured, timeZone, days };
}

/** What the API takes: only open days are sent. */
export function hoursRequest(form: HoursForm): { enabled: boolean; timeZone: string; days: WidgetBusinessDay[] } {
  return {
    enabled: form.enabled,
    timeZone: form.timeZone.trim(),
    days: weekdays.filter((d) => form.days[d].open).map((day) => ({ day, opens: form.days[day].opens, closes: form.days[day].closes })),
  };
}

function zones(): string[] {
  try {
    return (Intl as unknown as { supportedValuesOf?: (key: string) => string[] }).supportedValuesOf?.('timeZone') ?? [];
  } catch {
    return [];
  }
}

/**
 * Business hours of a widget (Phase 56). Outside them the chat asks visitors for a message and an
 * email address instead of promising a live answer. A closing time of 24:00 means until midnight.
 */
export function BusinessHoursEditor({ value, onChange }: { value: HoursForm; onChange: (next: HoursForm) => void }) {
  const { t } = useTranslation();
  const zoneList = useMemo(zones, []);
  const setDay = (day: Weekday, patch: Partial<HoursForm['days'][Weekday]>) =>
    onChange({ ...value, days: { ...value.days, [day]: { ...value.days[day], ...patch } } });

  return (
    <fieldset className="mb-3 cx-business-hours">
      <legend className="form-label fs-6">{t('widgets.hours.title')}</legend>
      <div className="form-check form-switch mb-1">
        <input id="widget-hours-enabled" className="form-check-input" type="checkbox" role="switch" checked={value.enabled}
          onChange={(e) => onChange({ ...value, enabled: e.target.checked })} aria-describedby="widget-hours-hint" />
        <label className="form-check-label" htmlFor="widget-hours-enabled">{t('widgets.hours.enabled')}</label>
      </div>
      <div id="widget-hours-hint" className="form-text mb-2">{t('widgets.hours.hint')}</div>
      {value.enabled && (
        <>
          <div className="mb-2 cx-business-hours-zone">
            <label htmlFor="widget-hours-zone" className="form-label small mb-1">{t('widgets.hours.timeZone')}</label>
            <input id="widget-hours-zone" className="form-control form-control-sm" list="widget-hours-zones" maxLength={64} value={value.timeZone}
              onChange={(e) => onChange({ ...value, timeZone: e.target.value })} />
            {zoneList.length > 0 && <datalist id="widget-hours-zones">{zoneList.map((z) => <option key={z} value={z} />)}</datalist>}
          </div>
          <ul className="list-unstyled mb-0 cx-business-hours-days">
            {weekdays.map((day) => {
              const d = value.days[day];
              const name = t(`widgets.hours.days.${day}`);
              return (
                <li key={day} className="cx-business-hours-day">
                  <div className="form-check">
                    <input id={`widget-hours-${day}`} className="form-check-input" type="checkbox" checked={d.open}
                      onChange={(e) => setDay(day, { open: e.target.checked })} />
                    <label className="form-check-label" htmlFor={`widget-hours-${day}`}>{name}</label>
                  </div>
                  {d.open ? (
                    <span className="cx-business-hours-times">
                      <input type="time" className="form-control form-control-sm" value={d.opens} aria-label={t('widgets.hours.opens', { day: name })}
                        onChange={(e) => setDay(day, { opens: e.target.value })} />
                      <span aria-hidden="true">–</span>
                      <input type="time" className="form-control form-control-sm" value={d.closes === '24:00' ? '00:00' : d.closes}
                        aria-label={t('widgets.hours.closes', { day: name })}
                        onChange={(e) => setDay(day, { closes: e.target.value === '00:00' ? '24:00' : e.target.value })} />
                    </span>
                  ) : (
                    <span className="cx-muted small">{t('widgets.hours.closed')}</span>
                  )}
                </li>
              );
            })}
          </ul>
        </>
      )}
    </fieldset>
  );
}
