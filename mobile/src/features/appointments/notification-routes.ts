import type { Href } from 'expo-router';

/**
 * Maps backend notification deepLink values to valid Expo Router paths in `mobile/src/app/`.
 * Supports all patient notifications from PatientNotificationProjection & Appointment notifications:
 * - /medical-records/{dossierId}  -> /(account)/medical-records/[dossierId]
 * - /visit-results/{visitId}      -> /(account)/visit-results/[visitId]
 * - /prescriptions/{id}           -> /(account)/prescriptions/[id]
 * - /appointments/{id}            -> /(home)/appointments/[id]
 * - /appointments                 -> /(account)/appointments
 * - /prescriptions                -> /(account)/prescriptions
 * - /book-appointment             -> /book-appointment
 */
export function mobileRouteFor(deepLink: string | null | undefined): Href | null {
  if (!deepLink || !deepLink.startsWith('/')) return null;
  if (deepLink === '/appointments') return '/(account)/appointments';
  if (deepLink === '/prescriptions') return '/(account)/prescriptions';
  if (deepLink === '/medical-records') return '/(account)/medical-records';
  if (deepLink === '/visit-results') return '/(account)/visit-results';
  if (deepLink === '/book-appointment') return '/book-appointment';

  const parts = deepLink.split('/').filter(Boolean);
  if (parts.length !== 2) return null;
  const [kind, rawId] = parts;
  const id = decodeURIComponent(rawId);
  if (!id) return null;

  switch (kind) {
    case 'medical-records':
      return { pathname: '/(account)/medical-records/[dossierId]', params: { dossierId: id } };
    case 'visit-results':
      return { pathname: '/(account)/visit-results/[visitId]', params: { visitId: id } };
    case 'prescriptions':
      return { pathname: '/(account)/prescriptions/[id]', params: { id } };
    case 'appointments':
      return { pathname: '/(home)/appointments/[id]', params: { id } };
    default:
      return null;
  }
}

export function formatNotificationTime(iso: string): string {
  const date = new Date(iso);
  if (Number.isNaN(date.getTime())) return iso;
  try {
    return new Intl.DateTimeFormat('vi-VN', {
      timeZone: 'Asia/Ho_Chi_Minh',
      hour: '2-digit',
      minute: '2-digit',
      day: '2-digit',
      month: '2-digit',
      year: 'numeric',
      hour12: false,
    }).format(date);
  } catch {
    return date.toLocaleString('vi-VN', {
      hour: '2-digit',
      minute: '2-digit',
      day: '2-digit',
      month: '2-digit',
      year: 'numeric',
    });
  }
}
