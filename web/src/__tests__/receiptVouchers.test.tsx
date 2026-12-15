import { describe, expect, it } from 'vitest';
import { allocatedTotal, allocationLines, autoAllocate, receiptFormErrors, type ReceiptForm } from '../modules/finance/receiptVouchers';

const open = [
  { id: 3, receivableNo: 'PT-3', openAmount: 4_000_000, dueDate: '2026-03-01' },
  { id: 1, receivableNo: 'PT-1', openAmount: 1_000_000, dueDate: '2026-01-15' },
  { id: 2, receivableNo: 'PT-2', openAmount: 2_000_000, dueDate: '2026-01-15' },
];
const form = (p: Partial<ReceiptForm> = {}): ReceiptForm => ({
  partnerId: 7, bankAccountId: '1', date: '2026-12-01', reference: 'FT123', total: '', desc: '', amounts: { 1: '1000000' }, ...p,
});

describe('autoAllocate', () => {
  it('settles earliest due first, then by number, each up to what is open', () => {
    expect(autoAllocate(4_500_000, open)).toEqual({ amounts: { 1: '1000000', 2: '2000000', 3: '1500000' }, left: 0 });
  });
  it('reports money above everything open', () => {
    expect(autoAllocate(8_000_000, open).left).toBe(1_000_000);
  });
  it('allocates nothing for zero or negative totals', () => {
    expect(autoAllocate(0, open)).toEqual({ amounts: {}, left: 0 });
    expect(autoAllocate(-5, open)).toEqual({ amounts: {}, left: 0 });
  });
});

describe('allocation lines', () => {
  it('skips empty inputs and sums only positive amounts', () => {
    expect(allocationLines({ 1: '', 2: '1.000.000', 3: 'abc' }).map(l => l.receivableId)).toEqual([2, 3]);
    expect(allocatedTotal({ 1: '500000', 2: '-1', 3: '' })).toBe(500_000);
  });
});

describe('receiptFormErrors', () => {
  const today = '2026-12-15';
  it('accepts a complete form', () => {
    expect(receiptFormErrors(form(), open, today)).toEqual({});
    expect(receiptFormErrors(form({ total: '1000000' }), open, today)).toEqual({});
  });
  it('requires partner, account, reference and a non-future date', () => {
    const e = receiptFormErrors(form({ partnerId: null, bankAccountId: '', reference: ' ', date: '2026-12-16' }), open, today);
    expect(Object.keys(e).sort()).toEqual(['bankAccountId', 'bankReference', 'partnerId', 'receiptDate']);
  });
  it('requires at least one line', () => {
    expect(receiptFormErrors(form({ amounts: {} }), open, today).allocations).toBeTruthy();
  });
  it('rejects fractional, zero and above-open lines', () => {
    const e = receiptFormErrors(form({ amounts: { 1: '0', 2: '2000001', 3: '10,5' } }), open, today);
    expect(e['line-1']).toBeTruthy();
    expect(e['line-2']).toBe('Vượt số còn phải thu.');
    expect(e['line-3']).toBeTruthy();
  });
  it('requires the lines to add up to the typed total', () => {
    expect(receiptFormErrors(form({ total: '1500000' }), open, today).allocations).toMatch(/khác số tiền về/);
    expect(receiptFormErrors(form({ total: '1,5' }), open, today).total).toBeTruthy();
  });
});
