import { parseNumber } from '../../utils/format';
import { cashVoucherCategoryIn, cashVoucherCategoryOut } from '../../utils/labels';

export interface CashVoucherForm {
  direction: 'IN' | 'OUT'; category: string; bankAccountId: string; targetAccountId: string; date: string; amount: string;
  partnerId: number | null; person: string; reference: string; desc: string; docs: string;
  /** Transfer to an account of another currency (V058): the amount received, in the receiving account's currency. */
  targetAmount?: string;
}

/** The bookkeeping currency: amounts in it are whole đồng. */
export const BASE_CURRENCY = 'VND';
/** Most decimals an amount column holds (decimal(19,4)); the server checks the currency's own decimals (core.Currency). */
export const MAX_AMOUNT_DECIMALS = 4;

/** Number of decimals of a typed amount (0 for whole numbers). */
export function decimalsOf(n: number): number {
  if (Number.isInteger(n)) return 0;
  const s = n.toString();
  const m = /e-(\d+)$/.exec(s);
  if (m) return Number(m[1]) + ((s.split('e')[0].split('.')[1] ?? '').length);
  return (s.split('.')[1] ?? '').length;
}

/**
 * M-17: the amount is in the paying account's currency – whole đồng for VND; a foreign currency keeps its minor units (cents). The client only
 * refuses what can never be right; the server applies the currency's exact decimals.
 */
export function amountError(n: number | null, currency?: string): string | undefined {
  if (n == null || n <= 0) return 'Số tiền phải > 0.';
  if ((!currency || currency === BASE_CURRENCY) && !Number.isInteger(n)) return 'Số tiền phải > 0 và tính bằng đồng.';
  if (decimalsOf(n) > MAX_AMOUNT_DECIMALS) return `Số tiền tối đa ${MAX_AMOUNT_DECIMALS} chữ số thập phân.`;
  return undefined;
}

/** Currencies of a transfer: of the account the money leaves and of the one it reaches (undefined while not chosen). */
export interface TransferCurrencies { from?: string; to?: string }

/** A transfer between accounts of two different currencies (buying / selling foreign currency): the amount received is entered too. */
export const isCrossCurrency = (f: Pick<CashVoucherForm, 'category'>, c?: TransferCurrencies) =>
  isTransfer(f) && !!c?.from && !!c?.to && c.from !== c.to;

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
export function toInput(f: CashVoucherForm, amount: number, targetAmount: number | null = null) {
  const transfer = isTransfer(f);
  const fromOther = transfer && f.direction === 'IN';
  return {
    direction: transfer ? 'OUT' : f.direction, category: f.category,
    bankAccountId: Number(fromOther ? f.targetAccountId : f.bankAccountId),
    targetAccountId: transfer ? Number(fromOther ? f.bankAccountId : f.targetAccountId) : null,
    voucherDate: f.date || null, amount, partnerId: transfer ? null : f.partnerId, personName: transfer ? null : f.person.trim() || null,
    reference: f.reference.trim() || null, description: f.desc.trim(), originalDocs: f.docs.trim() || null,
    targetAmount: transfer ? targetAmount : null,
  };
}

/** Account the money reaches in a transfer (the other side of {@link payingAccountOf}), or null. */
export function receivingAccountOf(f: CashVoucherForm): string | null {
  if (!isTransfer(f)) return null;
  return f.direction === 'IN' ? f.bankAccountId || null : f.targetAccountId || null;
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
export function cashVoucherErrors(f: CashVoucherForm, todayIso: string, balance?: number, currencies?: TransferCurrencies, amountCurrency?: string): Record<string, string> {
  const e: Record<string, string> = {};
  if (!f.category || !categoriesOf(f.direction).some(c => c.value === f.category)) e.category = 'Chọn nội dung thu / chi.';
  if (!f.bankAccountId) e.bankAccountId = 'Chọn tài khoản / quỹ.';
  if (isTransfer(f)) {
    if (!f.targetAccountId) e.targetAccountId = f.direction === 'IN' ? 'Chọn tài khoản / quỹ chuyển tiền.' : 'Chọn tài khoản / quỹ nhận tiền.';
    else if (f.targetAccountId === f.bankAccountId) e.targetAccountId = 'Hai tài khoản phải khác nhau.';
  }
  const n = parseNumber(f.amount);
  const amountErr = amountError(n, amountCurrency);
  if (amountErr) e.amount = amountErr;
  else if (payingAccountOf(f) && balance != null && n! > balance) e.amount = `Vượt số dư tài khoản (${balance.toLocaleString('vi-VN')}${amountCurrency && amountCurrency !== BASE_CURRENCY ? ` ${amountCurrency}` : ' ₫'}).`;
  if (isCrossCurrency(f, currencies)) {
    const t = parseNumber(f.targetAmount ?? '');
    const whole = currencies!.to === BASE_CURRENCY;
    if (t == null || t <= 0) e.targetAmount = `Nhập số tiền nhận (${currencies!.to}).`;
    else if (whole ? !Number.isInteger(t) : Math.abs(Math.round(t * 100) - t * 100) > 1e-6)
      e.targetAmount = whole ? 'Số tiền nhận tính bằng đồng.' : 'Số tiền nhận tối đa 2 chữ số thập phân.';
  }
  if (!f.date) e.voucherDate = 'Nhập ngày chứng từ.';
  else if (f.date > todayIso) e.voucherDate = 'Ngày chứng từ không được ở tương lai.';
  if (!f.desc.trim()) e.description = 'Nhập diễn giải.';
  return e;
}

/** Who paid / was paid, for display and print: the person typed on the voucher, else the partner, else the target account of a transfer. */
export function counterpartyOf(v: { personName: string | null; partnerName: string | null; targetAccountCode: string | null }): string | null {
  return v.personName ?? v.partnerName ?? (v.targetAccountCode ? `Chuyển sang ${v.targetAccountCode}` : null);
}
