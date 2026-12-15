import { parseNumber } from '../../utils/format';

/** Whose guarantee it is: on a revenue contract the company issued it to the investor; on a cost contract it was received from the partner. */
export const guaranteeDirection: Record<string, string> = { REVENUE: 'Công ty phát hành', COST: 'Nhận từ đối tác' };

export const WARN_DAYS = 30;
export const URGENT_DAYS = 7;

/** Expiry hint of an open guarantee: overdue (past expiry), urgent (≤ 7 days) or soon (≤ 30 days); null when closed or further out. */
export function expiryHint(g: { status: string; daysToExpiry: number }): { text: string; tone: 'danger' | 'warning' } | null {
  if (g.status !== 'ACTIVE') return null;
  const d = g.daysToExpiry;
  if (d < 0) return { text: `Quá hạn ${-d} ngày`, tone: 'danger' };
  if (d === 0) return { text: 'Hết hạn hôm nay', tone: 'danger' };
  if (d <= URGENT_DAYS) return { text: `Còn ${d} ngày`, tone: 'danger' };
  if (d <= WARN_DAYS) return { text: `Còn ${d} ngày`, tone: 'warning' };
  return null;
}

export interface ExtendForm { amendmentNo: string; amendmentDate: string; newExpiryDate: string; newAmount: string; note: string }

/** Client check of a bank amendment, mirroring the server: later (or same) expiry, a positive whole-dong amount, something must change. */
export function extendFormErrors(f: ExtendForm, current: { expiryDate: string; amount: number }, today: string): Record<string, string> {
  const e: Record<string, string> = {};
  if (f.amendmentDate && f.amendmentDate > today) e.amendmentDate = 'Ngày sửa đổi không được ở tương lai.';
  if (f.newExpiryDate && f.newExpiryDate < current.expiryDate) e.newExpiryDate = 'Ngày hết hạn mới không được sớm hơn ngày hết hạn hiện tại.';
  const amount = f.newAmount.trim() ? parseNumber(f.newAmount) : null;
  if (f.newAmount.trim() && !(amount != null && amount > 0 && Number.isInteger(amount))) e.newAmount = 'Giá trị mới phải > 0 và tính bằng đồng.';
  const expiryChanged = !!f.newExpiryDate && f.newExpiryDate !== current.expiryDate;
  const amountChanged = amount != null && amount !== current.amount;
  if (!e.newExpiryDate && !e.newAmount && !expiryChanged && !amountChanged) e.newExpiryDate = 'Nhập ngày hết hạn mới hoặc giá trị mới.';
  if (f.note.length > 500) e.note = 'Tối đa 500 ký tự.';
  return e;
}
