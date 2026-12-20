export type SheetContext = {
  services: { id: number; branchId: number; name: string; unit: string; referenceUnitPriceVnd: number | null; priceVersion: number }[];
  members: { id: number; name: string; canDentist: boolean }[];
  visits: { id: string; version: number; arrivalAt: string; dentistId: number }[];
  allowedActions: string[];
  // Today's treatment-continuation visit for the signed-in dentist and the new-problem examination opened from it.
  session?: { visitId: string; newProblemVisitId: string | null; newProblemStatus: string | null } | null;
};
export type SheetActivity = {
  id: string; dossierId: string; itemId: string | null; planVersion: number | null;
  serviceId: number; region: string | null; unit: string; quantity: number; performedAt: string;
  performerId: number; outcome: string; version: number; priceSnapshotVnd: number;
  sheetVersion?: number; sheetDeleted?: boolean; sheetDiscountType?: string; sheetDiscountValue?: number; sheetDiscountReason?: string; serviceNameSnapshot?: string; labWorkSnapshot?: string; feeStatus: string; discountSnapshotVnd: number; assistantId?: number;
};
export type ActivityPage = { items: SheetActivity[]; total: number; page: number; pageSize: number };

export function isFdi(value: string) {
  const n = Number(value), quadrant = Math.floor(n / 10), position = n % 10;
  return /^\d{2}$/.test(value) && ((quadrant >= 1 && quadrant <= 4 && position >= 1 && position <= 8)
    || (quadrant >= 5 && quadrant <= 8 && position >= 1 && position <= 5));
}
