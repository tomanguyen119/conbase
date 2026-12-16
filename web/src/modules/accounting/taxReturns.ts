import type { Tone } from '../../design-system';
import type { TaxFormCode, TaxLine, TaxReturnDetail } from '../../types/accounting';
import { csvCell } from '../finance/bankBook';
import { fmtNumber, parseNumber } from '../../utils/format';

export const taxForms: { code: TaxFormCode; label: string; hint: string }[] = [
  { code: '01/GTGT', label: 'Tờ khai thuế GTGT (01/GTGT)', hint: 'Theo tháng hoặc theo quý. Thuế đầu ra từ bảng kê hóa đơn bán ra, thuế đầu vào từ sổ cái.' },
  { code: 'TNDN_Q', label: 'Thuế TNDN tạm nộp quý', hint: 'Bảng tính số tạm nộp (không có tờ khai quý): lợi nhuận lũy kế từ B02-DN trừ số đã tạm nộp các quý trước.' },
  { code: '03/TNDN', label: 'Quyết toán thuế TNDN năm (03/TNDN)', hint: 'Bảng tính các chỉ tiêu A1–C6 và số thuế phải nộp để nhập vào HTKK cùng các phụ lục.' },
];

export const taxFormLabel = (code: string) => taxForms.find(f => f.code === code)?.label ?? code;

export const taxStatus: Record<string, { label: string; tone: Tone }> = {
  DRAFT: { label: 'Nháp', tone: 'warning' }, FINAL: { label: 'Đã chốt', tone: 'success' }, CANCELLED: { label: 'Đã hủy', tone: 'neutral' },
};

/** Periods a form is prepared for: VAT by month or quarter, provisional CIT by quarter, CIT finalisation by year. */
export function periodKinds(form: TaxFormCode): { value: 'M' | 'Q' | 'Y'; label: string }[] {
  if (form === '01/GTGT') return [{ value: 'Q', label: 'Theo quý' }, { value: 'M', label: 'Theo tháng' }];
  return form === 'TNDN_Q' ? [{ value: 'Q', label: 'Theo quý' }] : [{ value: 'Y', label: 'Theo năm' }];
}

export function periodNumbers(kind: 'M' | 'Q' | 'Y'): { value: number; label: string }[] {
  if (kind === 'M') return Array.from({ length: 12 }, (_, i) => ({ value: i + 1, label: `Tháng ${String(i + 1).padStart(2, '0')}` }));
  if (kind === 'Q') return [1, 2, 3, 4].map(q => ({ value: q, label: `Quý ${q}` }));
  return [{ value: 1, label: 'Cả năm' }];
}

/** The usual period to prepare on a date (yyyy-mm-dd): the month / quarter / year that ended last. */
export function defaultPeriod(kind: 'M' | 'Q' | 'Y', today: string): { year: number; no: number } {
  const y = Number(today.slice(0, 4));
  const m = Number(today.slice(5, 7));
  if (kind === 'M') return m === 1 ? { year: y - 1, no: 12 } : { year: y, no: m - 1 };
  if (kind === 'Q') { const q = Math.ceil(m / 3); return q === 1 ? { year: y - 1, no: 4 } : { year: y, no: q - 1 }; }
  return { year: y - 1, no: 1 };
}

/** A figure as shown on the form: the rate line with "%", amounts with thousands separators (negative with a minus sign, as on 01/GTGT [36]). */
export const taxAmount = (l: Pick<TaxLine, 'amount' | 'isRate'>) => (l.isRate ? `${fmtNumber(l.amount)}%` : fmtNumber(l.amount));

/**
 * The typed figures to send: only editable indicators; an empty box means "use the computed figure" (null). Returns the first invalid code
 * when a box is not a whole, non-negative number of dong.
 */
export function typedValues(lines: TaxLine[], edits: Record<string, string>): { values: Record<string, number | null>; invalid: string | null } {
  const values: Record<string, number | null> = {};
  for (const l of lines) {
    if (!l.editable || !(l.code in edits)) continue;
    const t = edits[l.code]!.trim();
    if (t === '') { values[l.code] = null; continue; }
    const n = parseNumber(t);
    if (n === null || n < 0 || !Number.isInteger(n)) return { values, invalid: l.code };
    values[l.code] = n;
  }
  return { values, invalid: null };
}

/** The boxes to start editing with: what the accountant typed before (computed figures stay empty so they follow the data). */
export function initialEdits(lines: TaxLine[]): Record<string, string> {
  const e: Record<string, string> = {};
  for (const l of lines) if (l.editable) e[l.code] = l.isManual ? fmtNumber(l.amount) : '';
  return e;
}

/** The return as CSV (UTF-8 with BOM): indicator, code, amount, typed or computed, how it is computed. */
export function taxCsv(d: TaxReturnDetail): string {
  const r = d.return;
  const rows: (string | number | null)[][] = [
    [d.companyName, d.taxCode ? `MST ${d.taxCode}` : ''],
    [`${d.title}${r.supplementNo ? ` – bổ sung lần ${r.supplementNo}` : ''}`, d.periodLabel, r.status === 'FINAL' ? 'Đã chốt' : r.status === 'DRAFT' ? 'Nháp' : 'Đã hủy'],
    [],
    ['Chỉ tiêu', 'Mã', 'Số tiền', 'Nguồn', 'Cách tính / lấy số'],
    ...d.lines.map(l => [l.label, l.code, l.amount, l.isManual ? 'Nhập tay' : l.editable ? 'Tính (có thể nhập)' : 'Tính', l.formula ?? l.source]),
    [],
    ...d.checks.map(c => [c.label, c.ok ? 'Khớp' : 'Lệch', c.detail]),
    ...d.warnings.map(w => ['Lưu ý', w]),
  ];
  return '﻿' + rows.map(x => x.map(csvCell).join(',')).join('\r\n');
}

export const taxFileName = (d: TaxReturnDetail) =>
  `${d.return.formCode.replace('/', '-')}_${d.return.periodFrom.replace(/-/g, '')}-${d.return.periodTo.replace(/-/g, '')}${d.return.supplementNo ? `_BS${d.return.supplementNo}` : ''}.csv`;

/** Where an input-VAT entry comes from, for the purchase register. */
export const taxSourceLabel: Record<string, string> = {
  AP_INVOICE: 'Hóa đơn mua vào', EXPENSE: 'Phiếu chi phí', PAYMENT_CLAIM: 'Hồ sơ thanh toán thầu phụ',
};
