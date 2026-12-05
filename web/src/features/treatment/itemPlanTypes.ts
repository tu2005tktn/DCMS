export const itemPlanApi = '/api/treatment-templates/item-plans';
// A sample plan row is generic: date, teeth, dentist and assistant are chosen on the patient's sheet after applying it.
export type ItemPlanRow = { id: string; position: number; serviceId: number; serviceName: string;
  estimatedMinutes: number | null; note: string | null; costVnd: number };
export type ItemPlan = { id: string; branchId: number; name: string; version: number; itemCount: number; totalCostVnd: number; items: ItemPlanRow[] };
export type ItemPlanPage = { items: Omit<ItemPlan, 'items'>[]; total: number; page: number; pageSize: number };
export type ItemPlanOptions = { services: { id: number; name: string; referenceUnitPriceVnd: number | null }[] };
export type ItemPlanInput = { serviceId: number; estimatedMinutes: number | null; note: string | null; costVnd: number };
export const planMoney = (value: number) => new Intl.NumberFormat('vi-VN', { style: 'currency', currency: 'VND', maximumFractionDigits: 0 }).format(value);
