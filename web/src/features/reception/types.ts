import type { AppointmentOptions, AppointmentStatus } from '../appointments/types';

export const purposeLabels: Record<string, string> = {
  InitialExamination: 'Khám mới', TreatmentContinuation: 'Điều trị tiếp',
  PostoperativeOrWarrantyReview: 'Kiểm tra sau điều trị / bảo hành', PeriodicOrNewProblem: 'Tái khám định kỳ / vấn đề khác',
};
export const visitLabels: Record<string, string> = { Queued: 'Chờ khám', InProgress: 'Đang khám', ExaminationConfirmed: 'Đã xác nhận phiếu khám', Completed: 'Hoàn tất', Cancelled: 'Đã hủy' };
export function visitStatusLabel(status: string, purpose?: string | null) {
  if (purpose === 'TreatmentContinuation') {
    if (status === 'Queued') return 'Chờ điều trị';
    if (status === 'InProgress') return 'Đang điều trị';
  }
  return visitLabels[status] ?? status;
}
export function openVisitLabel(purpose?: string | null) {
  return purpose === 'TreatmentContinuation' ? 'Mở phiếu điều trị' : 'Mở lượt khám';
}
export type ReceptionOptions = { calendar: AppointmentOptions; canCheckIn: boolean; clinicDate: string; serverNow: string };
export type PageResult<T> = { items: T[]; total: number; page: number; pageSize: number; clinicDate: string; serverNow: string };
export type ReceptionAppointment = {
  appointmentId: string; code: string; branchId: number; branchName: string; dentistId: number; dentistName: string;
  chairId: number; chairName: string; startAt: string; endAt: string;
  status: AppointmentStatus; version: number; patientId: number | null; patientCode: string | null; patientName: string | null;
  bookerName: string; bookerPhone: string | null; bookerEmail: string | null; attendeeName: string; attendeeBirthDate: string | null;
  attendeeRelation: string; visitId: string | null; canCheckIn: boolean; ineligibleReason: string | null; canUndoNoShow?: boolean;
  kind?: string; dossierId?: string | null; visitPurpose?: string | null; openVisitPath?: string | null;
};
export type VisitResult = {
  visitId: string; patientId: number; patientCode: string; patientName: string; appointmentId: string; appointmentCode: string;
  branchId: number; branchName: string; dentistId: number; dentistName: string; chairId: number;
  appointmentAt: string; arrivalAt: string; status: string; appointmentStatus: string;
  visitVersion: number; appointmentVersion: number; purpose: string; note: string | null; arrivalReason: string | null;
  waitingMinutes: number; replayed: boolean; openVisitPath: string;
};
export type ReceptionDetail = { appointment: ReceptionAppointment; visit: VisitResult | null; clinicDate: string; serverNow: string; canBackdate: boolean };
export function arrivalClock(value: string) { return new Date(value).toLocaleString('vi-VN', { timeZone: 'Asia/Ho_Chi_Minh' }); }
