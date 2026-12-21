import { parseNumber } from '../../utils/format';

/** Vietnamese notes and coins in circulation, largest first – the rows of the count table (mẫu 08a-TT). */
export const VND_DENOMINATIONS = [500_000, 200_000, 100_000, 50_000, 20_000, 10_000, 5_000, 2_000, 1_000, 500, 200];
/** Notes of a foreign-currency fund (USD, EUR…): whole units – banks in Việt Nam take no foreign coins. */
export const FOREIGN_DENOMINATIONS = [500, 200, 100, 50, 20, 10, 5, 2, 1];
export const denominationsFor = (currencyCode: string) => (currencyCode === 'VND' ? VND_DENOMINATIONS : FOREIGN_DENOMINATIONS);

export interface CashCountForm {
  bankAccountId: string; date: string; byDenomination: boolean; quantities: Record<number, string>; actual: string;
  members: string; cashier: string; reason: string; conclusion: string;
  /** VND per unit of a foreign-currency fund (08b-TT); ignored for a VND fund. */
  exchangeRate?: string;
}

/** 08a-TT for a VND fund, 08b-TT for a foreign-currency fund. */
export const countForm = (currencyCode: string) => (currencyCode === 'VND' ? '08a-TT' : '08b-TT');

/** Exchange rate typed: > 0, at most 6 decimals, ≤ 1.000.000 (null = not valid). */
export function rateOf(v: string | undefined): number | null {
  if (!v?.trim()) return null;
  const n = parseNumber(v);
  if (n == null || n <= 0 || n > 1_000_000) return null;
  return Number(n.toFixed(6)) === n ? n : null;
}

/** VND equivalent at a rate, rounded to whole đồng (half away from zero, as the server). */
export const vndOf = (amount: number, rate: number) => Math.sign(amount * rate) * Math.round(Math.abs(amount * rate));

/** Quantity typed in a row as a whole number ≥ 0; blank = 0; null = not a valid count. */
export function quantityOf(v: string | undefined): number | null {
  if (v == null || !v.trim()) return 0;
  const n = parseNumber(v);
  return n != null && Number.isInteger(n) && n >= 0 && n <= 10_000_000 ? n : null;
}

/** Rows with a quantity, as sent to the server. */
export function countLines(f: Pick<CashCountForm, 'quantities'>, denoms: number[] = VND_DENOMINATIONS): { denomination: number; quantity: number }[] {
  return denoms.map(d => ({ denomination: d, quantity: quantityOf(f.quantities[d]) ?? 0 })).filter(l => l.quantity > 0);
}

/** The counted amount: the denomination table's total, or the amount typed when counting without the table (null = not yet valid). */
export function countedAmount(f: CashCountForm, denoms: number[] = VND_DENOMINATIONS): number | null {
  if (f.byDenomination) return countLines(f, denoms).reduce((s, l) => s + l.denomination * l.quantity, 0);
  const n = parseNumber(f.actual);
  return n != null && n >= 0 && Number.isInteger(n) ? n : null;
}

/** Problems of the form (same rules as the server), keyed by input name; empty = OK. `book` = book balance at the end of the count date, if known. */
export function cashCountErrors(f: CashCountForm, todayIso: string, book?: number, currencyCode = 'VND'): Record<string, string> {
  const e: Record<string, string> = {};
  if (currencyCode !== 'VND' && rateOf(f.exchangeRate) == null) e.exchangeRate = `Quỹ ngoại tệ (${currencyCode}) – nhập tỷ giá quy đổi VND (> 0, tối đa 6 chữ số thập phân).`;
  if (!f.bankAccountId) e.bankAccountId = 'Chọn quỹ tiền mặt.';
  if (!f.date) e.countDate = 'Nhập ngày kiểm kê.';
  else if (f.date > todayIso) e.countDate = 'Ngày kiểm kê không được ở tương lai.';
  if (f.byDenomination) {
    for (const d of denominationsFor(currencyCode)) if (quantityOf(f.quantities[d]) == null) e[`q${d}`] = 'Số tờ / miếng phải là số nguyên ≥ 0.';
  } else if (countedAmount(f) == null) e.actualAmount = currencyCode === 'VND' ? 'Nhập số tiền đếm được (số nguyên đồng, ≥ 0).' : 'Nhập số tiền đếm được (số nguyên, ≥ 0).';
  const actual = countedAmount(f, denominationsFor(currencyCode));
  if (book != null && actual != null && actual !== book && !f.reason.trim()) e.reason = 'Có chênh lệch – nhập lý do thừa / thiếu.';
  return e;
}

export function toCountInput(f: CashCountForm, currencyCode = 'VND') {
  return {
    exchangeRate: currencyCode === 'VND' ? null : rateOf(f.exchangeRate),
    bankAccountId: Number(f.bankAccountId), countDate: f.date || null,
    actualAmount: f.byDenomination ? null : countedAmount(f), lines: f.byDenomination ? countLines(f, denominationsFor(currencyCode)) : [],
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

export interface AllocationRow {
  key: string; projectId: number | null; projectLabel: string | null; costCodeId: string; amount: string; note: string;
  /** Share proposed by a ratio basis (V050); cleared when the amount is edited by hand. */
  ratio?: number | null;
  /** Percent typed for basis PERCENT. */
  percent?: string;
}

/** Problems of the allocation rows (same rules as the server), keyed `${row.key}.field` plus `total`; empty = OK. */
/**
 * Amount of an allocation line / proposal in the voucher's currency: whole đồng for VND; a foreign-currency voucher (USD…) keeps its cents – the
 * server checks the currency's exact decimals and converts the project cost to VND at the company's rate.
 */
function allocationAmountError(n: number | null, currency?: string): string | undefined {
  if (!currency || currency === 'VND') return n != null && n > 0 && Number.isInteger(n) ? undefined : 'Số tiền phải > 0 và tính bằng đồng.';
  if (n == null || n <= 0) return 'Số tiền phải > 0.';
  return Math.abs(Math.round(n * 100) - n * 100) > 1e-6 ? `Số tiền (${currency}) tối đa 2 chữ số thập phân.` : undefined;
}

export function allocationErrors(rows: AllocationRow[], voucherAmount: number, currency?: string): Record<string, string> {
  const e: Record<string, string> = {};
  const seen = new Set<string>();
  let sum = 0;
  for (const r of rows) {
    if (!r.projectId) e[`${r.key}.projectId`] = 'Chọn dự án.';
    const n = parseNumber(r.amount);
    const amountErr = allocationAmountError(n, currency);
    if (amountErr || n == null) e[`${r.key}.amount`] = amountErr ?? 'Số tiền phải > 0 và tính bằng đồng.';
    else sum += n;
    if (r.projectId) {
      const k = `${r.projectId}|${r.costCodeId}`;
      if (seen.has(k)) e[`${r.key}.projectId`] = 'Dự án và mã chi phí bị lặp – gộp vào một dòng.';
      seen.add(k);
    }
  }
  const unit = !currency || currency === 'VND' ? '₫' : currency;
  if (sum > voucherAmount + 1e-9) e.total = `Tổng phân bổ (${sum.toLocaleString('vi-VN')} ${unit}) vượt số tiền phiếu chi (${voucherAmount.toLocaleString('vi-VN')} ${unit}).`;
  return e;
}

export const allocationTotal = (rows: AllocationRow[]) => rows.reduce((s, r) => s + (parseNumber(r.amount) ?? 0), 0);

export function toAllocationLines(rows: AllocationRow[]) {
  return rows.map(r => ({
    projectId: r.projectId!, costCodeId: r.costCodeId ? Number(r.costCodeId) : null, amount: parseNumber(r.amount)!, note: r.note.trim() || null,
    ratio: r.ratio ?? null,
  }));
}

// ------------------------------------------------------------------ split by a ratio basis (V050)

export const ALLOCATION_BASES: { value: string; label: string; hint: string }[] = [
  { value: 'MANUAL', label: 'Nhập tay', hint: 'Tự nhập số tiền cho từng dự án.' },
  { value: 'PERCENT', label: 'Theo tỷ lệ %', hint: 'Nhập % cho từng dự án đã chọn – tổng 100%.' },
  { value: 'COST', label: 'Theo chi phí phát sinh', hint: 'Tỷ lệ theo chi phí thực tế của dự án trong kỳ (không tính các khoản phân bổ từ phiếu chi khác).' },
  { value: 'REVENUE', label: 'Theo doanh thu', hint: 'Tỷ lệ theo doanh thu đã nghiệm thu của dự án trong kỳ.' },
  { value: 'CONTRACT_VALUE', label: 'Theo giá trị hợp đồng', hint: 'Tỷ lệ theo giá trị hợp đồng của dự án.' },
];
export const allocationBasisLabel = (b: string | null) => ALLOCATION_BASES.find(x => x.value === b)?.label ?? 'Nhập tay';
export const basisHasPeriod = (b: string) => b === 'COST' || b === 'REVENUE';

export interface ProposalForm { basis: string; from: string; to: string; amount: string; costCodeId: string }

/** Percent typed: > 0, ≤ 100, at most 4 decimals (null = not valid). */
export function percentOf(v: string | undefined): number | null {
  const n = v?.trim() ? parseNumber(v) : null;
  return n != null && n > 0 && n <= 100 && Number(n.toFixed(4)) === n ? n : null;
}

/** Problems before asking for a proposal (same rules as the server), keyed by input name or `${row.key}.percent`; empty = OK. */
export function proposalErrors(p: ProposalForm, rows: AllocationRow[], voucherAmount: number, currency?: string): Record<string, string> {
  const e: Record<string, string> = {};
  if (p.basis === 'MANUAL') e.basis = 'Chọn cách phân bổ theo tỷ lệ.';
  const amount = parseNumber(p.amount);
  if (amount == null || amount <= 0 || (!currency || currency === 'VND' ? !Number.isInteger(amount) : allocationAmountError(amount, currency)))
    e.amount = !currency || currency === 'VND' ? 'Số tiền phân bổ phải > 0 và là số nguyên đồng.' : `Số tiền phân bổ (${currency}) phải > 0, tối đa 2 chữ số thập phân.`;
  else if (amount > voucherAmount) e.amount = `Số tiền phân bổ vượt số tiền phiếu (${voucherAmount.toLocaleString('vi-VN')} ₫).`;
  if (basisHasPeriod(p.basis)) {
    if (!p.from) e.from = 'Nhập từ ngày.';
    if (!p.to) e.to = 'Nhập đến ngày.';
    else if (p.from && p.to < p.from) e.to = 'Đến ngày phải sau từ ngày.';
  }
  const chosen = rows.filter(r => r.projectId);
  const ids = chosen.map(r => r.projectId);
  if (new Set(ids).size !== ids.length) e.projects = 'Dự án bị lặp – mỗi dự án một dòng.';
  if (p.basis === 'PERCENT') {
    if (!chosen.length) e.projects = 'Chọn dự án và nhập tỷ lệ %.';
    let sum = 0;
    for (const r of chosen) {
      const n = percentOf(r.percent);
      if (n == null) e[`${r.key}.percent`] = 'Tỷ lệ phải > 0, ≤ 100, tối đa 4 chữ số thập phân.';
      else sum += n;
    }
    if (chosen.length && !Object.keys(e).some(k => k.endsWith('.percent')) && Math.abs(sum - 100) > 1e-9) e.projects = `Tổng tỷ lệ phải bằng 100% (đang là ${sum.toLocaleString('vi-VN')}%).`;
  }
  return e;
}

/** The request: for PERCENT the chosen rows with their percent; for the other bases the chosen rows, or none = every open project in scope. */
export function toProposalInput(p: ProposalForm, rows: AllocationRow[]) {
  const chosen = rows.filter(r => r.projectId);
  return {
    basis: p.basis, amount: parseNumber(p.amount), costCodeId: p.costCodeId ? Number(p.costCodeId) : null,
    from: basisHasPeriod(p.basis) ? p.from || null : null, to: basisHasPeriod(p.basis) ? p.to || null : null,
    projects: chosen.length ? chosen.map(r => ({ projectId: r.projectId!, percent: p.basis === 'PERCENT' ? percentOf(r.percent) : null })) : null,
  };
}

/** Ratio as a percent for display: 0.333333 → "33,3333%". */
export const ratioPercent = (r: number) => `${(r * 100).toLocaleString('vi-VN', { maximumFractionDigits: 4 })}%`;

// ------------------------------------------------------------------ periodic count schedules (V050)

export const COUNT_FREQUENCIES = [
  { value: 'MONTHLY', label: 'Hằng tháng' }, { value: 'QUARTERLY', label: 'Hằng quý' }, { value: 'YEARLY', label: 'Hằng năm' },
];
export const frequencyLabel = (f: string | null) => COUNT_FREQUENCIES.find(x => x.value === f)?.label ?? 'Chưa đặt lịch';

/** Where a fund stands today, for display. */
export function dueStatusOf(s: { dueStatus: string; periodEnd: string | null }): { label: string; tone: 'neutral' | 'info' | 'warning' | 'danger' | 'success' } {
  const end = s.periodEnd ? s.periodEnd.split('-').reverse().join('/') : '';
  switch (s.dueStatus) {
    case 'DUE': return { label: `Đến hạn kiểm kê kỳ ${end}`, tone: 'warning' };
    case 'OVERDUE': return { label: `Quá hạn kiểm kê kỳ ${end}`, tone: 'danger' };
    case 'DONE': return { label: `Đã kiểm kê – kỳ tới ${end}`, tone: 'success' };
    case 'UPCOMING': return { label: `Kỳ đầu tiên ${end}`, tone: 'info' };
    default: return { label: 'Không nhắc lịch', tone: 'neutral' };
  }
}
