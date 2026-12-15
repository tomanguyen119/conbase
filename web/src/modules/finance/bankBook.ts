import type { BankBook, BankBookLine } from '../../types/finance';

/** First and last day of the month containing `isoDay` (yyyy-mm-dd) – the default period of the book. */
export function monthOf(isoDay: string): { from: string; to: string } {
  const [y, m] = isoDay.split('-').map(Number);
  const last = new Date(Date.UTC(y, m, 0)).getUTCDate();
  const mm = String(m).padStart(2, '0');
  return { from: `${y}-${mm}-01`, to: `${y}-${mm}-${String(last).padStart(2, '0')}` };
}

/** Period errors (same rules as the server: both dates, from ≤ to, at most 366 days); empty = OK. */
export function periodErrors(from: string, to: string): { from?: string; to?: string } {
  if (!from) return { from: 'Chọn từ ngày.' };
  if (!to) return { to: 'Chọn đến ngày.' };
  if (from > to) return { to: 'Đến ngày phải sau hoặc bằng từ ngày.' };
  const days = (Date.parse(to) - Date.parse(from)) / 86_400_000 + 1;
  if (days > 366) return { to: 'Kỳ sổ tối đa 1 năm.' };
  return {};
}

/** S07-DN for a cash fund, S08-DN for a bank account (Thông tư 200/2014/TT-BTC). */
export const bookForm = (accountType: string) => (accountType === 'CASH'
  ? { code: 'S07-DN', title: 'Sổ quỹ tiền mặt' }
  : { code: 'S08-DN', title: 'Sổ tiền gửi ngân hàng' });

/** Where a book line's document opens in Conbase (null = no page for it). */
export function docLink(l: Pick<BankBookLine, 'docKind' | 'docId'>): string | null {
  if (l.docId == null) return null;
  switch (l.docKind) {
    case 'CASH': return `/cash-vouchers/${l.docId}`;
    case 'RECEIPT': case 'REFUND': return `/receipt-vouchers/${l.docId}`;
    case 'RECEIVABLE': return `/receivables/${l.docId}`;
    default: return null;
  }
}

/** A cell for CSV: quoted when needed; text that a spreadsheet would run as a formula is prefixed with an apostrophe. */
export function csvCell(v: string | number | null | undefined): string {
  if (v == null) return '';
  let s = String(v);
  if (typeof v === 'string' && /^[=+\-@\t\r]/.test(s)) s = `'${s}`;
  return /[",\n\r]/.test(s) ? `"${s.replace(/"/g, '""')}"` : s;
}

/** Saves CSV text as a file in the browser. */
export function saveCsv(text: string, fileName: string) {
  const url = URL.createObjectURL(new Blob([text], { type: 'text/csv;charset=utf-8' }));
  const a = Object.assign(document.createElement('a'), { href: url, download: fileName });
  document.body.appendChild(a); a.click(); a.remove();
  setTimeout(() => URL.revokeObjectURL(url), 1000);
}

/** The book as CSV (UTF-8 with BOM so Excel shows Vietnamese correctly); amounts are plain numbers. */
export function bookCsv(b: BankBook): string {
  const rows: (string | number | null)[][] = [
    [bookForm(b.accountType).title, `${b.accountCode} – ${b.accountName}`],
    ['Từ ngày', b.from, 'Đến ngày', b.to, 'Tiền tệ', b.currencyCode],
    [],
    ['Ngày', 'Số chứng từ', 'Diễn giải', 'Đối tượng', 'Tham chiếu', 'Thu / gửi vào', 'Chi / rút ra', 'Tồn'],
    ['', '', 'Số dư đầu kỳ', '', '', '', '', b.openingBalance],
    ...b.lines.map(l => [l.txnDate, l.docNo, l.description, l.counterpartyName, l.reference, l.inAmount || '', l.outAmount || '', l.balance]),
    ['', '', 'Cộng phát sinh', '', '', b.totalIn, b.totalOut, ''],
    ['', '', 'Số dư cuối kỳ', '', '', '', '', b.closingBalance],
  ];
  return '﻿' + rows.map(r => r.map(csvCell).join(',')).join('\r\n') + '\r\n';
}
