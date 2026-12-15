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

export interface BidBondForm { issuingBank: string; guaranteeNo: string; amount: string; issueDate: string; expiryDate: string }

/** Tender statuses after which no bid bond is recorded and the open ones should be taken back (released). */
export const CLOSED_TENDER = ['WON', 'LOST', 'CANCELLED'];

/**
 * Client check of a bid bond, mirroring the server: bank and number required, issued by today, valid at least until the submission deadline,
 * not below the package's bid security (bảo đảm dự thầu), whole dong. Amount left empty = the package's bid security.
 */
export function bidBondErrors(f: BidBondForm, t: { bidSecurityAmount: number; submissionDeadline: string | null }, today: string): Record<string, string> {
  const e: Record<string, string> = {};
  if (!f.issuingBank.trim()) e.issuingBank = 'Nhập ngân hàng phát hành.';
  else if (f.issuingBank.trim().length > 150) e.issuingBank = 'Tối đa 150 ký tự.';
  if (!f.guaranteeNo.trim()) e.guaranteeNo = 'Nhập số bảo lãnh.';
  else if (f.guaranteeNo.trim().length > 100) e.guaranteeNo = 'Tối đa 100 ký tự.';
  if (!f.issueDate) e.issueDate = 'Nhập ngày phát hành.';
  else if (f.issueDate > today) e.issueDate = 'Ngày phát hành không được ở tương lai.';
  const deadline = t.submissionDeadline?.slice(0, 10) ?? null;
  if (!f.expiryDate) e.expiryDate = 'Nhập ngày hết hạn.';
  else if (f.issueDate && f.expiryDate < f.issueDate) e.expiryDate = 'Ngày hết hạn phải từ ngày phát hành trở đi.';
  else if (deadline && f.expiryDate < deadline) e.expiryDate = 'Bảo lãnh phải còn hiệu lực sau thời điểm đóng thầu.';
  const amount = f.amount.trim() ? parseNumber(f.amount) : null;
  if (f.amount.trim() && !(amount != null && amount > 0 && Number.isInteger(amount))) e.amount = 'Giá trị phải > 0 và tính bằng đồng.';
  else if (amount == null && !(t.bidSecurityAmount > 0)) e.amount = 'Nhập giá trị bảo lãnh (gói thầu chưa ghi mức bảo đảm dự thầu).';
  else if (amount != null && t.bidSecurityAmount > 0 && amount < t.bidSecurityAmount) e.amount = 'Thấp hơn mức bảo đảm dự thầu gói thầu yêu cầu.';
  return e;
}

/** Where a guarantee belongs: the tender package of a bid bond, else its contract. */
export function guaranteeOwner(g: { contractId: number | null; contractNo: string | null; tenderPackageId: number | null; tenderPackageCode: string | null }) {
  return g.contractId == null && g.tenderPackageId != null
    ? { kind: 'tender' as const, label: `Gói thầu ${g.tenderPackageCode ?? ''}`.trim(), to: `/tenders/${g.tenderPackageId}` }
    : { kind: 'contract' as const, label: g.contractNo ?? '', to: `/contracts/${g.contractId}?tab=guarantees` };
}
