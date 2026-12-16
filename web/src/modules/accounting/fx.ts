import type { GlFxBalance, GlFxView, GlRateDto } from '../../types/accounting';
import { csvCell } from '../finance/bankBook';

const fx2 = new Intl.NumberFormat('vi-VN', { minimumFractionDigits: 2, maximumFractionDigits: 4 });

/** Original-currency amount with 2–4 decimals (1.234,50). */
export const fmtFx = (v: number | null | undefined) => (v == null ? '—' : fx2.format(v));

/** Days between two yyyy-mm-dd dates (b − a). */
export function daysBetween(a: string, b: string): number {
  return Math.round((Date.parse(`${b}T00:00:00Z`) - Date.parse(`${a}T00:00:00Z`)) / 86_400_000);
}

/** The rate each currency uses on a date: the latest on or before it, flagged stale when older than the limit (the server then refuses to use it). */
export function ratesInUse(rates: GlRateDto[], asOf: string, maxAgeDays: number): { currencyCode: string; rate: GlRateDto | null; stale: boolean }[] {
  const codes = [...new Set(rates.map(r => r.currencyCode))].sort();
  return codes.map(code => {
    const r = rates.filter(x => x.currencyCode === code && x.rateDate <= asOf).sort((a, b) => b.rateDate.localeCompare(a.rateDate))[0] ?? null;
    return { currencyCode: code, rate: r, stale: !r || daysBetween(r.rateDate, asOf) > maxAgeDays };
  });
}

/** Totals of the revaluation preview: net difference (gain > 0) and balances still without a usable rate. */
export function fxTotals(balances: GlFxBalance[]): { difference: number; gain: number; loss: number; missing: number } {
  let gain = 0, loss = 0, missing = 0;
  for (const b of balances) {
    if (b.difference == null) { missing++; continue; }
    if (b.difference > 0) gain += b.difference; else loss -= b.difference;
  }
  return { difference: gain - loss, gain, loss, missing };
}

/** CSV (comma, BOM for Excel, plain numbers) of the foreign-currency balances and their revaluation. */
export function fxCsv(v: GlFxView): string {
  const head = ['Tài khoản', 'Đối tượng', 'TK ngân hàng', 'Loại tiền', 'Số dư nguyên tệ', `Số dư ${v.baseCurrency}`, 'Tỷ giá', 'Ngày tỷ giá', 'Giá trị theo tỷ giá', 'Chênh lệch'];
  const rows = v.balances.map(b => [b.accountCode, b.partnerName, b.bankAccountCode, b.currencyCode, b.fxBalance, b.vndBalance, b.rate, b.rateDate, b.revalued, b.difference]);
  return '\uFEFF' + [head, ...rows].map(r => r.map(csvCell).join(',')).join('\r\n');
}
