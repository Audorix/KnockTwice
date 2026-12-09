import type { SyntheticEvent } from 'react';

/**
 * Browsers write recorded WebM without a duration, so the player shows no length and cannot seek
 * until it has seen the end. Jumping far ahead once makes it read the length, then it goes back.
 */
export function revealDuration(event: SyntheticEvent<HTMLMediaElement>) {
  const media = event.currentTarget;
  if (Number.isFinite(media.duration)) return;
  const back = () => {
    media.removeEventListener('timeupdate', back);
    media.currentTime = 0;
  };
  media.addEventListener('timeupdate', back);
  media.currentTime = 1e101;
}
