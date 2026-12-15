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
 * Client check mirroring ReceiptVoucherService: bank account, reference, date not in the future, at least one line, whole dong, each line within
 * what is open, and – when a received total is typed – the lines add up to it exactly (no unallocated money). The server stays the authority.
 * Keys: field names, plus `line-<receivableId>` for one line.
 */
export function receiptFormErrors(f: ReceiptForm, open: OpenReceivable[], today: string): Record<string, string> {
  const e: Record<string, string> = {};
  if (!f.partnerId) e.partnerId = 'Chọn khách hàng / chủ đầu tư đã trả tiền.';
  if (!f.bankAccountId) e.bankAccountId = 'Chọn tài khoản nhận tiền.';
  if (!f.date) e.receiptDate = 'Nhập ngày tiền về.';
  else if (f.date > today) e.receiptDate = 'Ngày thu không được ở tương lai.';
  if (!f.reference.trim()) e.bankReference = 'Nhập số tham chiếu giao dịch trên sao kê ngân hàng.';
  else if (f.reference.trim().length > 100) e.bankReference = 'Tối đa 100 ký tự.';
  if (f.desc.length > 1000) e.description = 'Tối đa 1000 ký tự.';
  const byId = new Map(open.map(r => [r.id, r]));
  const lines = allocationLines(f.amounts);
  for (const l of lines) {
    const r = byId.get(l.receivableId);
    if (l.amount == null || l.amount <= 0 || !Number.isInteger(l.amount)) e[`line-${l.receivableId}`] = 'Số tiền phải > 0 và tính bằng đồng.';
    else if (r && l.amount > r.openAmount) e[`line-${l.receivableId}`] = 'Vượt số còn phải thu.';
  }
  const valid = lines.filter(l => l.amount != null && l.amount > 0);
  if (valid.length === 0) e.allocations = 'Nhập số tiền thu cho ít nhất một khoản công nợ.';
  if (f.total.trim()) {
    const t = parseNumber(f.total);
    if (t == null || t <= 0 || !Number.isInteger(t)) e.total = 'Số tiền về phải > 0 và tính bằng đồng.';
    else if (valid.length > 0 && allocatedTotal(f.amounts) !== t)
      e.allocations = `Tổng phân bổ ${allocatedTotal(f.amounts).toLocaleString('vi-VN')} khác số tiền về ${t.toLocaleString('vi-VN')}.`;
  }
  return e;
}
