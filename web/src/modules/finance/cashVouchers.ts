import { parseNumber } from '../../utils/format';
import { cashVoucherCategoryIn, cashVoucherCategoryOut } from '../../utils/labels';

export interface CashVoucherForm {
  direction: 'IN' | 'OUT'; category: string; bankAccountId: string; targetAccountId: string; date: string; amount: string;
  partnerId: number | null; person: string; reference: string; desc: string; docs: string;
}

export const isTransfer = (f: Pick<CashVoucherForm, 'category'>) => f.category === 'TRANSFER';

/**
 * Categories of a direction, as select options in form order. Money in also offers "received from an own account": the same transfer voucher seen
 * from the receiving side (sent to the server as money out of the other account).
 */
export function categoriesOf(direction: string): { value: string; label: string }[] {
  const base = Object.entries(direction === 'IN' ? cashVoucherCategoryIn : cashVoucherCategoryOut).map(([value, label]) => ({ value, label }));
  return direction === 'IN' ? [...base, { value: 'TRANSFER', label: 'Nhận tiền chuyển nội bộ' }] : base;
}

/** The request of the form: a transfer entered from the receiving side becomes money out of the other account into this one. */
export function toInput(f: CashVoucherForm, amount: number) {
  const transfer = isTransfer(f);
  const fromOther = transfer && f.direction === 'IN';
  return {
    direction: transfer ? 'OUT' : f.direction, category: f.category,
    bankAccountId: Number(fromOther ? f.targetAccountId : f.bankAccountId),
    targetAccountId: transfer ? Number(fromOther ? f.bankAccountId : f.targetAccountId) : null,
    voucherDate: f.date || null, amount, partnerId: transfer ? null : f.partnerId, personName: transfer ? null : f.person.trim() || null,
    reference: f.reference.trim() || null, description: f.desc.trim(), originalDocs: f.docs.trim() || null,
  };
}

/** Account the money leaves (balance to check), or null when money only comes in. */
export function payingAccountOf(f: CashVoucherForm): string | null {
  if (isTransfer(f)) return f.direction === 'IN' ? f.targetAccountId || null : f.bankAccountId || null;
  return f.direction === 'OUT' ? f.bankAccountId || null : null;
}

/**
 * Problems of the form (same rules as the server), keyed by input name; empty = OK. <paramref name="balance"/> = balance of the paying account, checked
 * for money out (of the other account, for a transfer received).
 */
export function cashVoucherErrors(f: CashVoucherForm, todayIso: string, balance?: number): Record<string, string> {
  const e: Record<string, string> = {};
  if (!f.category || !categoriesOf(f.direction).some(c => c.value === f.category)) e.category = 'Chọn nội dung thu / chi.';
  if (!f.bankAccountId) e.bankAccountId = 'Chọn tài khoản / quỹ.';
  if (isTransfer(f)) {
    if (!f.targetAccountId) e.targetAccountId = f.direction === 'IN' ? 'Chọn tài khoản / quỹ chuyển tiền.' : 'Chọn tài khoản / quỹ nhận tiền.';
    else if (f.targetAccountId === f.bankAccountId) e.targetAccountId = 'Hai tài khoản phải khác nhau.';
  }
  const n = parseNumber(f.amount);
  if (n == null || n <= 0 || !Number.isInteger(n)) e.amount = 'Số tiền phải > 0 và tính bằng đồng.';
  else if (payingAccountOf(f) && balance != null && n > balance) e.amount = `Vượt số dư tài khoản (${balance.toLocaleString('vi-VN')} ₫).`;
  if (!f.date) e.voucherDate = 'Nhập ngày chứng từ.';
  else if (f.date > todayIso) e.voucherDate = 'Ngày chứng từ không được ở tương lai.';
  if (!f.desc.trim()) e.description = 'Nhập diễn giải.';
  return e;
}

/** Who paid / was paid, for display and print: the person typed on the voucher, else the partner, else the target account of a transfer. */
export function counterpartyOf(v: { personName: string | null; partnerName: string | null; targetAccountCode: string | null }): string | null {
  return v.personName ?? v.partnerName ?? (v.targetAccountCode ? `Chuyển sang ${v.targetAccountCode}` : null);
}
