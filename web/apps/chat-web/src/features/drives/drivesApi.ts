import type { DrivePageResponse, DriveProvider, DriveSettingsResponse, DriveStatusResponse, FileMoveResponse, FileStoreResponse } from '../../shared/api/contracts';
import { getJson, sendJson } from '../../shared/api/httpClient';

const drives = (organizationId: string) => `/api/v1/organizations/${encodeURIComponent(organizationId)}/drives`;
const base = (organizationId: string, provider: DriveProvider) => `${drives(organizationId)}/${provider}`;

const page = async (url: string, values: Record<string, string | null | undefined>) => {
  const query = new URLSearchParams(Object.entries(values).filter((v): v is [string, string] => Boolean(v[1])));
  return (await getJson<DrivePageResponse>(query.size > 0 ? `${url}?${query}` : url)).body!;
};

export const getSettings = async (organizationId: string, provider: DriveProvider) => (await getJson<DriveSettingsResponse>(`${base(organizationId, provider)}/settings`)).body!;
export const saveSettings = async (organizationId: string, provider: DriveProvider, values: { tenantId: string; clientId: string; clientSecret?: string }) =>
  (await sendJson<DriveSettingsResponse>('PUT', `${base(organizationId, provider)}/settings`, values))!;
export const removeSettings = (organizationId: string, provider: DriveProvider) => sendJson('DELETE', `${base(organizationId, provider)}/settings`);

/** The drives the organization has set up. */
export const getStatus = async (organizationId: string) => (await getJson<DriveStatusResponse[]>(drives(organizationId))).body!.filter((d) => d.available);
/** Opened in its own window: the provider's sign-in, then back to /drive-connected. */
export const connectUrl = (organizationId: string, provider: DriveProvider) => `${base(organizationId, provider)}/connect`;
export const disconnect = (organizationId: string, provider: DriveProvider) => sendJson('DELETE', `${base(organizationId, provider)}/connection`);

export const listItems = (organizationId: string, provider: DriveProvider, at: { driveId?: string | null; itemId?: string | null; query?: string }, cursor?: string | null) =>
  page(`${base(organizationId, provider)}/items`, { ...at, cursor });
export const searchSites = (organizationId: string, provider: DriveProvider, query: string, cursor?: string | null) => page(`${base(organizationId, provider)}/sites`, { query, cursor });
/** The libraries of a SharePoint site, or all shared drives at Google. */
export const listLibraries = (organizationId: string, provider: DriveProvider, siteId: string | null, cursor?: string | null) => page(`${base(organizationId, provider)}/libraries`, { siteId, cursor });

/** The sign-in window tells the page that opened it; the provider's pages cut the usual link between the two. */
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

/** Phase 83: where the organization keeps new documents. */
const fileStores = (organizationId: string) => `/api/v1/organizations/${encodeURIComponent(organizationId)}/file-stores`;
export const listFileStores = async (organizationId: string) => (await getJson<FileStoreResponse[]>(fileStores(organizationId))).body!;
export const setFileStore = async (organizationId: string, values: { provider: DriveProvider; address: string; tenantId?: string; clientId?: string; credential?: string }) =>
  (await sendJson<FileStoreResponse[]>('PUT', fileStores(organizationId), values, { timeoutMs: 30000 }))!; // Several answers from the provider.
export const stopFileStore = (organizationId: string, storeId: string) => sendJson('DELETE', `${fileStores(organizationId)}/${encodeURIComponent(storeId)}`, undefined, { timeoutMs: 30000 });

/** Phase 84: moving existing documents there, or back. */
export const getFileMove = async (organizationId: string) => (await getJson<FileMoveResponse>(`${fileStores(organizationId)}/move`)).body!;
export const startFileMove = async (organizationId: string) => (await sendJson<FileMoveResponse>('POST', `${fileStores(organizationId)}/move`))!;
export const stopFileMove = (organizationId: string) => sendJson('DELETE', `${fileStores(organizationId)}/move`);
