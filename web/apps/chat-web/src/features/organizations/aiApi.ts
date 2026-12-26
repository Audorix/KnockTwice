import type { TFunction } from 'i18next';
import type { AiCapabilityResponse, AiReceiver, SpeechTrial } from '../../shared/api/contracts';
import { getJson, sendJson, uploadFile } from '../../shared/api/httpClient';

export type AiCapability = AiCapabilityResponse['capability'];

/** Phase 88: the organization's AI provider for translating messages, and (Phase 91) for speech-to-text. */
const url = (organizationId: string, capability: AiCapability) => `/api/v1/organizations/${encodeURIComponent(organizationId)}/ai/${capability}`;

export interface AiInput {
  source: 'own' | 'shared';
  provider?: 'OpenAICompatible' | 'Anthropic';
  endpoint?: string;
  model?: string;
  /** Only when it is new. */
  key?: string;
  monthlyTokenLimit?: number;
  /** For speech. */
  monthlyMinuteLimit?: number;
}

export const getAi = async (organizationId: string, capability: AiCapability) => (await getJson<AiCapabilityResponse>(url(organizationId, capability))).body!;
export const saveAi = async (organizationId: string, capability: AiCapability, input: AiInput) => (await sendJson<AiCapabilityResponse>('PUT', url(organizationId, capability), input))!;
export const switchOffAi = (organizationId: string, capability: AiCapability) => sendJson('DELETE', url(organizationId, capability));

/** Phase 90: support cases translated both ways, or not. */
export const setSupportCases = async (organizationId: string, enabled: boolean) =>
  (await sendJson<AiCapabilityResponse>('PUT', `${url(organizationId, 'translation')}/support`, { enabled }))!;

/** Phase 92: members may have voice notes turned into text, or not. */
export const setVoiceNotes = async (organizationId: string, allowed: boolean) =>
  (await sendJson<AiCapabilityResponse>('PUT', `${url(organizationId, 'speech')}/voice-notes`, { allowed }))!;

/** Phase 91: an owner's own try-out of speech-to-text. */
const trialUrl = (organizationId: string) => `${url(organizationId, 'speech')}/trial`;
export const getTrial = async (organizationId: string) => (await getJson<SpeechTrial>(trialUrl(organizationId))).body!.trial;
export const startTrial = async (organizationId: string, recording: File) => (await uploadFile<SpeechTrial>(trialUrl(organizationId), recording, recording.name)).trial;
export const changeTrial = async (organizationId: string, jobId: string, action: 'cancel' | 'retry') =>
  (await sendJson<SpeechTrial>('POST', `${trialUrl(organizationId)}/${jobId}/${action}`))!.trial;
export const removeTrial = (organizationId: string) => sendJson('DELETE', trialUrl(organizationId));

/** In words, who receives the text. */
export function receiverName(receiver: AiReceiver, t: TFunction): string {
  if (receiver.local) return t('ai.receiver.local');
  return receiver.provider === 'Anthropic' ? t('ai.receiver.claude', { host: receiver.host }) : receiver.host ?? '';
}
