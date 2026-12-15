import { parseNumber } from '../../utils/format';

/** An open receivable the money may settle, in the order the allocation suggests (earliest due first). */
export interface OpenReceivable { id: number; receivableNo: string; openAmount: number; dueDate: string }

export interface ReceiptForm {
  partnerId: number | null; bankAccountId: string; date: string; reference: string; total: string; desc: string;
  /** Amount typed per receivable id (empty = not settled by this voucher). */
  amounts: Record<number, string>;
}

/**
 * Splits a received total over open receivables, earliest due date first (then receivable number), each up to what is still open.
 * Returns the amounts as strings for the form and what could not be allocated (money above everything open).
 */
export function autoAllocate(total: number, open: OpenReceivable[]): { amounts: Record<number, string>; left: number } {
  const amounts: Record<number, string> = {};
  let left = Math.max(0, Math.round(total));
  const ordered = [...open].sort((a, b) => a.dueDate.localeCompare(b.dueDate) || a.receivableNo.localeCompare(b.receivableNo));
  for (const r of ordered) {
    if (left <= 0) break;
    const x = Math.min(left, r.openAmount);
    if (x > 0) { amounts[r.id] = String(x); left -= x; }
  }
  return { amounts, left };
}

/** The allocation lines with an amount, parsed; null amounts are kept so the validation can name them. */
export function allocationLines(amounts: Record<number, string>) {
  return Object.entries(amounts).filter(([, v]) => v.trim() !== '').map(([id, v]) => ({ receivableId: Number(id), amount: parseNumber(v) }));
}

export const allocatedTotal = (amounts: Record<number, string>) =>
  allocationLines(amounts).reduce((s, l) => s + (l.amount != null && l.amount > 0 ? l.amount : 0), 0);

/**
 * Client check mirroring ReceiptVoucherService: account, reference (bank accounts only – a cash fund needs none), date not in the future, whole dong,
 * each line within what is open, and the lines not above the money received. Money above the lines stays unallocated on the voucher; without lines
 * the money received is required and the customer may be left empty (payer not identified yet). The server stays the authority.
 * Keys: field names, plus `line-<receivableId>` for one line.
 */
export function receiptFormErrors(f: ReceiptForm, open: OpenReceivable[], today: string, opts: { cash?: boolean } = {}): Record<string, string> {
  const e: Record<string, string> = {};
  if (!f.bankAccountId) e.bankAccountId = opts.cash === undefined ? 'Chọn tài khoản nhận tiền.' : 'Chọn tài khoản / quỹ nhận tiền.';
  if (!f.date) e.receiptDate = 'Nhập ngày tiền về.';
  else if (f.date > today) e.receiptDate = 'Ngày thu không được ở tương lai.';
  if (!f.reference.trim()) { if (!opts.cash) e.bankReference = 'Nhập số tham chiếu giao dịch trên sao kê ngân hàng.'; }
  else if (f.reference.trim().length > 100) e.bankReference = 'Tối đa 100 ký tự.';
  if (f.desc.length > 1000) e.description = 'Tối đa 1000 ký tự.';
  Object.assign(e, lineErrors(f.amounts, open));
  const valid = allocationLines(f.amounts).filter(l => l.amount != null && l.amount > 0);
  if (valid.length > 0 && !f.partnerId) e.partnerId = 'Chọn khách hàng / chủ đầu tư đã trả tiền.';
  const t = f.total.trim() ? parseNumber(f.total) : null;
  if (f.total.trim() && (t == null || t <= 0 || !Number.isInteger(t))) e.total = 'Số tiền về phải > 0 và tính bằng đồng.';
  else if (t == null && valid.length === 0) e.allocations = 'Nhập số tiền về, hoặc số tiền thu cho ít nhất một khoản công nợ.';
  else if (t != null && valid.length > 0 && allocatedTotal(f.amounts) > t)
    e.allocations = `Tổng phân bổ ${allocatedTotal(f.amounts).toLocaleString('vi-VN')} vượt số tiền về ${t.toLocaleString('vi-VN')}.`;
  return e;
}

/** Money of the form left unallocated (received total minus lines; 0 when no total is typed). */
export function unallocatedOf(f: ReceiptForm): number {
  const t = f.total.trim() ? parseNumber(f.total) : null;
  return t != null && t > 0 ? Math.max(0, t - allocatedTotal(f.amounts)) : 0;
}

/** Per line: positive whole dong and not above what is open. */
function lineErrors(amounts: Record<number, string>, open: OpenReceivable[]): Record<string, string> {
  const e: Record<string, string> = {};
  const byId = new Map(open.map(r => [r.id, r]));
  for (const l of allocationLines(amounts)) {
    const r = byId.get(l.receivableId);
    if (l.amount == null || l.amount <= 0 || !Number.isInteger(l.amount)) e[`line-${l.receivableId}`] = 'Số tiền phải > 0 và tính bằng đồng.';
    else if (r && l.amount > r.openAmount) e[`line-${l.receivableId}`] = 'Vượt số còn phải thu.';
  }
  return e;
}

/** Check of a later allocation of a voucher's unallocated money (customer needed when the voucher has none). */
export function allocateFormErrors(partnerId: number | null, amounts: Record<number, string>, open: OpenReceivable[], unallocated: number): Record<string, string> {
  const e = lineErrors(amounts, open);
  if (!partnerId) e.partnerId = 'Chọn khách hàng / chủ đầu tư đã trả tiền.';
  const total = allocatedTotal(amounts);
  if (total <= 0) e.allocations = 'Nhập số tiền phân bổ cho ít nhất một khoản công nợ.';
  else if (total > unallocated) e.allocations = `Tổng phân bổ ${total.toLocaleString('vi-VN')} vượt số tiền chưa phân bổ ${unallocated.toLocaleString('vi-VN')}.`;
  return e;
}

const DIGITS = ['không', 'một', 'hai', 'ba', 'bốn', 'năm', 'sáu', 'bảy', 'tám', 'chín'];
const SCALES = ['', ' nghìn', ' triệu', ' tỷ', ' nghìn tỷ', ' triệu tỷ'];

/** Reads 0–999; `full` = a higher group precedes, so leading zeros are spoken ("không trăm linh năm"). */
function readTriple(n: number, full: boolean): string {
  const h = Math.floor(n / 100), t = Math.floor((n % 100) / 10), u = n % 10;
  const out: string[] = [];
  if (h > 0 || full) out.push(`${DIGITS[h]} trăm`);
  if (t === 0) { if (u > 0 && (h > 0 || full)) out.push('linh'); }
  else if (t === 1) out.push('mười');
  else out.push(`${DIGITS[t]} mươi`);
  if (u > 0) {
    if (u === 1 && t >= 2) out.push('mốt');
    else if (u === 5 && t >= 1) out.push('lăm');
    else if (u === 4 && t >= 2) out.push('tư');
    else out.push(DIGITS[u]);
  }
  return out.join(' ');
}

/** Amount in Vietnamese words for printed vouchers: 1250000 → "Một triệu hai trăm năm mươi nghìn đồng". Whole dong, below 10^18. */
export function amountInWords(amount: number): string {
  let n = Math.round(Math.abs(amount));
  if (n === 0) return 'Không đồng';
  const groups: number[] = [];
  while (n > 0) { groups.push(n % 1000); n = Math.floor(n / 1000); }
  const parts: string[] = [];
  for (let i = groups.length - 1; i >= 0; i--) {
    if (groups[i] === 0) continue;
    parts.push(`${readTriple(groups[i], i < groups.length - 1)}${SCALES[i]}`);
  }
  const text = parts.join(' ');
  return `${text.charAt(0).toUpperCase()}${text.slice(1)} đồng`;
}
