import { describe, expect, it } from 'vitest';
import { periodPresets, statementAmount, statementCsv, statementFileName } from '../modules/accounting/statements';
import { glSource, glSourcePath, isFiscalYearEnd } from '../modules/accounting/labels';
import type { GlStatement } from '../types/accounting';

const b02: GlStatement = {
  form: 'B02-DN', title: 'BÁO CÁO KẾT QUẢ HOẠT ĐỘNG KINH DOANH', from: '2026-01-01', to: '2026-06-30', previousFrom: '2025-01-01', previousTo: '2025-06-30',
  currentLabel: 'Kỳ này', previousLabel: 'Cùng kỳ năm trước',
  lines: [
    { code: '01', name: '1. Doanh thu', level: 0, bold: false, current: 100_000_000, previous: 0, source: 'PS Có − Nợ 511' },
    { code: '60', name: '=SUM(A1)', level: 1, bold: true, current: -5_000_000, previous: 0, source: null },
  ],
  checks: [{ label: 'Tiền cuối kỳ', ok: true, detail: 'Khớp: 1' }], warnings: ['Chỉ tiêu 23 chưa tách'], basis: 'Lập từ sổ cái',
  companyName: 'Công ty A, B', taxCode: '0100000000', address: null,
};

describe('financial statements', () => {
  it('prints zero as blank and negatives in parentheses', () => {
    expect(statementAmount(0)).toBe('');
    expect(statementAmount(-1_234_000)).toMatch(/^\(1.234.000\)$/);
    expect(statementAmount(5)).toBe('5');
  });

  it('offers the quarters, the first half and the year with correct month ends', () => {
    const p = periodPresets(2028);
    expect(p.map(x => x.key)).toEqual(['q1', 'q2', 'q3', 'q4', 'h1', 'y']);
    expect(p[0]).toMatchObject({ from: '2028-01-01', to: '2028-03-31' });
    expect(p[1]!.to).toBe('2028-06-30');
    expect(p[2]!.to).toBe('2028-09-30');
    expect(p[5]).toMatchObject({ from: '2028-01-01', to: '2028-12-31' });
  });

  it('exports CSV with a BOM, plain numbers, quoted commas and no spreadsheet formulas', () => {
    const csv = statementCsv(b02);
    expect(csv.startsWith('﻿"Công ty A, B",MST 0100000000')).toBe(true);
    const lines = csv.split('\r\n');
    expect(lines).toContain('1. Doanh thu,01,100000000,0,PS Có − Nợ 511');
    expect(csv).toContain("'=SUM(A1)");
    expect(csv).toContain('Tiền cuối kỳ,Khớp,Khớp: 1');
    expect(statementFileName(b02)).toBe('B02-DN_20260101-20260630.csv');
    expect(statementFileName({ ...b02, form: 'B01-DN', from: null, to: '2026-12-31' })).toBe('B01-DN_20261231.csv');
  });

  it('links closing entries to the closing screen', () => {
    expect(glSource.GL_CLOSING).toBe('Kết chuyển cuối kỳ');
    expect(glSourcePath('GL_CLOSING', 5)).toBe('/gl/closing');
    expect(glSourcePath('AR_INVOICE', 5)).toBe('/ar-invoices/5');
  });
});

describe('fiscal year end (E20)', () => {
  it('is 31/12 for a calendar year and the last day of the month before the start month otherwise', () => {
    expect(isFiscalYearEnd('2026-12-31')).toBe(true);
    expect(isFiscalYearEnd('2026-06-30')).toBe(false);
    expect(isFiscalYearEnd('2026-03-31', 4)).toBe(true);
    expect(isFiscalYearEnd('2026-12-31', 4)).toBe(false);
    expect(isFiscalYearEnd('2028-02-29', 3)).toBe(true);
    expect(isFiscalYearEnd('2027-02-28', 3)).toBe(true);
  });
});
