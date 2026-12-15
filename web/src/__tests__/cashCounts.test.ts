import { describe, expect, it } from 'vitest';
import {
  VND_DENOMINATIONS, allocationErrors, allocationTotal, cashCountErrors, countLines, countedAmount, differenceLabel, quantityOf, settlementOf,
  toAllocationLines, toCountInput, type AllocationRow, type CashCountForm,
} from '../modules/finance/cashCounts';
import { allocatableCategories } from '../utils/labels';

const form = (p: Partial<CashCountForm> = {}): CashCountForm => ({
  bankAccountId: '3', date: '2026-12-15', byDenomination: true, quantities: { 500000: '4', 10000: '3', 500: '' }, actual: '', members: ' A\nB ',
  cashier: '', reason: '', conclusion: '', ...p,
});

describe('cash count (08a-TT)', () => {
  it('totals the denomination table; blank rows count as zero and are not sent', () => {
    expect(VND_DENOMINATIONS[0]).toBe(500_000);
    expect(quantityOf('')).toBe(0);
    expect(quantityOf('1,5')).toBeNull();
    expect(quantityOf('-1')).toBeNull();
    expect(countLines(form())).toEqual([{ denomination: 500_000, quantity: 4 }, { denomination: 10_000, quantity: 3 }]);
    expect(countedAmount(form())).toBe(2_030_000);
    expect(countedAmount(form({ byDenomination: false, actual: '1.250.000' }))).toBe(1_250_000);
    expect(countedAmount(form({ byDenomination: false, actual: '' }))).toBeNull();
  });

  it('validates like the server: fund, date not in the future, a reason when the count differs from the book', () => {
    expect(cashCountErrors(form(), '2026-12-15', 2_030_000)).toEqual({});
    expect(cashCountErrors(form(), '2026-12-15', 2_000_000)).toHaveProperty('reason');
    expect(cashCountErrors(form({ reason: 'Thừa do chưa ghi phiếu thu' }), '2026-12-15', 2_000_000)).toEqual({});
    const e = cashCountErrors(form({ bankAccountId: '', date: '2026-12-16', quantities: { 1000: 'x' } }), '2026-12-15');
    expect(Object.keys(e).sort()).toEqual(['bankAccountId', 'countDate', 'q1000']);
    expect(cashCountErrors(form({ byDenomination: false, actual: '10,5' }), '2026-12-15')).toHaveProperty('actualAmount');
  });

  it('sends either the lines or the typed amount, never both', () => {
    expect(toCountInput(form())).toMatchObject({ bankAccountId: 3, actualAmount: null, members: 'A\nB', cashierName: null });
    expect(toCountInput(form({ byDenomination: false, actual: '700000' }))).toMatchObject({ actualAmount: 700_000, lines: [] });
  });

  it('settles a surplus with an other receipt and a shortage with an other payment of the difference', () => {
    const c = { id: 9, countNo: 'KKQ-01', bankAccountId: 3, countDate: '2026-12-15', reason: 'Thiếu tiền lẻ' };
    expect(settlementOf({ ...c, difference: -30_000 })).toMatchObject({ cashCountId: 9, direction: 'OUT', category: 'OTHER_OUT', amount: 30_000, date: '2026-12-15' });
    expect(settlementOf({ ...c, difference: 5_000 })).toMatchObject({ direction: 'IN', category: 'OTHER_IN', amount: 5_000 });
    expect(settlementOf({ ...c, difference: 5_000 }).description).toContain('KKQ-01');
    expect(differenceLabel(0).tone).toBe('success');
    expect(differenceLabel(-1).label).toBe('Thiếu so với sổ');
  });
});

describe('allocation of an other payment to projects', () => {
  const row = (p: Partial<AllocationRow>): AllocationRow => ({ key: 'a', projectId: 1, projectLabel: 'P1', costCodeId: '', amount: '1000', note: '', ...p });

  it('only bank fees, loan interest, tax, salary and other payments can be charged to projects', () => {
    expect(allocatableCategories).toEqual(['BANK_FEE', 'LOAN_REPAY', 'TAX', 'SALARY', 'OTHER_OUT']);
  });

  it('validates like the server: a project, whole positive amounts, no duplicate project + cost code, at most the voucher amount', () => {
    expect(allocationErrors([row({}), row({ key: 'b', projectId: 2, amount: '2.000' })], 3_000)).toEqual({});
    expect(allocationErrors([row({}), row({ key: 'b', projectId: 2, amount: '2.001' })], 3_000)).toHaveProperty('total');
    expect(allocationErrors([row({}), row({ key: 'b' })], 3_000)).toHaveProperty('b.projectId');
    expect(allocationErrors([row({}), row({ key: 'b', costCodeId: '7' })], 3_000)).toEqual({});
    expect(Object.keys(allocationErrors([row({ projectId: null, amount: '0' })], 3_000)).sort()).toEqual(['a.amount', 'a.projectId']);
    expect(allocationErrors([], 3_000)).toEqual({});
  });

  it('totals and converts the rows', () => {
    const rows = [row({ costCodeId: '7', note: ' lãi T12 ' }), row({ key: 'b', projectId: 2, amount: '2.000' })];
    expect(allocationTotal(rows)).toBe(3_000);
    expect(toAllocationLines(rows)).toEqual([
      { projectId: 1, costCodeId: 7, amount: 1_000, note: 'lãi T12' }, { projectId: 2, costCodeId: null, amount: 2_000, note: null }]);
  });
});
