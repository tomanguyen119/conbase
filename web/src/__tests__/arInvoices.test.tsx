import { describe, expect, it } from 'vitest';
import { arInvoiceFormErrors, headroom, invoiceLabel, vatOf, type ArInvoiceForm } from '../modules/finance/arInvoices';
import { groupOfPath, navGroups } from '../layouts/navigation';
import { arInvoiceKind, debtSource } from '../utils/labels';

const today = '2026-12-15';
const form = (p: Partial<ArInvoiceForm> = {}): ArInvoiceForm => ({
  kind: 'CONTRACT', projectId: 1, partnerId: 2, contractId: 3, claimId: null, series: '1C26TAA', no: '0000123', date: today, due: '', subtotal: '20.000.000',
  vat: '2.000.000', desc: '', ...p,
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
    expect(arInvoiceFormErrors(form({ kind: 'OTHER', contractId: null, vat: '' }), today)).toEqual({});
  });
  it('needs the contract for a contract invoice and the customer for another sale', () => {
    expect(arInvoiceFormErrors(form({ contractId: null, partnerId: null }), today)).toMatchObject({ contractId: expect.any(String), partnerId: expect.any(String) });
    expect(arInvoiceFormErrors(form({ kind: 'OTHER', contractId: null, partnerId: null }), today)).toEqual({ partnerId: 'Chọn khách hàng.' });
  });
  it('refuses a future date, a due date before the invoice, bad amounts and VAT above the amount', () => {
    expect(arInvoiceFormErrors(form({ date: '2026-12-16' }), today)).toHaveProperty('invoiceDate');
    expect(arInvoiceFormErrors(form({ due: '2026-12-01' }), today)).toHaveProperty('dueDate');
    expect(arInvoiceFormErrors(form({ subtotal: '0' }), today)).toHaveProperty('subtotalAmount');
    expect(arInvoiceFormErrors(form({ subtotal: '10,5' }), today)).toHaveProperty('subtotalAmount');
    expect(arInvoiceFormErrors(form({ vat: '-1' }), today)).toHaveProperty('vatAmount');
    expect(arInvoiceFormErrors(form({ subtotal: '1.000', vat: '1.001' }), today)).toHaveProperty('vatAmount');
    expect(arInvoiceFormErrors(form({ no: '  ' }), today)).toHaveProperty('invoiceNo');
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
  });
});
