import { HubConnectionBuilder, HubConnectionState, LogLevel, type HubConnection } from '@microsoft/signalr';
import type { ConversationEntryResponse, ReactionChangedEvent } from '@contracts';

export type RealtimeStatus = 'connecting' | 'connected' | 'reconnecting' | 'disconnected';
export type MessageEventType = 'MessageCreated' | 'MessageUpdated' | 'MessageDeleted';

export interface MessageEvent {
  eventId: string;
  conversationId: string;
  entry: ConversationEntryResponse;
}

export interface ConversationUpdatedEvent {
  conversationId: string;
  change: string;
  lastSequence: number;
}

/** The subset of HubConnection used here, so tests can supply a fake. */
export type HubLike = Pick<HubConnection, 'start' | 'stop' | 'on' | 'invoke' | 'onreconnecting' | 'onreconnected' | 'onclose' | 'state'>;

/**
 * The `/hubs/chat` SignalR contract as the web app uses it. The platform's cookie store carries
 * the session on the negotiate request and the WebSocket. Native apps send no Origin header,
 * which the hub accepts. After a reconnect the screens reload what they show.
 */
export class Realtime {
  private hub: HubLike | null = null;
  private readonly joined = new Set<string>();
  private readonly seen = new Set<string>();
  private readonly messageListeners = new Set<(type: MessageEventType, event: MessageEvent) => void>();
  private readonly reactionListeners = new Set<(event: ReactionChangedEvent) => void>();
  private readonly conversationListeners = new Set<(event: ConversationUpdatedEvent) => void>();
  private readonly contactsListeners = new Set<() => void>();
  private readonly statusListeners = new Set<(status: RealtimeStatus) => void>();
  private readonly reconnectListeners = new Set<() => void>();
  status: RealtimeStatus = 'disconnected';
  private paused = false;

  constructor(
    private readonly baseUrl: string,
    private readonly factory: (url: string) => HubLike = (url) =>
      new HubConnectionBuilder()
        .withUrl(url, { withCredentials: true })
        .withAutomaticReconnect([0, 2000, 5000, 10000, 20000, 30000])
        .configureLogging(LogLevel.Warning)
        .build(),
  ) {}

  onMessage(listener: (type: MessageEventType, event: MessageEvent) => void): () => void {
    this.messageListeners.add(listener);
    return () => this.messageListeners.delete(listener);
  }

  /** Reactions arrive with a version: the screens keep the highest one. */
  onReaction(listener: (event: ReactionChangedEvent) => void): () => void {
    this.reactionListeners.add(listener);
    return () => this.reactionListeners.delete(listener);
  }

  onConversationUpdated(listener: (event: ConversationUpdatedEvent) => void): () => void {
    this.conversationListeners.add(listener);
    return () => this.conversationListeners.delete(listener);
  }

  /** Phase 130: your contacts or contact requests changed. */
  onContactsChanged(listener: () => void): () => void {
    this.contactsListeners.add(listener);
    return () => this.contactsListeners.delete(listener);
  }

  onStatus(listener: (status: RealtimeStatus) => void): () => void {
    this.statusListeners.add(listener);
    return () => this.statusListeners.delete(listener);
  }

  onReconnected(listener: () => void): () => void {
    this.reconnectListeners.add(listener);
    return () => this.reconnectListeners.delete(listener);
  }

  async start(): Promise<void> {
    if (this.hub) return;
    const hub = this.factory(`${this.baseUrl}/hubs/chat`);
    this.hub = hub;
    for (const type of ['MessageCreated', 'MessageUpdated', 'MessageDeleted'] as const) {
      hub.on(type, (event: MessageEvent) => {
        if (this.seen.has(event.eventId)) return;
        this.seen.add(event.eventId);
        if (this.seen.size > 2000) this.seen.clear();
        this.messageListeners.forEach((l) => l(type, event));
      });
    }
    hub.on('ReactionChanged', (event: ReactionChangedEvent) => this.reactionListeners.forEach((l) => l(event)));
    hub.on('ConversationUpdated', (event: ConversationUpdatedEvent) => this.conversationListeners.forEach((l) => l(event)));
    hub.on('ContactsChanged', () => this.contactsListeners.forEach((l) => l()));
    hub.onreconnecting(() => this.setStatus('reconnecting'));
    hub.onreconnected(async () => {
      this.setStatus('connected');
      await this.rejoin();
      this.reconnectListeners.forEach((l) => l());
    });
    hub.onclose(() => this.setStatus('disconnected'));
    this.setStatus('connecting');
    try {
      await hub.start();
      this.setStatus('connected');
      await this.rejoin();
    } catch {
      this.setStatus('disconnected');
    }
  }

  async stop(): Promise<void> {
    const hub = this.hub;
    this.hub = null;
    this.paused = false;
    this.joined.clear();
    if (hub) await hub.stop().catch(() => undefined);
    this.setStatus('disconnected');
  }

  /**
   * The app went to the background: the connection closes, so the server counts the person as
   * away and sends push notifications (Phase 74). Joined conversations are kept for {@link resume}.
   */
  async pause(): Promise<void> {
    if (!this.hub) return;
    const hub = this.hub;
    this.hub = null;
    this.paused = true;
    await hub.stop().catch(() => undefined);
    this.setStatus('disconnected');
  }

  /** Back in the foreground: connects again, and the screens reload what they show. */
  async resume(): Promise<void> {
    if (!this.paused) return;
    this.paused = false;
    await this.start();
    if (this.status === 'connected') this.reconnectListeners.forEach((l) => l());
  }

  async join(conversationId: string): Promise<void> {
    this.joined.add(conversationId);
    if (this.hub?.state === HubConnectionState.Connected) await this.hub.invoke('JoinConversation', conversationId).catch(() => undefined);
  }

  async leave(conversationId: string): Promise<void> {
    this.joined.delete(conversationId);
    if (this.hub?.state === HubConnectionState.Connected) await this.hub.invoke('LeaveConversation', conversationId).catch(() => undefined);
  }

  private async rejoin(): Promise<void> {
    for (const id of this.joined) await this.hub?.invoke('JoinConversation', id).catch(() => undefined);
  }

  private setStatus(status: RealtimeStatus): void {
    this.status = status;
    this.statusListeners.forEach((l) => l(status));
  }
}
