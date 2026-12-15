import { describe, expect, it } from 'vitest';
import {
  arInvoiceFormErrors, emptyLine, headroom, invoiceLabel, lineAmount, linesBody, lineTotals, lineVat, monthOf, netOf, rateCodeOf, REGISTER_GROUP_TITLE,
  registerCsv, registerNote, VAT_CODES, vatOf, type ArInvoiceForm, type ArLineForm,
} from '../modules/finance/arInvoices';
import { groupOfPath, navGroups } from '../layouts/navigation';
import { arInvoiceDocKind, arInvoiceKind, arInvoiceStatus, debtSource, invoiceStatus, vatRateCode } from '../utils/labels';

const today = '2026-12-15';
const line = (p: Partial<ArLineForm> = {}): ArLineForm => ({ ...emptyLine('10'), desc: 'Khối lượng hoàn thành', amount: '20.000.000', ...p });
const form = (p: Partial<ArInvoiceForm> = {}): ArInvoiceForm => ({
  kind: 'CONTRACT', docKind: 'ORIGINAL', projectId: 1, partnerId: 2, contractId: 3, claimId: null, series: '1C26TAA', no: '0000123', date: today, due: '',
  desc: '', lines: [line()], reason: '', agreement: '', ...p,
});

describe('sales invoice amounts', () => {
  it('rounds VAT to whole dong and labels series/number', () => {
    expect(vatOf(20_000_000, 10)).toBe(2_000_000);
    expect(vatOf(1_234_567, 8)).toBe(98_765);
    expect(vatOf(5_000_000, 0)).toBe(0);
    expect(invoiceLabel('1C26TAA', '123')).toBe('1C26TAA/123');
    expect(invoiceLabel(null, '123')).toBe('123');
  });
  it('shows what is still invoiceable on the contract and the claim', () => {
    expect(headroom({ contractValue: 30_000_000, contractInvoiced: 20_000_000, claimGross: 30_000_000, claimInvoiced: 10_000_000 }))
      .toEqual({ contract: 10_000_000, claim: 20_000_000 });
    // no contract (other sale) or a contract without a value: nothing to show
    expect(headroom({ contractValue: null, contractInvoiced: null, claimGross: null, claimInvoiced: null })).toEqual({ contract: null, claim: null });
    expect(headroom({ contractValue: 0, contractInvoiced: 0, claimGross: null, claimInvoiced: null }).contract).toBeNull();
  });
});

describe('sales invoice form', () => {
  it('accepts a contract invoice and another sale', () => {
    expect(arInvoiceFormErrors(form(), today)).toEqual({});
    expect(arInvoiceFormErrors(form({ kind: 'OTHER', contractId: null, lines: [line({ rate: 'KCT' })] }), today)).toEqual({});
  });
  it('needs the contract for a contract invoice and the customer for another sale', () => {
    expect(arInvoiceFormErrors(form({ contractId: null, partnerId: null }), today)).toMatchObject({ contractId: expect.any(String), partnerId: expect.any(String) });
    expect(arInvoiceFormErrors(form({ kind: 'OTHER', contractId: null, partnerId: null }), today)).toEqual({ partnerId: 'Chọn khách hàng.' });
  });
  it('refuses a future date, a due date before the invoice, bad amounts and VAT above the amount', () => {
    expect(arInvoiceFormErrors(form({ date: '2026-12-16' }), today)).toHaveProperty('invoiceDate');
    expect(arInvoiceFormErrors(form({ due: '2026-12-01' }), today)).toHaveProperty('dueDate');
    expect(arInvoiceFormErrors(form({ lines: [line({ amount: '0' })] }), today)).toHaveProperty(['lines.0.amount']);
    expect(arInvoiceFormErrors(form({ lines: [line({ amount: '10,5' })] }), today)).toHaveProperty(['lines.0.amount']);
    expect(arInvoiceFormErrors(form({ lines: [line({ rate: 'KHAC', vat: '-1' })] }), today)).toHaveProperty(['lines.0.vatAmount']);
    expect(arInvoiceFormErrors(form({ lines: [line({ amount: '1.000', rate: 'KHAC', vat: '1.001' })] }), today)).toHaveProperty(['lines.0.vatAmount']);
    expect(arInvoiceFormErrors(form({ lines: [line({ desc: ' ' })] }), today)).toHaveProperty(['lines.0.description']);
    expect(arInvoiceFormErrors(form({ lines: [] }), today)).toHaveProperty('lines');
    // a discount line is fine, a negative invoice is not
    expect(arInvoiceFormErrors(form({ lines: [line(), line({ desc: 'Chiết khấu', amount: '-1.000.000' })] }), today)).toEqual({});
    expect(arInvoiceFormErrors(form({ lines: [line({ amount: '-1.000.000' })] }), today)).toHaveProperty('lines');
    expect(arInvoiceFormErrors(form({ no: '  ' }), today)).toHaveProperty('invoiceNo');
  });
  it('needs a reason for an adjustment / replacement, allows signed adjustment lines and dates from the original', () => {
    const adj = form({ docKind: 'ADJUSTMENT', projectId: null, partnerId: null, contractId: null, lines: [line({ amount: '-2.000.000' })] });
    expect(arInvoiceFormErrors(adj, today)).toEqual({ adjustmentReason: 'Nhập lý do điều chỉnh.' });
    expect(arInvoiceFormErrors({ ...adj, reason: 'Giao thiếu' }, today)).toEqual({});
    expect(arInvoiceFormErrors({ ...adj, reason: 'x', lines: [line({ amount: '0', rate: 'KHAC', vat: '50.000' })] }, today)).toEqual({});
    expect(arInvoiceFormErrors({ ...adj, reason: 'x', lines: [line({ amount: '0' })] }, today)).toHaveProperty(['lines.0.amount']);
    expect(arInvoiceFormErrors({ ...adj, reason: 'x', date: '2026-11-30' }, today, '2026-12-01')).toHaveProperty('invoiceDate');
    const rep = form({ docKind: 'REPLACEMENT', reason: '', lines: [line({ amount: '-1' })] });
    expect(arInvoiceFormErrors(rep, today)).toMatchObject({ adjustmentReason: 'Nhập lý do thay thế.', lines: expect.any(String) });
  });
});

describe('sales invoice lines', () => {
  it('computes amount from quantity × price and VAT per rate, half away from zero like the server', () => {
    expect(lineAmount(line({ qty: '10', price: '333.333,3', amount: '' }))).toBe(3_333_333);
    expect(lineVat(line({ amount: '3.333.333' }))).toBe(333_333);
    expect(lineVat(line({ amount: '-727.273' }))).toBe(-72_727);
    expect(lineVat(line({ amount: '1.000.005', rate: '5' }))).toBe(50_000);
    expect(vatOf(-5, 10)).toBe(-1);
    expect(Object.is(vatOf(0, 10), 0)).toBe(true);
    expect(lineVat(line({ rate: 'KCT' }))).toBe(0);
    expect(lineVat(line({ rate: 'KHAC', vat: '7.000' }))).toBe(7_000);
    expect(lineTotals([line(), line({ amount: '2.000.000', rate: '8' })])).toEqual({ subtotal: 22_000_000, vat: 2_160_000, total: 24_160_000 });
  });
  it('sends VAT only for KHAC and derives a rate from amounts', () => {
    expect(linesBody([line({ uom: ' m3 ', qty: '2', price: '1.000' }), line({ rate: 'KHAC', vat: '5' })])).toEqual([
      { description: 'Khối lượng hoàn thành', uomName: 'm3', quantity: 2, unitPrice: 1000, amount: 2000, vatRateCode: '10', vatAmount: null },
      { description: 'Khối lượng hoàn thành', uomName: null, quantity: null, unitPrice: null, amount: 20_000_000, vatRateCode: 'KHAC', vatAmount: 5 },
    ]);
    expect([rateCodeOf(1_000_000, 100_000), rateCodeOf(1_000_000, 80_000), rateCodeOf(1_000_000, 0), rateCodeOf(1_000_000, 77_000)]).toEqual(['10', '8', '0', 'KHAC']);
    expect(VAT_CODES.every(c => vatRateCode[c] && REGISTER_GROUP_TITLE[c])).toBe(true);
  });
  it('nets posted adjustments, notes register rows and finds the month', () => {
    const related = [
      { invoiceKind: 'ADJUSTMENT', status: 'POSTED', subtotalAmount: -2_000_000, vatAmount: -200_000 },
      { invoiceKind: 'ADJUSTMENT', status: 'CANCELLED', subtotalAmount: 5_000_000, vatAmount: 500_000 },
      { invoiceKind: 'REPLACEMENT', status: 'DRAFT', subtotalAmount: 9_000_000, vatAmount: 900_000 },
    ];
    expect(netOf({ subtotalAmount: 10_000_000, vatAmount: 1_000_000, related })).toEqual({ subtotal: 8_000_000, vat: 800_000, total: 8_800_000, adjustments: 1 });
    expect(registerNote({ invoiceKind: 'ADJUSTMENT', originalSeries: '1C26TAA', originalNo: '12' })).toBe('Điều chỉnh HĐ 1C26TAA/12');
    expect(registerNote({ invoiceKind: 'ORIGINAL', originalSeries: null, originalNo: null })).toBe('');
    expect(monthOf('2026-02-10')).toEqual({ from: '2026-02-01', to: '2026-02-28' });
    expect(monthOf('2028-02-10').to).toBe('2028-02-29');
    expect(monthOf('2026-12-15')).toEqual({ from: '2026-12-01', to: '2026-12-31' });
  });
});

describe('sales invoice wiring', () => {
  it('sits in the sales group after the investor payment requests, and groups stay small', () => {
    expect(groupOfPath('/ar-invoices/5')).toBe(groupOfPath('/payment-claims/investor'));
    for (const g of navGroups) expect(g.items.length).toBeLessThanOrEqual(10);
  });
  it('labels both kinds and the receivable source', () => {
    expect(Object.keys(arInvoiceKind).sort()).toEqual(['CONTRACT', 'OTHER']);
    expect(debtSource.AR_INVOICE).toBe('Hóa đơn bán ra');
    expect(Object.keys(arInvoiceDocKind)).toEqual(['ORIGINAL', 'ADJUSTMENT', 'REPLACEMENT']);
    // REPLACED is a sales invoice status only, not a purchase invoice one
    expect(arInvoiceStatus.REPLACED.label).toBe('Đã bị thay thế');
    expect(invoiceStatus).not.toHaveProperty('REPLACED');
  });
});

describe('output VAT register CSV', () => {
  it('lists each invoice under its rate with subtotals, a total and formula-safe text', () => {
    const csv = registerCsv({
      from: '2026-11-01', to: '2026-11-30', amount: 900, vatAmount: 80, companyName: 'Cty A', companyTaxCode: '0101',
      groups: [{ vatRateCode: '10', amount: 900, vatAmount: 80, rows: [
        { invoiceSeries: '1C26TAA', invoiceNo: '12', invoiceDate: '2026-11-05', invoiceKind: 'ORIGINAL', originalSeries: null, originalNo: null,
          partnerName: '=HYPERLINK("x")', partnerTaxCode: '0202', projectCode: 'DA01', amount: 1000, vatAmount: 100 },
        { invoiceSeries: '1C26TAA', invoiceNo: '13', invoiceDate: '2026-11-20', invoiceKind: 'ADJUSTMENT', originalSeries: '1C26TAA', originalNo: '12',
          partnerName: 'Công ty B, chi nhánh', partnerTaxCode: null, projectCode: 'DA01', amount: -100, vatAmount: -20 },
      ] }],
    });
    expect(csv.startsWith('\uFEFF')).toBe(true);
    const lines = csv.trim().split('\r\n');
    expect(lines).toHaveLength(8);
    expect(lines[4]).toContain('1C26TAA/12');
    expect(lines[4]).toContain(`"'=HYPERLINK(""x"")"`);
    expect(lines[5]).toContain('"Công ty B, chi nhánh"');
    expect(lines[5]).toContain(',-100,-20,');
    expect(lines[6]).toContain(`Tổng: ${REGISTER_GROUP_TITLE['10']}`);
    expect(lines[7]).toContain(',900,80,');
  });
});
