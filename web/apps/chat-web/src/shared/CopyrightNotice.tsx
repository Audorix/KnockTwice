/** The notice the license requires on every page (see LICENSE, "Attribution"). Never translated or changed. */
export const COPYRIGHT_NOTICE = 'Copyright 2026 KnockTwice by audorix.com';

export function CopyrightNotice({ className = 'cx-copyright' }: { className?: string }) {
  return (
    <p className={className} lang="en">
      Copyright 2026 KnockTwice by{' '}
      <a href="https://audorix.com" target="_blank" rel="noopener noreferrer">audorix.com</a>
    </p>
  );
}
