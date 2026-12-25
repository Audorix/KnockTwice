import type { DrivePageResponse, DriveSettingsResponse, DriveStatusResponse } from '../../shared/api/contracts';
import { getJson, sendJson } from '../../shared/api/httpClient';

const base = (organizationId: string) => `/api/v1/organizations/${encodeURIComponent(organizationId)}/drive`;

const page = async (url: string, values: Record<string, string | null | undefined>) => {
  const query = new URLSearchParams(Object.entries(values).filter((v): v is [string, string] => Boolean(v[1])));
  return (await getJson<DrivePageResponse>(query.size > 0 ? `${url}?${query}` : url)).body!;
};

export const getSettings = async (organizationId: string) => (await getJson<DriveSettingsResponse>(`${base(organizationId)}/settings`)).body!;
export const saveSettings = async (organizationId: string, values: { tenantId: string; clientId: string; clientSecret?: string }) =>
  (await sendJson<DriveSettingsResponse>('PUT', `${base(organizationId)}/settings`, values))!;
export const removeSettings = (organizationId: string) => sendJson('DELETE', `${base(organizationId)}/settings`);

export const getStatus = async (organizationId: string) => (await getJson<DriveStatusResponse>(base(organizationId))).body!;
/** Opened in its own window: Microsoft's sign-in, then back to /drive-connected. */
export const connectUrl = (organizationId: string) => `${base(organizationId)}/connect`;
export const disconnect = (organizationId: string) => sendJson('DELETE', `${base(organizationId)}/connection`);

export const listItems = (organizationId: string, at: { driveId?: string | null; itemId?: string | null; query?: string }, cursor?: string | null) =>
  page(`${base(organizationId)}/items`, { ...at, cursor });
export const searchSites = (organizationId: string, query: string, cursor?: string | null) => page(`${base(organizationId)}/sites`, { query, cursor });
export const listLibraries = (organizationId: string, siteId: string, cursor?: string | null) => page(`${base(organizationId)}/libraries`, { siteId, cursor });

/** The sign-in window tells the page that opened it; Microsoft's pages cut the usual link between the two. */
const channelName = 'chatx.drive';
export function announceConnected() {
  if (typeof BroadcastChannel === 'undefined') return;
  const channel = new BroadcastChannel(channelName);
  channel.postMessage('connected');
  channel.close();
}
export function onConnected(listener: () => void): () => void {
  if (typeof BroadcastChannel === 'undefined') return () => undefined;
  const channel = new BroadcastChannel(channelName);
  channel.onmessage = listener;
  return () => channel.close();
}
