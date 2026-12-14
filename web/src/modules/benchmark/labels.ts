import type { Tone } from '../../design-system/Badge';
import type { MetricGroup, Position } from '../../types/benchmark';
import { fmtMoney, fmtNumber, fmtPercent } from '../../utils/format';

export const groupLabel: Record<MetricGroup, string> = {
  COST: 'A. Chi phí', SCHEDULE: 'B. Tiến độ', PRODUCTIVITY: 'C. Năng suất', QUALITY: 'D. Chất lượng', FINANCIAL: 'E. Tài chính', SUPPLIER: 'F. Nhà cung cấp',
};
export const groupOrder: MetricGroup[] = ['COST', 'SCHEDULE', 'PRODUCTIVITY', 'QUALITY', 'FINANCIAL', 'SUPPLIER'];

export const positionLabel: Record<Position, { label: string; tone: Tone }> = {
  BETTER: { label: 'Tốt hơn nhóm', tone: 'success' }, WORSE: { label: 'Kém hơn nhóm', tone: 'danger' }, TYPICAL: { label: 'Trong khoảng điển hình', tone: 'info' },
  LOW: { label: 'Thấp hơn nhóm', tone: 'neutral' }, HIGH: { label: 'Cao hơn nhóm', tone: 'neutral' },
};
export const directionLabel = { LOWER_BETTER: 'Càng thấp càng tốt', HIGHER_BETTER: 'Càng cao càng tốt', NEUTRAL: 'Không đánh giá tốt/xấu' } as const;

export const pricingLabel: Record<string, string> = { LUMP_SUM: 'Trọn gói', UNIT_PRICE: 'Đơn giá cố định / điều chỉnh', COST_PLUS: 'Chi phí cộng phí', MIXED: 'Hỗn hợp' };
export const consentLabel: Record<string, { label: string; tone: Tone }> = {
  GRANTED: { label: 'Đồng ý chia sẻ', tone: 'success' }, REVOKED: { label: 'Đã thu hồi / từ chối', tone: 'warning' }, NOT_DECIDED: { label: 'Chưa quyết định (không chia sẻ)', tone: 'neutral' },
};
export const industryTone: Record<string, Tone> = { OK: 'success', INSUFFICIENT: 'warning', NO_CONSENT: 'neutral', DISABLED: 'neutral', NOT_COMPARABLE: 'warning' };
export const triggerLabel: Record<string, string> = { MANUAL: 'Tính thủ công', SCHEDULED: 'Lịch tự động' };

/** Formats a metric value by its unit; a value is never invented (null → “—”). */
export function fmtValue(v: number | null | undefined, unit: string): string {
  if (v == null) return '—';
  if (unit === 'VND') return fmtMoney(v);
  if (unit === '%') return fmtPercent(v);
  if (unit.startsWith('VND/')) return `${fmtNumber(Math.round(v))} ₫/${unit.slice(4)}`;
  return `${dec.format(v)} ${unit}`;
}
const dec = new Intl.NumberFormat('vi-VN', { maximumFractionDigits: 2 });
