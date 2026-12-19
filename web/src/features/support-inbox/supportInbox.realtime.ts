import { subscribeStaffRealtime, type RealtimeState, type SupportRequestUpdatedEvent } from '../staff-alerts/staffRealtime';

export type { RealtimeState, SupportRequestUpdatedEvent };

/**
 * Subscribe to branch-scoped support invalidation events.
 * The payload is deliberately not used as authoritative UI state: callers refetch through
 * the permission-checked API, and duplicate events are coalesced into one refresh.
 * Uses the workspace's shared connection (see staffRealtime.ts).
 */
export function subscribeSupportInbox(
  onUpdate: (event: SupportRequestUpdatedEvent) => void,
  onRestored: () => void,
  onState: (state: RealtimeState) => void,
): () => void {
  let disposed = false;
  let refreshTimer: number | undefined;
  let queuedEvent: SupportRequestUpdatedEvent | undefined;
  const latestVersion = new Map<string, number>();

  const flush = () => {
    refreshTimer = undefined;
    if (!disposed && queuedEvent) onUpdate(queuedEvent);
    queuedEvent = undefined;
  };

  const unsubscribe = subscribeStaffRealtime({
    onSupportUpdated: event => {
      const seen = latestVersion.get(event.requestId) ?? 0;
      if (event.version <= seen) return;
      latestVersion.set(event.requestId, event.version);
      queuedEvent = event;
      if (refreshTimer !== undefined) window.clearTimeout(refreshTimer);
      refreshTimer = window.setTimeout(flush, 150);
    },
    onRestored: () => { if (!disposed) onRestored(); },
    onState: state => { if (!disposed) onState(state); },
  });

  return () => {
    disposed = true;
    if (refreshTimer !== undefined) window.clearTimeout(refreshTimer);
    unsubscribe();
  };
}
