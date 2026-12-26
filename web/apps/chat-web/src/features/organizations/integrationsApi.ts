import type { ServiceAccountResponse, WebhookDeliveryResponse, WebhookEvent, WebhookResponse } from '../../shared/api/contracts';
import { getJson, sendJson } from '../../shared/api/httpClient';

/** Phase 85: service accounts and webhooks of an organization (owners and administrators). */
const base = (organizationId: string) => `/api/v1/organizations/${encodeURIComponent(organizationId)}`;
const account = (organizationId: string, id: string) => `${base(organizationId)}/service-accounts/${encodeURIComponent(id)}`;
const webhook = (organizationId: string, id: string) => `${base(organizationId)}/webhooks/${encodeURIComponent(id)}`;

export interface WebhookInput {
  name: string;
  url: string;
  events: WebhookEvent[];
  active?: boolean;
}

export const listAccounts = async (organizationId: string) => (await getJson<ServiceAccountResponse[]>(`${base(organizationId)}/service-accounts`)).body ?? [];
export const createAccount = async (organizationId: string, name: string, readMessages: boolean, expiresInDays: number | null) =>
  (await sendJson<{ key: string }>('POST', `${base(organizationId)}/service-accounts`, { name, readMessages, expiresInDays }))!.key;
export const replaceKey = async (organizationId: string, id: string, expiresInDays: number | null) =>
  (await sendJson<{ key: string }>('POST', `${account(organizationId, id)}/key`, { expiresInDays }))!.key;
export const removeAccount = (organizationId: string, id: string) => sendJson('DELETE', account(organizationId, id));

export const listWebhooks = async (organizationId: string) => (await getJson<WebhookResponse[]>(`${base(organizationId)}/webhooks`)).body ?? [];
export const createWebhook = async (organizationId: string, input: WebhookInput) =>
  (await sendJson<{ secret: string }>('POST', `${base(organizationId)}/webhooks`, input))!.secret;
export const changeWebhook = (organizationId: string, id: string, input: WebhookInput) => sendJson('PUT', webhook(organizationId, id), input);
export const replaceSecret = async (organizationId: string, id: string) =>
  (await sendJson<{ secret: string }>('POST', `${webhook(organizationId, id)}/secret`))!.secret;
export const removeWebhook = (organizationId: string, id: string) => sendJson('DELETE', webhook(organizationId, id));
export const testWebhook = (organizationId: string, id: string) => sendJson('POST', `${webhook(organizationId, id)}/test`);

export const listDeliveries = async (organizationId: string, id: string, state: string, take: number) =>
  (await getJson<{ items: WebhookDeliveryResponse[]; total: number }>(`${webhook(organizationId, id)}/deliveries?state=${encodeURIComponent(state)}&take=${take}`)).body!;
/** Without a delivery: all failed ones. */
export const resend = async (organizationId: string, id: string, deliveryId?: string) =>
  (await sendJson<{ count: number }>('POST', `${webhook(organizationId, id)}/${deliveryId ? `deliveries/${encodeURIComponent(deliveryId)}/` : ''}replay`))!.count;
