/**
 * S26 — Notification DTOs (contract-first).
 *
 * Shape response của `/api/notifications` (backend `NotificationDto`, `ListNotificationsResult`).
 *
 * Traceability:
 *   - S26: notification list của account hiện tại, deep link có kiểm quyền lại.
 *   - UC-05/06; GBR-007/012-015/031/073/075/077/078/081/123; MSG26-38/94/111/144; AT16.
 */

// ============================================================================
// Domain enums
// ============================================================================

/** Loại notification — KHÔNG chứa chẩn đoán (GBR-081). */
export type NotificationKind =
  | 'AppointmentBooked'
  | 'AppointmentRescheduled'
  | 'AppointmentCancelled'
  | 'ReminderUpcoming'
  | 'SupportRequestCreated'
  | 'SupportRequestUpdate'
  | 'NoShow'
  | 'ScheduleReduced'
  | 'FollowUpBookingRequested'
  | 'MedicalRecordUpdated'
  | 'PrescriptionReady'
  | 'TreatmentUpdated'
  | 'PaymentRecorded';

/** Kênh dispatch. In-app authoritative; external tuỳ adapter/cấu hình. */
export type NotificationChannel = 'InApp' | 'Email' | 'Push' | 'Sms';

/** Trạng thái dispatch (theo dõi retry max 3 lần, backoff 1/5/15p). */
export type DispatchStatus =
  | 'Pending'
  | 'Sent'
  | 'Delivered'
  | 'Failed'
  | 'Retrying';

// ============================================================================
// DTOs
// ============================================================================

/** Một attempt gửi qua một channel. */
export interface NotificationAttemptDto {
  channel: NotificationChannel;
  status: DispatchStatus;
  attemptCount: number;
  lastAttemptAt: string | null;
  nextRetryAt: string | null;
  errorMessage: string | null;
}

/** Notification DTO (response shape chốt giữa mobile ↔ backend TV5). */
export interface NotificationDto {
  id: string;
  accountId: number | null;
  kind: NotificationKind;
  title: string;
  body: string;
  createdAt: string;
  readAt: string | null;
  appointmentId: string | null;
  requestId: string | null;
  deepLink: string | null;
  attempts: NotificationAttemptDto[];
  hasExternalFailure: boolean;
  dedupeKey: string;
}

// ============================================================================
// Query parameters / response envelopes
// ============================================================================

/** Query cho listForAccount. */
export interface ListNotificationsQuery {
  unreadOnly?: boolean;
  limit?: number;     // server clamp 1..100
  cursor?: string;    // pagination cursor (optional, dự phòng)
}

/** Page response — server trả về items + nextCursor. */
export interface ListNotificationsResult {
  items: NotificationDto[];
  nextCursor: string | null;
}

/** Mark-as-read request. */
export interface MarkReadRequest {
  notificationIds: string[];   // tối đa 100 theo tiêu chí nghiệm thu
  expectedAccountId: number;   // chống đánh dấu nhầm
}

/** Mark-as-read response. */
export interface MarkReadResult {
  marked: string[];            // ids đã mark thành công
  skipped: string[];           // ids không thuộc account / không tồn tại
}

/** Deep link permission check. */
export interface CheckDeepLinkRequest {
  deepLink: string;
}
export interface CheckDeepLinkResult {
  allowed: boolean;
  reason?: string;
}

/** Count unread cho badge. */
export interface UnreadCountResult {
  count: number;
}
