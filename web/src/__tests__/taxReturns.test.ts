import { describe, expect, it } from 'vitest';
import { defaultPeriod, initialEdits, periodKinds, periodNumbers, reliefCsv, reliefTotal, taxAmount, taxCsv, taxFileName, typedValues } from '../modules/accounting/taxReturns';
import type { TaxLine, TaxReturnDetail } from '../types/accounting';

const line = (code: string, amount: number, o: Partial<TaxLine> = {}): TaxLine => ({
  code, label: `Chỉ tiêu ${code}`, level: 0, bold: false, editable: false, isManual: false, amount, formula: null, isRate: false, memo: false, source: null, ...o,
});

describe('tax return helpers', () => {
  it('offers the periods each form is prepared for and the period that ended last', () => {
    expect(periodKinds('01/GTGT').map(k => k.value)).toEqual(['Q', 'M']);
    expect(periodKinds('TNDN_Q').map(k => k.value)).toEqual(['Q']);
    expect(periodKinds('03/TNDN').map(k => k.value)).toEqual(['Y']);
    expect(periodNumbers('M')).toHaveLength(12);
    expect(periodNumbers('Q').map(p => p.label)).toEqual(['Quý 1', 'Quý 2', 'Quý 3', 'Quý 4']);
    expect(defaultPeriod('M', '2026-12-16')).toEqual({ year: 2026, no: 11 });
    expect(defaultPeriod('M', '2027-01-05')).toEqual({ year: 2026, no: 12 });
    expect(defaultPeriod('Q', '2026-12-16')).toEqual({ year: 2026, no: 3 });
    expect(defaultPeriod('Q', '2027-02-01')).toEqual({ year: 2026, no: 4 });
    expect(defaultPeriod('Y', '2027-03-01')).toEqual({ year: 2026, no: 1 });
  });

  it('sends only editable boxes; empty means the computed figure; rejects decimals and negatives', () => {
    const lines = [line('22', 5, { editable: true }), line('23', 100, { editable: true, isManual: true }), line('24', 10), line('39a', 0, { editable: true })];
    expect(initialEdits(lines)).toEqual({ 22: '', 23: '100', '39a': '' });
    expect(typedValues(lines, { 22: '', 23: '1.250.000', 24: '9', '39a': '0' })).toEqual({ values: { 22: null, 23: 1250000, '39a': 0 }, invalid: null });
    expect(typedValues(lines, { 23: '12,5' }).invalid).toBe('23');
    expect(typedValues(lines, { '39a': '-1' }).invalid).toBe('39a');
    expect(typedValues(lines, { '39a': 'abc' }).invalid).toBe('39a');
  });

  it('formats rates and amounts and exports CSV with the indicator codes', () => {
    expect(taxAmount({ amount: 20, isRate: true })).toBe('20%');
    expect(taxAmount({ amount: -5800000, isRate: false })).toMatch(/^-5.800.000$/);
    const d = {
      return: { formCode: '01/GTGT', periodFrom: '2026-07-01', periodTo: '2026-09-30', supplementNo: 1, status: 'DRAFT' },
      title: 'Tờ khai thuế giá trị gia tăng (mẫu 01/GTGT)', periodLabel: 'Quý 3/2026', companyName: 'Công ty "A"', taxCode: '0101234567',
      lines: [line('40', 10000000, { formula: '[40a]-[40b]' }), line('39a', 4200000, { editable: true, isManual: true })],
      checks: [{ label: 'Thuế đầu ra', ok: true, detail: 'khớp' }], warnings: ['Lưu ý, có dấu phẩy'],
    } as unknown as TaxReturnDetail;
    const csv = taxCsv(d);
    expect(csv.startsWith('﻿')).toBe(true);
    expect(csv).toContain('"Công ty ""A"""');
    expect(csv).toContain('Chỉ tiêu 40,40,10000000,Tính,[40a]-[40b]');
    expect(csv).toContain('Chỉ tiêu 39a,39a,4200000,Nhập tay,');
    expect(csv).toContain('"Lưu ý, có dấu phẩy"');
    expect(taxFileName(d)).toBe('01-GTGT_20260701-20260930_BS1.csv');
  });

  it('exports the 8 % relief appendix and the supplement explanation', () => {
    const d = {
      companyName: 'Cty A', taxCode: '0101', title: 'Tờ khai thuế GTGT', periodLabel: 'Quý 3/2026', checks: [], warnings: [], lines: [line('40', 11)],
      return: { formCode: '01/GTGT', periodFrom: '2026-07-01', periodTo: '2026-09-30', supplementNo: 1, status: 'DRAFT' },
      relief: [
        { invoiceId: 1, invoiceSeries: '1C26TAA', invoiceNo: '5', invoiceDate: '2026-08-20', partnerName: 'CĐT', description: 'Thi công', amount: 40_000_000, vatAmount: 3_200_000, reduced: 800_000 },
        { invoiceId: 2, invoiceSeries: null, invoiceNo: '6', invoiceDate: '2026-09-01', partnerName: null, description: 'Vật tư', amount: 10_000_000, vatAmount: 800_000, reduced: 200_000 },
      ],
      reliefTruncated: false,
      amendment: { previousId: 9, previousSupplementNo: 0, lines: [{ code: '40', label: 'Thuế phải nộp', declared: 10, adjusted: 11, difference: 1 }],
        payableIncrease: 1, payableDecrease: 0, carryForwardChange: 0, deadline: '2026-11-02', interestUntil: '2026-12-02', lateDays: 30, lateInterestEstimate: 0, note: 'Ước tính' },
    } as unknown as TaxReturnDetail;
    expect(reliefTotal(d)).toEqual({ amount: 50_000_000, reduced: 1_000_000 });
    const csv = reliefCsv(d);
    expect(csv).toContain('Phụ lục giảm thuế GTGT');
    expect(csv).toContain('1C26TAA');
    expect(csv.split('\r\n').at(-1)).toContain('1000000');
    const main = taxCsv(d);
    expect(main).toContain('Giải trình khai bổ sung (so với tờ khai lần đầu)');
    expect(main).toContain('30 ngày');
  });
});
