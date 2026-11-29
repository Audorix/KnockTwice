import type { UpdateWidgetRequest, VisitorSessionResponse, WidgetResponse, WidgetSecretResponse } from '../../shared/api/contracts';
import { getJson, sendJson } from '../../shared/api/httpClient';

/** Typed calls to /api/v1/organizations/{id}/widgets (owners and administrators). */

const base = (organizationId: string) => `/api/v1/organizations/${encodeURIComponent(organizationId)}/widgets`;

export async function listWidgets(organizationId: string): Promise<WidgetResponse[]> {
  return (await getJson<WidgetResponse[]>(base(organizationId))).body ?? [];
}

export async function createWidget(organizationId: string, name: string): Promise<WidgetSecretResponse> {
  return (await sendJson<WidgetSecretResponse>('POST', base(organizationId), { name }))!;
}

export async function updateWidget(organizationId: string, widgetId: string, changes: UpdateWidgetRequest): Promise<WidgetResponse> {
  return (await sendJson<WidgetResponse>('PUT', `${base(organizationId)}/${encodeURIComponent(widgetId)}`, changes))!;
}

export async function getWidget(organizationId: string, widgetId: string): Promise<WidgetResponse> {
  return (await getJson<WidgetResponse>(`${base(organizationId)}/${encodeURIComponent(widgetId)}`)).body!;
}

/** Phase 57: a test visitor session for trying the widget here (the widget must be on). */
export async function startTestSession(organizationId: string, widgetId: string, language: string): Promise<VisitorSessionResponse> {
  return (await sendJson<VisitorSessionResponse>('POST', `${base(organizationId)}/${encodeURIComponent(widgetId)}/test-session`, { language }))!;
}

/** Ends a test visitor session (best effort; it also expires on its own). */
export async function endTestSession(token: string): Promise<void> {
  await fetch('/api/v1/widget/visitor/session', { method: 'DELETE', headers: { Authorization: `Bearer ${token}` }, credentials: 'omit' }).catch(() => undefined);
}

export async function rotateSecret(organizationId: string, widgetId: string): Promise<WidgetSecretResponse> {
  return (await sendJson<WidgetSecretResponse>('POST', `${base(organizationId)}/${encodeURIComponent(widgetId)}/secret`))!;
}

/** The snippet a website adds to embed the widget (the loader is served by this installation). */
export function embedSnippet(origin: string, widgetId: string): string {
  return `<script src="${origin}/widget.js" data-widget-id="${widgetId}" async></script>`;
}
