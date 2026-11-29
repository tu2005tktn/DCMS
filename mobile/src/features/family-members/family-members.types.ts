// Contracts: docs/specs/CUSTOMER-FAMILY-MEMBERS.md and FAMILY-DELEGATED-RECORD-ACCESS.vi.md. Mobile screens: MOBILE-FAMILY-MEMBERS.vi.md.
import type { OwnTreatmentSummaryItem } from '../medical-records/medical-records.types';
import type { OwnExaminationResult, OwnInvestigation } from '../visit-results/visit-results.types';

export type Gender = 'MALE' | 'FEMALE' | 'OTHER';
export type Relationship = 'Father' | 'Mother' | 'Spouse' | 'Child' | 'Sibling' | 'Grandparent' | 'Other';
export type FamilyMember = {
  id: string; fullName: string; relationship: Relationship; birthDate: string | null; version: number;
  gender: Gender | null; contactPhone: string | null;
};
export type Page<T> = { items: T[]; total: number; page: number; pageSize: number };
export type SaveFamilyMember = {
  fullName: string; relationship: Relationship; birthDate: string | null; gender: Gender; contactPhone: string;
};

export type AccessStatus = 'Pending' | 'Verified' | 'Rejected' | 'Revoked' | 'Withdrawn' | 'Expired';
export type Scope = 'Examinations' | 'Treatment' | 'Prescriptions' | 'Documents';
export type FamilyAccess = {
  id: string; familyMemberId: string; code: string; status: AccessStatus; fullName: string; birthDate: string | null;
  patientCode: string | null; matchingInformation: string | null; requestedAt: string; decidedAt: string | null;
  expiresAt: string | null; scopes: Scope[]; publicNote: string | null; version: number;
};
export type AccessOverview = { current: FamilyAccess | null; history: FamilyAccess[]; canRequest: boolean };
export type RecordHeader = { patientCode: string; fullName: string; birthDate: string | null; branchName: string; scopes: Scope[]; expiresAt: string;
  gender: string | null; phone: string | null; address: string | null; guardianName: string | null; guardianRelationship: string | null; guardianPhone: string | null };

export type FamilyAppointment = { code: string; startAt: string; endAt: string; status: string; branchName: string; dentistName: string };
export type FamilyExamination = Omit<OwnExaminationResult, 'version'> & {
  visitId: string; arrivalAt: string; dentistName: string; branchName: string; visitStatus: string; investigations: OwnInvestigation[];
};
export type FamilyTreatment = { id: string; code: string; diagnosis: string; state: string; startedOn: string;
  items: { serviceName: string; region: string | null; progress: string; quantity: number; unit: string }[];
  performedItems: OwnTreatmentSummaryItem['performedItems']; payments: OwnTreatmentSummaryItem['payments']; advanceBalanceVnd: number };
export type FamilyMedicine = { medicineName: string; strength: string | null; unit: string; quantity: number; instructions: string };
export type FamilyPrescription = { id: string; prescribedOn: string; prescriberName: string; diagnosis: string | null; advice: string | null; items: FamilyMedicine[] };
export type FamilyDocument = { id: string; fileName: string; contentType: string; sizeBytes: number; documentType: string; sourceDate: string };

export const relationships: { value: Relationship; label: string }[] = [
  { value: 'Father', label: 'Bố' }, { value: 'Mother', label: 'Mẹ' }, { value: 'Spouse', label: 'Vợ/Chồng' },
  { value: 'Child', label: 'Con' }, { value: 'Sibling', label: 'Anh/Chị/Em' }, { value: 'Grandparent', label: 'Ông/Bà' }, { value: 'Other', label: 'Khác' },
];
export const relationshipLabel = (value: string) => relationships.find(x => x.value === value)?.label ?? value;
export const genderLabels: Record<Gender, string> = { MALE: 'Nam', FEMALE: 'Nữ', OTHER: 'Khác' };
export const notProvided = 'Chưa cung cấp';
export const displayDate = (iso: string | null) => iso ? iso.split('-').reverse().join('/') : notProvided;

export const accessLabels: Record<AccessStatus, string> = {
  Pending: 'Chờ phòng khám xác minh', Verified: 'Đã được cấp quyền', Rejected: 'Bị từ chối',
  Revoked: 'Đã thu hồi', Withdrawn: 'Đã rút yêu cầu', Expired: 'Đã hết hạn',
};
export const scopeLabels: Record<Scope, string> = { Examinations: 'Lịch sử khám', Treatment: 'Điều trị & Thanh toán', Prescriptions: 'Đơn thuốc', Documents: 'Ảnh và tài liệu' };
export const dossierStateLabel = (state: string) => state === 'Open' ? 'Đang điều trị' : state === 'Cancelled' ? 'Đã hủy' : 'Đã kết thúc';
export const appointmentLabels: Record<string, string> = { Confirmed: 'Đã đặt', CheckedIn: 'Đã đến khám', Queued: 'Chờ khám', ExaminationConfirmed: 'Đã xác nhận phiếu khám', InProgress: 'Đang khám', Completed: 'Đã hoàn thành', Cancelled: 'Đã hủy', NoShow: 'Không đến' };
