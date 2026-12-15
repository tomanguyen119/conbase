import { parseNumber } from '../../utils/format';

/** Vietnamese notes and coins in circulation, largest first – the rows of the count table (mẫu 08a-TT). */
export const VND_DENOMINATIONS = [500_000, 200_000, 100_000, 50_000, 20_000, 10_000, 5_000, 2_000, 1_000, 500, 200];

export interface CashCountForm {
  bankAccountId: string; date: string; byDenomination: boolean; quantities: Record<number, string>; actual: string;
  members: string; cashier: string; reason: string; conclusion: string;
}

/** Quantity typed in a row as a whole number ≥ 0; blank = 0; null = not a valid count. */
export function quantityOf(v: string | undefined): number | null {
  if (v == null || !v.trim()) return 0;
  const n = parseNumber(v);
  return n != null && Number.isInteger(n) && n >= 0 && n <= 10_000_000 ? n : null;
}

/** Rows with a quantity, as sent to the server. */
export function countLines(f: Pick<CashCountForm, 'quantities'>): { denomination: number; quantity: number }[] {
  return VND_DENOMINATIONS.map(d => ({ denomination: d, quantity: quantityOf(f.quantities[d]) ?? 0 })).filter(l => l.quantity > 0);
}

/** The counted amount: the denomination table's total, or the amount typed when counting without the table (null = not yet valid). */
export function countedAmount(f: CashCountForm): number | null {
  if (f.byDenomination) return countLines(f).reduce((s, l) => s + l.denomination * l.quantity, 0);
  const n = parseNumber(f.actual);
  return n != null && n >= 0 && Number.isInteger(n) ? n : null;
}

/** Problems of the form (same rules as the server), keyed by input name; empty = OK. `book` = book balance at the end of the count date, if known. */
export function cashCountErrors(f: CashCountForm, todayIso: string, book?: number): Record<string, string> {
  const e: Record<string, string> = {};
  if (!f.bankAccountId) e.bankAccountId = 'Chọn quỹ tiền mặt.';
  if (!f.date) e.countDate = 'Nhập ngày kiểm kê.';
  else if (f.date > todayIso) e.countDate = 'Ngày kiểm kê không được ở tương lai.';
  if (f.byDenomination) {
    for (const d of VND_DENOMINATIONS) if (quantityOf(f.quantities[d]) == null) e[`q${d}`] = 'Số tờ / miếng phải là số nguyên ≥ 0.';
  } else if (countedAmount(f) == null) e.actualAmount = 'Nhập số tiền đếm được (số nguyên đồng, ≥ 0).';
  const actual = countedAmount(f);
  if (book != null && actual != null && actual !== book && !f.reason.trim()) e.reason = 'Có chênh lệch – nhập lý do thừa / thiếu.';
  return e;
}

export function toCountInput(f: CashCountForm) {
  return {
    bankAccountId: Number(f.bankAccountId), countDate: f.date || null,
    actualAmount: f.byDenomination ? null : countedAmount(f), lines: f.byDenomination ? countLines(f) : [],
    members: f.members.trim() || null, cashierName: f.cashier.trim() || null, reason: f.reason.trim() || null, conclusion: f.conclusion.trim() || null,
  };
}

/** Thừa / thiếu / khớp, for display. */
export function differenceLabel(diff: number): { label: string; tone: 'success' | 'warning' | 'danger' } {
  if (diff === 0) return { label: 'Khớp sổ', tone: 'success' };
  return diff > 0 ? { label: 'Thừa so với sổ', tone: 'warning' } : { label: 'Thiếu so với sổ', tone: 'danger' };
}

/** The voucher that settles a count's difference: other receipt of a surplus, other payment of a shortage (the server checks the same). */
export function settlementOf(c: { id: number; countNo: string; bankAccountId: number; countDate: string; difference: number; reason: string | null }) {
  const surplus = c.difference > 0;
  return {
    cashCountId: c.id, bankAccountId: c.bankAccountId, direction: (surplus ? 'IN' : 'OUT') as 'IN' | 'OUT', category: surplus ? 'OTHER_IN' : 'OTHER_OUT',
    amount: Math.abs(c.difference), date: c.countDate,
    description: `Xử lý ${surplus ? 'thừa' : 'thiếu'} quỹ theo biên bản kiểm kê ${c.countNo}${c.reason ? ` – ${c.reason}` : ''}`.slice(0, 1000),
  };
}

// ------------------------------------------------------------------ allocation of an other payment to projects

export interface AllocationRow { key: string; projectId: number | null; projectLabel: string | null; costCodeId: string; amount: string; note: string }

/** Problems of the allocation rows (same rules as the server), keyed `${row.key}.field` plus `total`; empty = OK. */
export function allocationErrors(rows: AllocationRow[], voucherAmount: number): Record<string, string> {
  const e: Record<string, string> = {};
  const seen = new Set<string>();
  let sum = 0;
  for (const r of rows) {
    if (!r.projectId) e[`${r.key}.projectId`] = 'Chọn dự án.';
    const n = parseNumber(r.amount);
    if (n == null || n <= 0 || !Number.isInteger(n)) e[`${r.key}.amount`] = 'Số tiền phải > 0 và tính bằng đồng.';
    else sum += n;
    if (r.projectId) {
      const k = `${r.projectId}|${r.costCodeId}`;
      if (seen.has(k)) e[`${r.key}.projectId`] = 'Dự án và mã chi phí bị lặp – gộp vào một dòng.';
      seen.add(k);
    }
  }
  if (sum > voucherAmount) e.total = `Tổng phân bổ (${sum.toLocaleString('vi-VN')} ₫) vượt số tiền phiếu chi (${voucherAmount.toLocaleString('vi-VN')} ₫).`;
  return e;
}

export const allocationTotal = (rows: AllocationRow[]) => rows.reduce((s, r) => s + (parseNumber(r.amount) ?? 0), 0);

export function toAllocationLines(rows: AllocationRow[]) {
  return rows.map(r => ({ projectId: r.projectId!, costCodeId: r.costCodeId ? Number(r.costCodeId) : null, amount: parseNumber(r.amount)!, note: r.note.trim() || null }));
}
