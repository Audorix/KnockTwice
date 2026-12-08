import { describe, expect, it } from 'vitest';
import { isQuietNow } from './NotificationsContext';

describe('isQuietNow (Phase 66)', () => {
  const at = (iso: string) => new Date(iso);
  const quiet = (start: string, end: string, enabled = true) => ({ enabled, start, end, timeZone: 'Asia/Tokyo' });

  it('reads the hours in the saved time zone, also across midnight', () => {
    // 14:30 UTC is 23:30 in Tokyo.
    expect(isQuietNow(quiet('22:00', '07:00'), at('2026-12-08T14:30:00Z'))).toBe(true);
    expect(isQuietNow(quiet('22:00', '07:00'), at('2026-12-08T21:59:00Z'))).toBe(true); // 06:59
    expect(isQuietNow(quiet('22:00', '07:00'), at('2026-12-08T22:00:00Z'))).toBe(false); // 07:00
    expect(isQuietNow(quiet('13:00', '14:00'), at('2026-12-08T04:15:00Z'))).toBe(true); // 13:15
    expect(isQuietNow(quiet('13:00', '14:00'), at('2026-12-08T14:30:00Z'))).toBe(false);
  });

  it('is never quiet when off, with the same start and end, or with bad times', () => {
    const now = at('2026-12-08T14:30:00Z');
    expect(isQuietNow(undefined, now)).toBe(false);
    expect(isQuietNow(quiet('22:00', '07:00', false), now)).toBe(false);
    expect(isQuietNow(quiet('09:00', '09:00'), now)).toBe(false);
    expect(isQuietNow(quiet('25:00', '07:00'), now)).toBe(false);
  });
});