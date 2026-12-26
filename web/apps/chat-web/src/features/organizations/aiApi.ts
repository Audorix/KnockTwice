import type { TFunction } from 'i18next';
import type { AiCapabilityResponse, AiReceiver } from '../../shared/api/contracts';
import { getJson, sendJson } from '../../shared/api/httpClient';

/** Phase 88: the organization's AI provider for translating messages. */
const url = (organizationId: string) => `/api/v1/organizations/${encodeURIComponent(organizationId)}/ai/translation`;

export interface AiInput {
  source: 'own' | 'shared';
  provider?: 'OpenAICompatible' | 'Anthropic';
  endpoint?: string;
  model?: string;
  /** Only when it is new. */
  key?: string;
  monthlyTokenLimit: number;
}

export const getAi = async (organizationId: string) => (await getJson<AiCapabilityResponse>(url(organizationId))).body!;
export const saveAi = async (organizationId: string, input: AiInput) => (await sendJson<AiCapabilityResponse>('PUT', url(organizationId), input))!;
export const switchOffAi = (organizationId: string) => sendJson('DELETE', url(organizationId));

/** Phase 90: support cases translated both ways, or not. */
export const setSupportCases = async (organizationId: string, enabled: boolean) =>
  (await sendJson<AiCapabilityResponse>('PUT', `${url(organizationId)}/support`, { enabled }))!;

/** In words, who receives the text. */
export function receiverName(receiver: AiReceiver, t: TFunction): string {
  if (receiver.local) return t('ai.receiver.local');
  return receiver.provider === 'Anthropic' ? t('ai.receiver.claude', { host: receiver.host }) : receiver.host ?? '';
}
