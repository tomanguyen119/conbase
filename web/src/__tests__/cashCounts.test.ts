import { describe, expect, it } from 'vitest';
import {
  FOREIGN_DENOMINATIONS, allocationBasisLabel, basisHasPeriod, countForm, denominationsFor, dueStatusOf, frequencyLabel, percentOf, proposalErrors,
  rateOf, ratioPercent, toProposalInput, vndOf,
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

  it('only bank fees, loan interest, salary and other payments can be charged to projects – never loan principal nor tax (Q4)', () => {
    expect(allocatableCategories).toEqual(['BANK_FEE', 'LOAN_INTEREST', 'SALARY', 'OTHER_OUT']);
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
      { projectId: 1, costCodeId: 7, amount: 1_000, note: 'lãi T12', ratio: null }, { projectId: 2, costCodeId: null, amount: 2_000, note: null, ratio: null }]);
  });
});

describe('split by a ratio basis (V050)', () => {
  const r = (p: Partial<AllocationRow>): AllocationRow => ({ key: 'a', projectId: 1, projectLabel: 'DA1', costCodeId: '', amount: '', note: '', ...p });
  const prop = { basis: 'PERCENT', from: '', to: '', amount: '1000001', costCodeId: '' };

  it('checks percents, amount and period like the server', () => {
    expect(percentOf('33,3333')).toBe(33.3333);
    expect(percentOf('33,33333')).toBeNull();
    expect(percentOf('0')).toBeNull();
    expect(proposalErrors(prop, [r({ percent: '60' }), r({ key: 'b', projectId: 2, percent: '40' })], 1_000_001)).toEqual({});
    expect(proposalErrors(prop, [r({ percent: '60' }), r({ key: 'b', projectId: 2, percent: '30' })], 1_000_001).projects).toMatch('100%');
    expect(Object.keys(proposalErrors(prop, [r({ percent: '' })], 1_000_001))).toContain('a.percent');
    expect(proposalErrors(prop, [], 1_000_001).projects).toBeDefined();
    expect(proposalErrors({ ...prop, amount: '2000000' }, [r({ percent: '100' })], 1_000_001).amount).toBeDefined();
    expect(proposalErrors({ ...prop, amount: '1,5' }, [r({ percent: '100' })], 1_000_001).amount).toBeDefined();
    const cost = { ...prop, basis: 'COST' };
    expect(Object.keys(proposalErrors(cost, [], 1_000_001)).sort()).toEqual(['from', 'to']);
    expect(proposalErrors({ ...cost, from: '2026-12-01', to: '2026-11-30' }, [], 1_000_001).to).toBeDefined();
    expect(proposalErrors({ ...cost, from: '2026-11-01', to: '2026-11-30' }, [], 1_000_001)).toEqual({});
    expect(proposalErrors({ ...prop, basis: 'MANUAL' }, [], 1_000_001).basis).toBeDefined();
    expect(proposalErrors({ ...cost, from: '2026-11-01', to: '2026-11-30' }, [r({}), r({ key: 'b' })], 1_000_001).projects).toMatch('lặp');
  });

  it('asks for the chosen projects only (none = every open project in scope) and drops the period where it does not apply', () => {
    expect(toProposalInput(prop, [r({ percent: '60' }), r({ key: 'b', projectId: 2, percent: '40' }), r({ key: 'c', projectId: null })])).toEqual({
      basis: 'PERCENT', amount: 1_000_001, costCodeId: null, from: null, to: null,
      projects: [{ projectId: 1, percent: 60 }, { projectId: 2, percent: 40 }],
    });
    expect(toProposalInput({ basis: 'COST', from: '2026-11-01', to: '2026-11-30', amount: '500', costCodeId: '4' }, [r({ projectId: null })]))
      .toEqual({ basis: 'COST', amount: 500, costCodeId: 4, from: '2026-11-01', to: '2026-11-30', projects: null });
    expect(toProposalInput({ basis: 'CONTRACT_VALUE', from: '2026-11-01', to: '2026-11-30', amount: '500', costCodeId: '' }, [r({ percent: '50' })]))
      .toMatchObject({ from: null, to: null, projects: [{ projectId: 1, percent: null }] });
    expect(toAllocationLines([r({ amount: '600001', ratio: 0.6 })])[0].ratio).toBe(0.6);
  });

  it('labels', () => {
    expect([basisHasPeriod('COST'), basisHasPeriod('REVENUE'), basisHasPeriod('PERCENT')]).toEqual([true, true, false]);
    expect(allocationBasisLabel('CONTRACT_VALUE')).toBe('Theo giá trị hợp đồng');
    expect(allocationBasisLabel(null)).toBe('Nhập tay');
    expect(ratioPercent(1 / 3)).toBe('33,3333%');
  });
});

describe('foreign-currency count (08b-TT) and count schedules (V050)', () => {
  it('uses foreign notes, needs an exchange rate and shows VND equivalents', () => {
    expect([countForm('VND'), countForm('USD')]).toEqual(['08a-TT', '08b-TT']);
    expect(denominationsFor('USD')).toBe(FOREIGN_DENOMINATIONS);
    const f = form({ quantities: { 100: '9', 50: '1', 10: '4' }, exchangeRate: '25.450,5' });
    expect(countedAmount(f, denominationsFor('USD'))).toBe(990);
    expect(toCountInput(f, 'USD')).toMatchObject({ exchangeRate: 25_450.5, lines: [{ denomination: 100, quantity: 9 }, { denomination: 50, quantity: 1 }, { denomination: 10, quantity: 4 }] });
    expect(toCountInput(form({ exchangeRate: '25000' }))).toMatchObject({ exchangeRate: null });
    expect(cashCountErrors(form({ exchangeRate: '' }), '2026-12-15', undefined, 'USD').exchangeRate).toMatch('USD');
    expect(cashCountErrors(form({ exchangeRate: '' }), '2026-12-15')).toEqual({});
    expect([rateOf('0'), rateOf('-1'), rateOf('1,1234567'), rateOf('25000')]).toEqual([null, null, null, 25_000]);
    expect([vndOf(990, 25_450.5), vndOf(1, 2.5), vndOf(-1, 2.5)]).toEqual([25_195_995, 3, -3]);
  });

  it('shows where a fund stands', () => {
    expect(dueStatusOf({ dueStatus: 'OVERDUE', periodEnd: '2026-11-30' })).toEqual({ label: 'Quá hạn kiểm kê kỳ 30/11/2026', tone: 'danger' });
    expect(dueStatusOf({ dueStatus: 'DUE', periodEnd: '2026-12-31' }).tone).toBe('warning');
    expect(dueStatusOf({ dueStatus: 'DONE', periodEnd: '2026-12-31' }).label).toBe('Đã kiểm kê – kỳ tới 31/12/2026');
    expect(dueStatusOf({ dueStatus: 'NONE', periodEnd: null }).tone).toBe('neutral');
    expect([frequencyLabel('QUARTERLY'), frequencyLabel(null)]).toEqual(['Hằng quý', 'Chưa đặt lịch']);
  });
});
