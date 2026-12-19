import * as signalR from '@microsoft/signalr';
import { readAccessToken } from '../../services/api';

const apiBase = (import.meta.env.VITE_API_BASE_URL ?? 'http://localhost:5080').replace(/\/$/, '');

export type SupportRequestUpdatedEvent = {
  requestId: string;
  appointmentId: string;
  branchId: number;
  status: string;
  version: number;
  action: string;
  updatedAt: string;
};

/** A visit was checked in, or its status or dentist changed (sent after commit, to staff who may read that queue). */
export type VisitQueueChangedEvent = {
  visitId: string;
  branchId: number;
  status: string;
  action: 'CheckedIn' | 'Updated';
};

export type RealtimeState = 'connecting' | 'connected' | 'reconnecting' | 'offline';

export type StaffRealtimeListener = {
  onSupportUpdated?: (event: SupportRequestUpdatedEvent) => void;
  onVisitQueueChanged?: (event: VisitQueueChangedEvent) => void;
  /** After a reconnect, events may have been missed: re-read through the API. */
  onRestored?: () => void;
  onState?: (state: RealtimeState) => void;
};

/*
 * One SignalR connection per tab for the whole staff workspace (menu badges, toasts, support inbox).
 * The server only adds a connection to the groups its account may see: `supportRequestUpdated` reaches
 * only staff who may handle support requests at that branch, `visitQueueChanged` only staff who may read that
 * queue (a doctor: only their own visits). Payloads are refresh hints, never shown as data:
 * listeners re-read through the permission-checked API.
 */
const listeners = new Set<StaffRealtimeListener>();
let connection: signalR.HubConnection | null = null;
let state: RealtimeState = 'offline';
let retryTimer: number | undefined;
let stopTimer: number | undefined;

function setState(next: RealtimeState) {
  state = next;
  for (const listener of listeners) listener.onState?.(next);
}

function each(call: (listener: StaffRealtimeListener) => void) {
  for (const listener of [...listeners]) {
    try { call(listener); } catch { /* one failing listener must not stop the others */ }
  }
}

function build(): signalR.HubConnection {
  const hub = new signalR.HubConnectionBuilder()
    .withUrl(`${apiBase}/hubs/notifications`, { accessTokenFactory: () => readAccessToken() ?? '' })
    .withAutomaticReconnect([0, 1_000, 5_000, 15_000, 30_000])
    .configureLogging(signalR.LogLevel.Warning)
    .build();
  hub.on('supportRequestUpdated', (event: SupportRequestUpdatedEvent) => each(l => l.onSupportUpdated?.(event)));
  hub.on('visitQueueChanged', (event: VisitQueueChangedEvent) => each(l => l.onVisitQueueChanged?.(event)));
  hub.onreconnecting(() => setState('reconnecting'));
  hub.onreconnected(() => {
    setState('connected');
    each(l => l.onRestored?.());
  });
  hub.onclose(() => {
    if (connection !== hub) return;
    setState('offline');
    retryTimer = window.setTimeout(() => { void start(); }, 15_000);
  });
  return hub;
}

async function start() {
  if (!connection || connection.state !== signalR.HubConnectionState.Disconnected) return;
  const hub = connection;
  setState('connecting');
  try {
    await hub.start();
    if (connection === hub) setState('connected');
  } catch {
    if (connection !== hub) return;
    setState('offline');
    retryTimer = window.setTimeout(() => { void start(); }, 5_000);
  }
}

function stop() {
  stopTimer = undefined;
  if (listeners.size > 0 || !connection) return;
  const hub = connection;
  connection = null;
  if (retryTimer !== undefined) window.clearTimeout(retryTimer);
  retryTimer = undefined;
  state = 'offline';
  void hub.stop();
}

export function subscribeStaffRealtime(listener: StaffRealtimeListener): () => void {
  listeners.add(listener);
  listener.onState?.(state);
  if (stopTimer !== undefined) { window.clearTimeout(stopTimer); stopTimer = undefined; }
  if (!connection) {
    connection = build();
    void start();
  }
  return () => {
    listeners.delete(listener);
    // Deferred so a component that re-mounts right away (route change, StrictMode) keeps the same connection.
    if (listeners.size === 0 && stopTimer === undefined) stopTimer = window.setTimeout(stop, 1_000);
  };
}
