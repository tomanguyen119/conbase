import { describe, expect, it } from 'vitest';
import { cashVoucherErrors, categoriesOf, counterpartyOf, isCrossCurrency, payingAccountOf, receivingAccountOf, toInput, type CashVoucherForm } from '../modules/finance/cashVouchers';
import { amountInWords } from '../modules/finance/receiptVouchers';

const form = (p: Partial<CashVoucherForm> = {}): CashVoucherForm => ({
  direction: 'OUT', category: 'BANK_FEE', bankAccountId: '1', targetAccountId: '', date: '2026-12-01', amount: '22000', partnerId: null,
  person: '', reference: '', desc: 'Phí chuyển tiền', docs: '', ...p,
});

describe('cash voucher form', () => {
  it('offers categories per direction; money in can record a transfer received', () => {
    expect(categoriesOf('OUT').map(c => c.value)).toContain('TRANSFER');
    expect(categoriesOf('OUT').map(c => c.value)).not.toContain('INTEREST');
    expect(categoriesOf('IN').map(c => c.value)).toEqual(expect.arrayContaining(['INTEREST', 'TRANSFER']));
  });

  it('validates like the server', () => {
    expect(cashVoucherErrors(form(), '2026-12-15')).toEqual({});
    const e = cashVoucherErrors(form({ category: 'INTEREST', amount: '1000,5', date: '2026-12-16', desc: ' ' }), '2026-12-15');
    expect(Object.keys(e).sort()).toEqual(['amount', 'category', 'description', 'voucherDate']);
    expect(cashVoucherErrors(form({ category: 'TRANSFER' }), '2026-12-15').targetAccountId).toBeTruthy();
    expect(cashVoucherErrors(form({ category: 'TRANSFER', targetAccountId: '1' }), '2026-12-15').targetAccountId).toBe('Hai tài khoản phải khác nhau.');
  });

  it('checks the balance of the account the money leaves', () => {
    expect(cashVoucherErrors(form({ amount: '30000' }), '2026-12-15', 25_000).amount).toMatch(/Vượt số dư/);
    expect(cashVoucherErrors(form({ direction: 'IN', category: 'INTEREST', amount: '30000' }), '2026-12-15', 0)).toEqual({});
    expect(payingAccountOf(form({ direction: 'IN', category: 'TRANSFER', targetAccountId: '2' }))).toBe('2');
    expect(payingAccountOf(form({ direction: 'IN', category: 'INTEREST' }))).toBeNull();
  });

  it('sends a transfer received as money out of the other account', () => {
    const r = toInput(form({ direction: 'IN', category: 'TRANSFER', bankAccountId: '5', targetAccountId: '7', person: 'x', partnerId: 3 }), 1_000_000);
    expect(r).toMatchObject({ direction: 'OUT', category: 'TRANSFER', bankAccountId: 7, targetAccountId: 5, partnerId: null, personName: null });
    expect(toInput(form({ person: ' A ', reference: ' ' }), 22_000)).toMatchObject({ direction: 'OUT', bankAccountId: 1, targetAccountId: null, personName: 'A', reference: null });
  });

  it('names the counterparty for display and print', () => {
    expect(counterpartyOf({ personName: null, partnerName: 'Ngân hàng A', targetAccountCode: null })).toBe('Ngân hàng A');
    expect(counterpartyOf({ personName: null, partnerName: null, targetAccountCode: 'QTM' })).toBe('Chuyển sang QTM');
    expect(amountInWords(1_500_000)).toMatch(/^Một triệu năm trăm nghìn đồng/);
  });

  it('asks for the amount received when the transfer crosses currencies (V058)', () => {
    const buy = form({ category: 'TRANSFER', targetAccountId: '2', amount: '2540000', targetAmount: '' });
    expect(receivingAccountOf(buy)).toBe('2');
    expect(receivingAccountOf(form({ direction: 'IN', category: 'TRANSFER', bankAccountId: '3', targetAccountId: '4' }))).toBe('3');
    expect(isCrossCurrency(buy, { from: 'VND', to: 'VND' })).toBe(false);
    expect(isCrossCurrency(buy, { from: 'VND', to: undefined })).toBe(false);
    const usd = { from: 'VND', to: 'USD' };
    expect(cashVoucherErrors(buy, '2026-12-15', undefined, usd)).toHaveProperty('targetAmount');
    expect(cashVoucherErrors({ ...buy, targetAmount: '100,5' }, '2026-12-15', undefined, usd)).toEqual({});
    expect(cashVoucherErrors({ ...buy, targetAmount: '0,29' }, '2026-12-15', undefined, usd)).toEqual({});
    expect(cashVoucherErrors({ ...buy, targetAmount: '100,123' }, '2026-12-15', undefined, usd)).toHaveProperty('targetAmount');
    // selling: the VND received is whole đồng
    expect(cashVoucherErrors({ ...buy, amount: '40', targetAmount: '1000000,5' }, '2026-12-15', undefined, { from: 'USD', to: 'VND' })).toHaveProperty('targetAmount');
    // same currency: no amount received is asked for or sent
    expect(cashVoucherErrors({ ...buy, targetAmount: 'x' }, '2026-12-15', undefined, { from: 'VND', to: 'VND' })).toEqual({});
    expect(toInput(buy, 2_540_000, 100.5)).toMatchObject({ bankAccountId: 1, targetAccountId: 2, amount: 2_540_000, targetAmount: 100.5 });
    expect(toInput(form(), 22_000, 5).targetAmount).toBeNull();
  });
});
