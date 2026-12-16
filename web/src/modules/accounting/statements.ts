import type { GlStatement } from '../../types/accounting';
import { csvCell } from '../finance/bankBook';
import { fmtNumber } from '../../utils/format';

export type StatementForm = 'b01' | 'b02' | 'b03';

export const statementForms: { key: StatementForm; label: string; short: string }[] = [
  { key: 'b01', label: 'Báo cáo tình hình tài chính', short: 'B01-DN' },
  { key: 'b02', label: 'Báo cáo kết quả hoạt động kinh doanh', short: 'B02-DN' },
  { key: 'b03', label: 'Báo cáo lưu chuyển tiền tệ', short: 'B03-DN' },
];

/** Statement amount as printed: blank for zero, negatives in parentheses (chỉ tiêu ghi âm). */
export function statementAmount(v: number): string {
  if (!v) return '';
  return v < 0 ? `(${fmtNumber(-v)})` : fmtNumber(v);
}

export interface PeriodPreset { key: string; label: string; from: string; to: string }

const pad = (n: number) => String(n).padStart(2, '0');
const lastDay = (y: number, m: number) => new Date(Date.UTC(y, m, 0)).getUTCDate();

/** Quarters, halves and the whole year of a year (kỳ lập báo cáo). */
export function periodPresets(year: number): PeriodPreset[] {
  const q = [1, 2, 3, 4].map(i => ({ key: `q${i}`, label: `Quý ${i}/${year}`, from: `${year}-${pad(i * 3 - 2)}-01`, to: `${year}-${pad(i * 3)}-${lastDay(year, i * 3)}` }));
  return [
    ...q,
    { key: 'h1', label: `6 tháng đầu năm ${year}`, from: `${year}-01-01`, to: `${year}-06-30` },
    { key: 'y', label: `Năm ${year}`, from: `${year}-01-01`, to: `${year}-12-31` },
  ];
}

/** The statement as CSV (UTF-8 with BOM so Excel shows Vietnamese); amounts as plain numbers, the account source in the last column. */
export function statementCsv(s: GlStatement): string {
  const period = s.from ? `Từ ${s.from} đến ${s.to}` : `Tại ngày ${s.to}`;
  const rows: (string | number | null)[][] = [
    [s.companyName ?? '', s.taxCode ? `MST ${s.taxCode}` : ''],
    [`${s.title} (${s.form})`, period],
    [],
    ['Chỉ tiêu', 'Mã số', s.currentLabel, s.previousLabel, 'Tài khoản / cách lấy số'],
    ...s.lines.map(l => [l.name, l.code, l.current, l.previous, l.source]),
    [],
    ...s.checks.map(c => [c.label, c.ok ? 'Khớp' : 'Lệch', c.detail]),
    ...s.warnings.map(w => ['Lưu ý', w]),
    ['Cơ sở lập', s.basis],
  ];
  return '﻿' + rows.map(r => r.map(csvCell).join(',')).join('\r\n');
}

export const statementFileName = (s: GlStatement) => `${s.form}_${(s.from ?? '').replace(/-/g, '')}${s.from ? '-' : ''}${s.to.replace(/-/g, '')}.csv`;
