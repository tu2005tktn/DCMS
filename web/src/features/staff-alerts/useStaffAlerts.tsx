import { Button, notification, Space } from 'antd';
import { useEffect, useRef, useState, type ReactNode } from 'react';
import { useNavigate } from 'react-router-dom';
import { api } from '../../services/api';
import { supportInboxApi } from '../support-inbox/supportInbox.api';
import { kindLabels } from '../support-inbox/types';
import { openVisitLabel, purposeLabels, type PageResult, type ReceptionOptions, type VisitResult } from '../reception/types';
import { subscribeStaffRealtime } from './staffRealtime';

export type StaffBadge = { count: number; label: string };

// Realtime `visitQueueChanged` triggers a re-read at once; this slower poll only covers missed hints.
const QUEUE_POLL_MS = 120_000;
const QUEUE_PAGE_SIZE = 100;

/**
 * Menu badges and toasts for new work in the staff workspace.
 *
 * Permission rules: each part runs only when the signed-in account holds the permission of the screen it points to,
 * and every count or detail is read through that screen's API, which checks the permission and branch scope again
 * (a doctor's queue holds only their own patients). Realtime events are only refresh hints.
 *  - Support inbox (`appointments.support.handle`): badge = requests that still need handling; toast for each new request.
 *  - Reception queue (`reception.read`): badge = patients waiting today; toast for each new arrival, only for staff who
 *    do not check patients in themselves (doctors), so the reception desk is not told about its own check-ins.
 *    Re-read on each `visitQueueChanged` hint, with a slow poll as fallback.
 */
export function useStaffAlerts(has: (permission: string) => boolean, accountId: number | undefined) {
  const [toastApi, holder] = notification.useNotification({ placement: 'bottomRight', stack: { threshold: 3 } });
  // Refs, not effect dependencies: navigate changes on every route change, which would restart the watchers.
  const routerNavigate = useNavigate();
  const navigateRef = useRef(routerNavigate);
  navigateRef.current = routerNavigate;
  const toastRef = useRef(toastApi);
  toastRef.current = toastApi;
  const navigate = (to: string) => navigateRef.current(to);
  const toast = {
    info: (config: Parameters<typeof toastApi.info>[0]) => toastRef.current.info(config),
    destroy: (key: string) => toastRef.current.destroy(key),
  };
  const [supportOpen, setSupportOpen] = useState<number>();
  const [queueWaiting, setQueueWaiting] = useState<number>();
  const canSupport = has('appointments.support.handle');
  const canQueue = has('reception.read');
  const canOpenVisit = has('examinations.read');
  const canOpenPatient = has('patients.read');

  useEffect(() => {
    if (!canSupport || !accountId) { setSupportOpen(undefined); return; }
    let active = true;
    let timer: number | undefined;
    const toasted = new Set<string>();
    const load = () => {
      supportInboxApi.listRequestsForStaff({ statuses: ['Pending', 'InReview'], page: 1, pageSize: 1 })
        .then(page => { if (active) setSupportOpen(page.total); })
        .catch(() => { if (active) setSupportOpen(undefined); });
    };
    load();
    const unsubscribe = subscribeStaffRealtime({
      onSupportUpdated: event => {
        if (timer !== undefined) window.clearTimeout(timer);
        timer = window.setTimeout(load, 300);
        if (event.action !== 'Created' || toasted.has(event.requestId)) return;
        toasted.add(event.requestId);
        // The detail endpoint checks permission and branch again; no toast when it refuses.
        supportInboxApi.getRequest(event.requestId).then(request => {
          if (!active) return;
          toast.info({
            key: `support:${request.id}`,
            message: 'Yêu cầu hỗ trợ mới',
            description: `${kindLabels[request.kind] ?? request.kind} · ${request.requester.name} · Lịch ${request.appointmentCode}`,
            duration: 10,
            btn: <Button type="primary" size="small" onClick={() => {
              toast.destroy(`support:${request.id}`);
              navigate('/support-inbox');
            }}>Mở hộp thư hỗ trợ</Button>,
          });
        }).catch(() => { /* not allowed or gone: badge still refreshes */ });
      },
      onRestored: load,
    });
    return () => {
      active = false;
      if (timer !== undefined) window.clearTimeout(timer);
      unsubscribe();
    };
  // navigate and toast are read through refs.
  }, [canSupport, accountId]);

  useEffect(() => {
    if (!canQueue || !accountId) { setQueueWaiting(undefined); return; }
    let active = true;
    let timer: number | undefined;
    let running = false;
    let again = false;
    let options: ReceptionOptions | null = null;
    let date = '';
    let seen: Set<string> | null = null;

    const queuePage = (branchId: number, page: number) => api<PageResult<VisitResult>>(`/api/reception/queue?${new URLSearchParams({
      branchId: String(branchId), date, status: 'Queued', page: String(page), pageSize: String(QUEUE_PAGE_SIZE),
    })}`);
    // The queue is ordered by arrival, so the newest arrivals are on the last page.
    const branchQueue = async (branchId: number) => {
      const first = await queuePage(branchId, 1);
      const last = Math.ceil(first.total / QUEUE_PAGE_SIZE);
      return last > 1 ? { ...first, items: [...first.items, ...(await queuePage(branchId, last)).items] } : first;
    };
    const announce = (visit: VisitResult, manyBranches: boolean) => {
      const key = `queue:${visit.visitId}`;
      const path = visit.openVisitPath;
      const canOpen = path.startsWith('/visits/') ? canOpenVisit : path.startsWith('/patients/') ? canOpenPatient : false;
      const go = (to: string) => { toast.destroy(key); navigate(to); };
      const details = [`${visit.patientName} (${visit.patientCode})`, purposeLabels[visit.purpose] ?? null,
        `BS ${visit.dentistName}`, manyBranches ? visit.branchName : null].filter(Boolean).join(' · ');
      const actions: ReactNode = <Space>
        <Button size="small" onClick={() => go('/reception?tab=queue')}>Xem hàng chờ</Button>
        {canOpen && <Button type="primary" size="small" onClick={() => go(path)}>{openVisitLabel(visit.purpose)}</Button>}
      </Space>;
      toast.info({ key, message: 'Bệnh nhân mới vào hàng chờ', description: details, duration: 15, btn: actions });
    };
    const schedule = (delay = QUEUE_POLL_MS) => {
      if (timer !== undefined) window.clearTimeout(timer);
      timer = window.setTimeout(() => { void poll(); }, delay);
    };
    const poll = async () => {
      if (!active) return;
      // A hint during a read may describe a change that read missed: read once more when it ends.
      if (running) { again = true; return; }
      if (document.visibilityState === 'hidden') { schedule(); return; }
      running = true; again = false;
      try {
        if (!options) { options = await api<ReceptionOptions>('/api/reception/options'); date = options.clinicDate; }
        const branches = options.calendar.branches;
        const pages = await Promise.all(branches.map(branch => branchQueue(branch.id)));
        if (!active) return;
        const clinicDate = pages[0]?.clinicDate ?? date;
        if (clinicDate !== date) {
          // A new clinic day began: read the new day's queue next, without announcing it as new arrivals.
          date = clinicDate; seen = null; schedule(0); return;
        }
        setQueueWaiting(pages.reduce((sum, page) => sum + page.total, 0));
        const items = pages.flatMap(page => page.items);
        if (seen && !options.canCheckIn)
          items.filter(visit => !seen!.has(visit.visitId)).forEach(visit => announce(visit, branches.length > 1));
        seen = new Set([...(seen ?? []), ...items.map(visit => visit.visitId)]);
        schedule();
      } catch {
        // Lost permission or branch, or the network failed: hide the badge and read the options again next time.
        if (active) { setQueueWaiting(undefined); options = null; seen = null; schedule(); }
      } finally {
        running = false;
        if (again && active) schedule(0);
      }
    };
    const onVisible = () => { if (document.visibilityState === 'visible') schedule(0); };
    document.addEventListener('visibilitychange', onVisible);
    // Several hints in a row (check-in, then start of examination) become one re-read.
    const unsubscribe = subscribeStaffRealtime({ onVisitQueueChanged: () => schedule(400), onRestored: () => schedule(0) });
    void poll();
    return () => {
      active = false;
      if (timer !== undefined) window.clearTimeout(timer);
      document.removeEventListener('visibilitychange', onVisible);
      unsubscribe();
    };
  // navigate and toast are read through refs.
  }, [canQueue, canOpenVisit, canOpenPatient, accountId]);

  const badges: Record<string, StaffBadge> = {};
  if (canSupport && supportOpen) badges['/support-inbox'] = { count: supportOpen, label: `${supportOpen} yêu cầu cần xử lý` };
  if (canQueue && queueWaiting) badges['/reception'] = { count: queueWaiting, label: `${queueWaiting} bệnh nhân đang chờ` };
  return { badges, holder };
}
