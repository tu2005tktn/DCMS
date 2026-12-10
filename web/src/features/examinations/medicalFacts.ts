import type { AllergySeverity, MedicalFact } from './types';

export type MedicalFactKey = 'medicalHistory' | 'allergies' | 'medications';

export const OTHER_OPTION = 'Khác';

export const MEDICAL_HISTORY_PRESETS = [
  'Tăng huyết áp',
  'Bệnh tim mạch / Van tim',
  'Rối loạn đông máu / Chảy máu kéo dài',
  'Đái tháo đường',
  'Bệnh tuyến giáp',
  'Bệnh gan (Viêm gan B/C)',
  'Bệnh thận mạn',
  'Hen phế quản / COPD',
  'Loãng xương',
  'Ung thư / Hóa–xạ trị đầu cổ',
  'Đang mang thai',
  'Đang cho con bú',
  'Hút thuốc lá',
];

export const ALLERGY_PRESETS = [
  'Penicillin / Amoxicillin',
  'Cephalosporin',
  'Sulfonamide',
  'Macrolide / Metronidazole',
  'NSAIDs (Ibuprofen, Aspirin...)',
  'Paracetamol',
  'Thuốc tê (Lidocaine / Articaine)',
  'Latex (găng tay cao su)',
  'Kim loại (Niken / Crom)',
  'Nhựa Acrylic / Eugenol / Iodine',
  'Thực phẩm / Phấn hoa',
];

export const MEDICATION_PRESETS = [
  'Chống đông / Kháng tiểu cầu (Aspirin, Clopidogrel, Warfarin, NOACs)',
  'Chống hủy xương / Loãng xương (Bisphosphonate, Denosumab)',
  'Corticoid kéo dài / Ức chế miễn dịch',
  'Thuốc tim mạch / Hạ huyết áp',
  'Thuốc đái tháo đường (Insulin, Metformin...)',
];

export const ALLERGY_SEVERITY_LABELS: Record<AllergySeverity, string> = {
  Mild: 'Nhẹ',
  Moderate: 'Trung bình',
  Severe: 'Nặng / Sốc phản vệ',
};

const NONE_DISPLAY_TEXT: Record<MedicalFactKey, string> = {
  medicalHistory: 'Không có bệnh sử đặc biệt',
  allergies: 'Không ghi nhận dị ứng (NKDA)',
  medications: 'Không dùng thuốc',
};

export function effectiveFactState(fact: MedicalFact | undefined): 'Unknown' | 'None' | 'Present' {
  if (!fact) return 'Unknown';
  if ((fact.items && fact.items.length > 0) || fact.detail?.trim() || fact.state === 'Present') return 'Present';
  if (fact.state === 'None') return 'None';
  return 'Unknown';
}

export function formatMedicalFact(fact: MedicalFact | undefined, kind: MedicalFactKey): string {
  const state = effectiveFactState(fact);
  if (state === 'None') return NONE_DISPLAY_TEXT[kind];
  if (state === 'Unknown') return 'Chưa ghi';

  const parts: string[] = [];
  if (kind === 'allergies' && fact?.severity) {
    parts.push(`Mức độ: ${ALLERGY_SEVERITY_LABELS[fact.severity]}`);
  }
  if (fact?.items && fact.items.length > 0) {
    const hasDetail = Boolean(fact.detail?.trim());
    const visibleItems = hasDetail ? fact.items.filter(item => item !== OTHER_OPTION) : fact.items;
    if (visibleItems.length > 0) parts.push(visibleItems.join(', '));
  }
  if (fact?.detail?.trim()) {
    parts.push(fact.detail.trim());
  }
  return parts.length > 0 ? parts.join(' — ') : 'Có ghi nhận';
}
