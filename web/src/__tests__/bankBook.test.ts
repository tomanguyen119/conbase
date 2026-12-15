import { describe, expect, it } from 'vitest';
import { bookCsv, bookForm, csvCell, docLink, monthOf, periodErrors } from '../modules/finance/bankBook';
import type { BankBook } from '../types/finance';

describe('bank book', () => {
  it('defaults to the whole month, leap years included', () => {
    expect(monthOf('2026-12-15')).toEqual({ from: '2026-12-01', to: '2026-12-31' });
    expect(monthOf('2028-02-03')).toEqual({ from: '2028-02-01', to: '2028-02-29' });
  });

  it('checks the period like the server', () => {
    expect(periodErrors('2026-12-01', '2026-12-31')).toEqual({});
    expect(periodErrors('', '2026-12-31').from).toBeTruthy();
    expect(periodErrors('2026-12-31', '2026-12-01').to).toMatch(/sau hoặc bằng/);
    expect(periodErrors('2026-01-01', '2026-12-31')).toEqual({});
    expect(periodErrors('2025-01-01', '2026-12-31').to).toMatch(/1 năm/);
  });

  it('uses S07-DN for a cash fund and S08-DN for a bank account', () => {
    expect(bookForm('CASH').code).toBe('S07-DN');
    expect(bookForm('BANK').title).toBe('Sổ tiền gửi ngân hàng');
  });

  it('links documents that have a page', () => {
    expect(docLink({ docKind: 'CASH', docId: 5 })).toBe('/cash-vouchers/5');
    expect(docLink({ docKind: 'REFUND', docId: 7 })).toBe('/receipt-vouchers/7');
    expect(docLink({ docKind: 'PAYMENT', docId: 9 })).toBeNull();
    expect(docLink({ docKind: null, docId: null })).toBeNull();
  });

  it('writes CSV that a spreadsheet cannot run as a formula', () => {
    expect(csvCell('=HYPERLINK("x")')).toBe(`"'=HYPERLINK(""x"")"`);
    expect(csvCell('-50')).toBe("'-50");
    expect(csvCell(-50)).toBe('-50');
    expect(csvCell('a,b')).toBe('"a,b"');
    expect(csvCell(null)).toBe('');
    const b: BankBook = {
      accountId: 1, accountCode: 'QTM', accountName: 'Quỹ', bankName: null, bankBranch: null, accountNo: null, accountType: 'CASH', currencyCode: 'VND',
      companyName: 'C', companyTaxCode: null, companyAddress: null, from: '2026-12-01', to: '2026-12-31', openingBalance: 100, totalIn: 50, totalOut: 30,
      closingBalance: 120, inCount: 1, outCount: 1,
      lines: [
        { txnId: 1, txnDate: '2026-12-02', docKind: 'CASH', docId: 1, docNo: 'PTK-2026-00001', description: 'Rút tiền', counterpartyName: null, reference: null, inAmount: 50, outAmount: 0, balance: 150 },
        { txnId: 2, txnDate: '2026-12-03', docKind: null, docId: null, docNo: null, description: 'Phí', counterpartyName: null, reference: null, inAmount: 0, outAmount: 30, balance: 120 },
      ],
    };
    const csv = bookCsv(b);
    expect(csv.startsWith('﻿Sổ quỹ tiền mặt,')).toBe(true);
    expect(csv).toContain('2026-12-02,PTK-2026-00001,Rút tiền,,,50,,150');
    expect(csv).toContain(',,Số dư cuối kỳ,,,,,120');
  });
});
