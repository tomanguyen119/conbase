import type { AdjustmentType, CashflowAdjustment, CashflowPeriod, DataType } from '../../types/cashflow';

export const dataTypeLabel: Record<DataType, { label: string; hint: string; tone: 'success' | 'info' | 'warning' | 'neutral' }> = {
  ACTUAL: { label: 'Thực tế', hint: 'Đã ghi sổ: số dư ngân hàng, công nợ, lệnh chi đã lập', tone: 'success' },
  USER_CONFIRMED: { label: 'Đã xác nhận', hint: 'Do người nhập/duyệt: kế hoạch chi tuần đã duyệt, khoản dự kiến', tone: 'info' },
  FORECAST: { label: 'Dự báo', hint: 'Suy ra theo quy tắc từ hợp đồng, tiến độ, đơn hàng, ngân sách – không phải số thực tế', tone: 'warning' },
  SCENARIO: { label: 'Kịch bản', hint: 'Giả định của kịch bản đang xem – không ghi vào sổ', tone: 'neutral' },
};

export const categoryLabel: Record<string, string> = {
  CUSTOMER_ADVANCE: 'Tạm ứng từ CĐT', CUSTOMER_PROGRESS: 'Thanh toán khối lượng', CUSTOMER_RECEIVABLE: 'Thu công nợ', CUSTOMER_RETENTION: 'Thu hồi giữ lại bảo hành',
  CUSTOMER_OTHER: 'Thu khác từ khách hàng', OTHER_INCOME: 'Thu khác', FINANCING_IN: 'Vốn vay/góp nhận về',
  MATERIAL: 'Mua vật tư', SUBCONTRACT: 'Thanh toán NTP', LABOR: 'Nhân công', EQUIPMENT: 'Thuê thiết bị', SITE: 'Chi phí công trường', TAX: 'Thuế',
  OVERHEAD: 'Chi phí quản lý', FINANCING_OUT: 'Trả nợ vay/lãi', OTHER: 'Nghĩa vụ khác',
};
export const itemCategories = {
  IN: [['CUSTOMER', 'Thu từ khách hàng'], ['OTHER_INCOME', 'Thu khác'], ['FINANCING_IN', 'Vốn vay/góp nhận về']],
  OUT: [['LABOR', 'Nhân công'], ['EQUIPMENT', 'Thuê thiết bị'], ['SITE', 'Chi phí công trường'], ['TAX', 'Thuế'], ['OVERHEAD', 'Chi phí quản lý'],
    ['FINANCING_OUT', 'Trả nợ vay/lãi'], ['OTHER', 'Nghĩa vụ khác']],
} as const;

export const adjustmentLabel: Record<AdjustmentType, string> = {
  CUSTOMER_DELAY: 'CĐT thanh toán chậm', MATERIAL_PRICE: 'Giá vật tư thay đổi', PROGRESS_DELAY: 'Khối lượng thi công chậm',
  SUBCONTRACTOR_EARLY: 'NTP yêu cầu thanh toán sớm', EXTRA_COST: 'Chi phí phát sinh ngoài dự toán',
};

export const grainLabel = { DAY: 'Ngày', WEEK: 'Tuần', MONTH: 'Tháng', QUARTER: 'Quý' } as const;
export const priorityLabel = { CRITICAL: 'Rất gấp', HIGH: 'Cao', NORMAL: 'Bình thường', LOW: 'Thấp' } as const;
export const agingLabel: Record<string, string> = { CURRENT: 'Chưa đến hạn', '1_30': 'Quá hạn 1–30 ngày', '31_60': '31–60 ngày', '61_90': '61–90 ngày', '90_PLUS': 'Trên 90 ngày' };

/** One-line description of a scenario assumption, e.g. "CĐT thanh toán chậm 30 ngày". */
export function describeAdjustment(a: Pick<CashflowAdjustment, 'adjustmentType' | 'days' | 'percent' | 'amount' | 'effectiveDate' | 'projectCode'>, money: (v: number) => string): string {
  const base = adjustmentLabel[a.adjustmentType] ?? a.adjustmentType;
  const scope = a.projectCode ? ` (dự án ${a.projectCode})` : '';
  switch (a.adjustmentType) {
    case 'MATERIAL_PRICE': return `${base} ${a.percent != null && a.percent > 0 ? '+' : ''}${a.percent}%${scope}`;
    case 'EXTRA_COST': return `${base} ${money(a.amount ?? 0)} từ ${a.effectiveDate ?? ''}${scope}`;
    default: return `${base} ${a.days} ngày${scope}`;
  }
}

/** Chart rows: cash in, cash out (shown as a positive bar) and the closing balance, one per period. */
export function chartRows(periods: CashflowPeriod[]) {
  return periods.map(p => ({ name: p.label, in: p.cashIn, out: p.cashOut, closing: p.closing, lowest: p.lowestBalance }));
}

/** True when any period dips below the minimum cash, the moment a funding need appears. */
export const hasShortfall = (periods: CashflowPeriod[]) => periods.some(p => (p.fundingGap ?? 0) > 0);
