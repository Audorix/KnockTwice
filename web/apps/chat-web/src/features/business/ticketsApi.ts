import type { CaseTicketResponse, TicketDraftResponse, TicketField, TicketSystemResponse } from '../../shared/api/contracts';
import { getJson, sendJson } from '../../shared/api/httpClient';

/** Phase 86: the organization's ticketing system, and the ticket of a support case. */
const system = (organizationId: string) => `/api/v1/organizations/${encodeURIComponent(organizationId)}/ticket-system`;
const ticket = (conversationId: string) => `/api/v1/support/conversations/${encodeURIComponent(conversationId)}/ticket`;

export interface TicketSystemInput {
  account: string;
  clientId: string;
  /** Only when it is new. */
  clientSecret?: string;
  fields: TicketField[];
}

export const getSystem = async (organizationId: string) => (await getJson<TicketSystemResponse>(system(organizationId))).body!;
export const saveSystem = async (organizationId: string, input: TicketSystemInput) => (await sendJson<TicketSystemResponse>('PUT', system(organizationId), input))!;
export const removeSystem = (organizationId: string) => sendJson('DELETE', system(organizationId));

export const getTicket = async (conversationId: string) => (await getJson<CaseTicketResponse>(ticket(conversationId))).body!;
export const getDraft = async (conversationId: string) => (await getJson<TicketDraftResponse>(`${ticket(conversationId)}/draft`)).body!;
export const createTicket = async (conversationId: string, subject: string, summary: string) =>
  (await sendJson<CaseTicketResponse>('POST', ticket(conversationId), { subject, summary }))!;
export const linkTicket = async (conversationId: string, reference: string) => (await sendJson<CaseTicketResponse>('PUT', ticket(conversationId), { reference }))!;
export const retryTicket = async (conversationId: string) => (await sendJson<CaseTicketResponse>('POST', `${ticket(conversationId)}/retry`))!;
export const unlinkTicket = (conversationId: string) => sendJson('DELETE', ticket(conversationId));
