import { describe, expect, it } from 'vitest';
import { allocationErrors, proposalErrors, type AllocationRow } from '../modules/finance/cashCounts';

// Đợt 2 (W2-07): a foreign-currency voucher is allocated in its own currency with its cents; the server converts the project cost to VND.
describe('allocation of a foreign-currency voucher', () => {
  const row = (p: Partial<AllocationRow>): AllocationRow => ({ key: 'a', projectId: 1, projectLabel: 'P1', costCodeId: '', amount: '1250,5', note: '', ...p });
  const prop = { basis: 'PERCENT', from: '', to: '', amount: '1250,5', costCodeId: '' };

  it('takes cents for USD and keeps whole đồng for VND', () => {
    expect(allocationErrors([row({})], 1_250.5, 'USD')).toEqual({});
    expect(allocationErrors([row({ amount: '1250,505' })], 1_250.5, 'USD')).toHaveProperty('a.amount');
    expect(allocationErrors([row({ amount: '1250,6' })], 1_250.5, 'USD').total).toContain('USD');
    expect(allocationErrors([row({})], 1_250.5, 'VND')).toHaveProperty('a.amount');
    expect(allocationErrors([row({ amount: '1000' })], 3_000)).toEqual({});
  });

  it('proposal amount in cents for USD', () => {
    const r = row({ percent: '100' } as Partial<AllocationRow>);
    expect(proposalErrors(prop, [r], 1_250.5, 'USD').amount).toBeUndefined();
    expect(proposalErrors(prop, [r], 1_250.5).amount).toBeDefined();
  });
});
