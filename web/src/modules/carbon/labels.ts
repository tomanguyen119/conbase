import type { CalcStatus } from '../../types/carbon';

/** Scope colours: categorical slots 1–3 (blue, orange, aqua) – fixed per scope, never re-assigned by rank. */
export const SCOPE_COLOR: Record<number, string> = { 1: '#257de0', 2: '#f47230', 3: '#00b894' };
export const scopeLabel: Record<number, string> = { 1: 'Scope 1 – Trực tiếp', 2: 'Scope 2 – Điện mua', 3: 'Scope 3 – Chuỗi giá trị' };

export const calcStatusLabel: Record<CalcStatus, string> = {
  PENDING: 'Chờ tính', CALCULATED: 'Đã tính', MISSING_FACTOR: 'Thiếu hệ số', UNIT_MISMATCH: 'Sai đơn vị', MISSING_DATA: 'Thiếu dữ liệu',
};
export const calcStatusTone = (s: CalcStatus) => (s === 'CALCULATED' ? 'success' : s === 'PENDING' ? 'neutral' : 'warning') as 'success' | 'neutral' | 'warning';

export const activityTypeLabel: Record<string, string> = {
  MATERIAL: 'Vật liệu', FUEL: 'Nhiên liệu', ELECTRICITY: 'Điện', WATER: 'Nước', TRANSPORT: 'Vận chuyển thuê ngoài', WASTE: 'Chất thải',
  SUBCONTRACT: 'Nhà thầu phụ', EQUIPMENT_RENTAL: 'Thiết bị thuê', OTHER: 'Khác',
};

export const sourceTypeLabel: Record<string, string> = {
  MANUAL: 'Nhập tay', STOCK_ISSUE: 'Phiếu xuất kho', STOCK_RETURN: 'Phiếu trả lại kho', EQUIPMENT_USAGE: 'Nhật ký thiết bị', DIRECT_DELIVERY: 'Giao thẳng công trình (hóa đơn theo đơn hàng)',
};

export const scopeHints: Record<string, { code: string; name: string }[]> = {
  FUEL: [{ code: '', name: 'Máy móc, xe công trình sở hữu (Scope 1)' }, { code: 'STATIONARY', name: 'Máy phát điện, thiết bị đốt cố định (Scope 1)' },
    { code: 'RENTED', name: 'Thiết bị thuê do bên cho thuê vận hành (Scope 3)' }],
  ELECTRICITY: [{ code: '', name: 'Điện công trường (Scope 2)' }, { code: 'OFFICE', name: 'Điện văn phòng dự án (Scope 2)' }],
};

const kg = new Intl.NumberFormat('vi-VN', { maximumFractionDigits: 2 });
const num = new Intl.NumberFormat('vi-VN', { maximumFractionDigits: 4 });

/** Emission in kg CO2e, shown in tonnes from 1 000 kg. Null means "not calculated" – never shown as 0. */
export function fmtCo2(v: number | null | undefined): string {
  if (v == null) return 'Chưa tính';
  return Math.abs(v) >= 1000 ? `${kg.format(v / 1000)} t CO2e` : `${kg.format(v)} kg CO2e`;
}
export const fmtQty = (v: number | null | undefined) => (v == null ? '—' : num.format(v));
export const fmtTonnes = (v: number | null | undefined) => (v == null ? '—' : kg.format(v / 1000));
