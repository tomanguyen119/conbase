import { describe, expect, it } from 'vitest';
import { clearEditedErrors, expenseFormErrors, type ExpenseForm } from '../modules/finance/expenses';
import { groupOfPath, navGroups } from '../layouts/navigation';
import { documentType, expenseCategory, sourceLink } from '../utils/labels';

const today = '2026-12-15';
const form = (p: Partial<ExpenseForm> = {}): ExpenseForm => ({
  overhead: false, projectId: 7, projectLabel: 'DA', partnerId: 3, partnerLabel: 'EVN', category: 'ELECTRICITY', costCodeId: '', expenseDate: today, periodFrom: '',
  periodTo: '', dueDate: '', invoiceSeries: '', invoiceNo: '', invoiceDate: '', description: 'Tiền điện', subtotal: '4.000.000', vat: '400.000', ...p,
});

describe('expense request form', () => {
  it('accepts a complete project bill and company overhead without a project', () => {
    expect(expenseFormErrors(form(), today)).toEqual({});
    expect(expenseFormErrors(form({ overhead: true, projectId: null }), today)).toEqual({});
  });
  it('needs a project unless it is company overhead, a payee, a category and a description', () => {
    const e = expenseFormErrors(form({ projectId: null, partnerId: null, category: '', description: '  ' }), today);
    expect(Object.keys(e).sort()).toEqual(['category', 'description', 'partnerId', 'projectId']);
  });
  it('refuses future dates, a reversed usage period and invoice details without a number', () => {
    const e = expenseFormErrors(form({ expenseDate: '2026-12-16', periodFrom: '2026-11-30', periodTo: '2026-11-01', invoiceDate: '2026-12-01' }), today);
    expect(Object.keys(e).sort()).toEqual(['expenseDate', 'invoiceNo', 'periodTo']);
    expect(expenseFormErrors(form({ invoiceNo: 'HD1', invoiceDate: '2026-12-20' }), today)).toHaveProperty('invoiceDate');
  });
  it('checks the amounts: positive whole dong, VAT not above the amount', () => {
    expect(expenseFormErrors(form({ subtotal: '0' }), today)).toHaveProperty('subtotalAmount');
    expect(expenseFormErrors(form({ subtotal: '100', vat: '200' }), today)).toHaveProperty('vatAmount');
    expect(expenseFormErrors(form({ vat: '' }), today)).toEqual({});
  });
  it('clears only the edited field\'s message, mapping form fields to API keys', () => {
    const errs = { _: 'Lỗi chung', projectId: 'x', partnerId: 'y', subtotalAmount: 'z' };
    expect(clearEditedErrors(errs, ['subtotal'])).toEqual({ _: 'Lỗi chung', projectId: 'x', partnerId: 'y' });
    expect(clearEditedErrors(errs, ['projectId', 'projectLabel', 'partnerLabel'])).toEqual({ _: 'Lỗi chung', subtotalAmount: 'z' });
    expect(clearEditedErrors(errs, ['description'])).toBe(errs);
  });
});

describe('expense request wiring', () => {
  it('sits in the requests group, next to material requests, and keeps groups small', () => {
    expect(groupOfPath('/expense-requests/5')).toBe(groupOfPath('/purchase-requests'));
    for (const g of navGroups) expect(g.items.length).toBeLessThanOrEqual(10);
  });
  it('labels the categories and links approval tasks to the request', () => {
    expect(Object.keys(expenseCategory)).toHaveLength(10);
    expect(documentType.EXPENSE_REQUEST).toBe('Phiếu yêu cầu thanh toán chi phí');
    expect(sourceLink('EXPENSE_REQUEST', 9)).toBe('/expense-requests/9');
  });
});
