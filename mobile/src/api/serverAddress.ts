/**
 * The address of the Knock Twice server the app talks to. Knock Twice is self-hosted, so the app
 * asks for it on first start: "chat.example.com" becomes "https://chat.example.com".
 */
export function normalizeServerAddress(input: string): string | null {
  let text = input.trim();
  if (text.length === 0) return null;
  if (!/^[a-z][a-z0-9+.-]*:\/\//i.test(text)) text = `https://${text}`;
  let url: URL;
  try {
    url = new URL(text);
  } catch {
    return null;
  }
  if (url.protocol !== 'https:' && url.protocol !== 'http:') return null;
  if (!url.hostname || url.username || url.password || url.search || url.hash) return null;
  const path = url.pathname.replace(/\/+$/, '');
  return `${url.protocol}//${url.host}${path}`;
}
