import type { Tone } from '../../design-system/Badge';
import type { LaborImportLineInput, LaborReconciliationRow } from '../../types/finance';
import { parseNumber } from '../../utils/format';

/** W2-02: one optional WBS / cost code line of a labour batch as typed in the form. */
export interface LaborLineRow { wbsItemId: string; costCodeId: string; amount: string }

export const emptyLaborLine = (): LaborLineRow => ({ wbsItemId: '', costCodeId: '', amount: '' });

const filled = (r: LaborLineRow) => r.wbsItemId !== '' || r.costCodeId !== '' || r.amount.trim() !== '';

/**
 * Lines left completely empty are ignored (no lines = the batch is posted "not allocated", as before). Otherwise every line needs a WBS item or a cost
 * code and an amount > 0, the same pair once, and the lines add up to the batch total. The server checks the same (and that the WBS item is the project's).
 */
export function laborLinesError(rows: LaborLineRow[], total: number): string | undefined {
  const used = rows.filter(filled);
  if (used.length === 0) return undefined;
  for (let i = 0; i < used.length; i++) {
    const r = used[i];
    if (!r.wbsItemId && !r.costCodeId) return `Dòng ${i + 1}: chọn hạng mục WBS hoặc mã chi phí.`;
    const a = parseNumber(r.amount);
    if (a == null || a <= 0) return `Dòng ${i + 1}: số tiền phải > 0.`;
  }
  const keys = used.map(r => `${r.wbsItemId}|${r.costCodeId}`);
  if (new Set(keys).size !== keys.length) return 'Một hạng mục WBS / mã chi phí xuất hiện hai lần – gộp lại thành một dòng.';
  const sum = used.reduce((s, r) => s + (parseNumber(r.amount) ?? 0), 0);
  if (Math.abs(sum - total) > 0.00001) return `Tổng các dòng (${sum.toLocaleString('vi-VN')}) phải bằng tổng chi phí nhân công (${total.toLocaleString('vi-VN')}).`;
  return undefined;
}

/** The lines to send – undefined when none is filled in. */
export function laborLinesPayload(rows: LaborLineRow[]): LaborImportLineInput[] | undefined {
  const used = rows.filter(filled);
  if (used.length === 0) return undefined;
  return used.map(r => ({ wbsItemId: r.wbsItemId ? Number(r.wbsItemId) : null, costCodeId: r.costCodeId ? Number(r.costCodeId) : null, amount: parseNumber(r.amount) ?? 0 }));
}

/** Extra guidance next to the server's message when a labour batch is refused by the cost gate (D2-3). */
export function laborBlockHint(code?: string): string | undefined {
  if (code === 'PROJECT_NOT_OPEN') return 'Dự án đã đóng hoặc đã hủy: không ghi thêm chi phí nhân công vào dự án này.';
  if (code === 'WBS_SETTLED') return 'Phạm vi đã quyết toán chi phí: chọn hạng mục WBS khác (chưa quyết toán) cho dòng, hoặc mở lại quyết toán (có duyệt).';
  if (code === 'WBS_NOT_COST_BEARING') return 'Hạng mục WBS là hạng mục tổng hợp – chọn hạng mục con.';
  return undefined;
}

export const laborCoverage: Record<LaborReconciliationRow['coverage'], { label: string; tone: Tone }> = {
  BOTH: { label: 'Có công và có chi phí', tone: 'success' },
  DIARY_ONLY: { label: 'Có công, chưa có chi phí', tone: 'warning' },
  LABOR_ONLY: { label: 'Có chi phí, không có nhật ký', tone: 'danger' },
  NONE: { label: 'Chưa có số liệu', tone: 'neutral' },
};
