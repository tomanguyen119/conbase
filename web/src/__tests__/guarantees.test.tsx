import { describe, expect, it } from 'vitest';
import { bidBondErrors, CLOSED_TENDER, expiryHint, extendFormErrors, guaranteeDirection, guaranteeOwner, type BidBondForm, type ExtendForm } from '../modules/contracts/guarantees';
import { groupOfPath, navGroups } from '../layouts/navigation';
import { guaranteeStatus } from '../utils/labels';

const today = '2026-12-15';
const current = { expiryDate: '2027-01-10', amount: 100_000_000 };
const form = (p: Partial<ExtendForm> = {}): ExtendForm => ({ amendmentNo: '', amendmentDate: today, newExpiryDate: '', newAmount: '', note: '', ...p });

describe('guarantee expiry hint', () => {
  it('warns 30 days ahead, is urgent within 7 days and flags guarantees past expiry', () => {
    expect(expiryHint({ status: 'ACTIVE', daysToExpiry: 31 })).toBeNull();
    expect(expiryHint({ status: 'ACTIVE', daysToExpiry: 30 })).toEqual({ text: 'Còn 30 ngày', tone: 'warning' });
    expect(expiryHint({ status: 'ACTIVE', daysToExpiry: 7 })).toEqual({ text: 'Còn 7 ngày', tone: 'danger' });
    expect(expiryHint({ status: 'ACTIVE', daysToExpiry: 0 })?.text).toBe('Hết hạn hôm nay');
    expect(expiryHint({ status: 'ACTIVE', daysToExpiry: -4 })).toEqual({ text: 'Quá hạn 4 ngày', tone: 'danger' });
  });
  it('says nothing for closed guarantees', () => {
    for (const status of ['RELEASED', 'EXPIRED', 'CLAIMED']) expect(expiryHint({ status, daysToExpiry: -10 })).toBeNull();
  });
});

describe('guarantee amendment form', () => {
  it('accepts a later expiry, a reduced amount, or both', () => {
    expect(extendFormErrors(form({ newExpiryDate: '2027-06-30' }), current, today)).toEqual({});
    expect(extendFormErrors(form({ newAmount: '60.000.000' }), current, today)).toEqual({});
    expect(extendFormErrors(form({ newExpiryDate: '2027-06-30', newAmount: '60000000' }), current, today)).toEqual({});
  });
  it('refuses an earlier expiry, no change, a bad amount and a future amendment date', () => {
    expect(extendFormErrors(form({ newExpiryDate: '2027-01-01' }), current, today)).toHaveProperty('newExpiryDate');
    expect(extendFormErrors(form(), current, today)).toHaveProperty('newExpiryDate');
    expect(extendFormErrors(form({ newExpiryDate: current.expiryDate, newAmount: '100000000' }), current, today)).toHaveProperty('newExpiryDate');
    expect(extendFormErrors(form({ newAmount: '0' }), current, today)).toHaveProperty('newAmount');
    expect(extendFormErrors(form({ newAmount: '10,5' }), current, today)).toHaveProperty('newAmount');
    expect(extendFormErrors(form({ newExpiryDate: '2027-06-30', amendmentDate: '2026-12-16' }), current, today)).toHaveProperty('amendmentDate');
  });
});

describe('guarantee register wiring', () => {
  it('sits in the sales group next to investor contracts, and groups stay small', () => {
    expect(groupOfPath('/guarantees/12')).toBe(groupOfPath('/contracts/revenue'));
    for (const g of navGroups) expect(g.items.length).toBeLessThanOrEqual(10);
  });
  it('labels both directions and every status', () => {
    expect(Object.keys(guaranteeDirection).sort()).toEqual(['COST', 'REVENUE']);
    expect(Object.keys(guaranteeStatus).sort()).toEqual(['ACTIVE', 'CLAIMED', 'EXPIRED', 'RELEASED']);
  });
});

describe('bid bonds of a tender package', () => {
  const tender = { bidSecurityAmount: 50_000_000, submissionDeadline: '2026-12-20T09:00:00' };
  const bond = (p: Partial<BidBondForm> = {}): BidBondForm => ({ issuingBank: 'VCB', guaranteeNo: 'BL-01', amount: '', issueDate: today, expiryDate: '2027-03-20', ...p });

  it('accepts a bond valid past the deadline, defaulting to the bid security', () => {
    expect(bidBondErrors(bond(), tender, today)).toEqual({});
    expect(bidBondErrors(bond({ amount: '60.000.000' }), tender, today)).toEqual({});
  });

  it('mirrors the server rules', () => {
    expect(bidBondErrors(bond({ issuingBank: ' ', guaranteeNo: '' }), tender, today)).toMatchObject({ issuingBank: expect.any(String), guaranteeNo: expect.any(String) });
    expect(bidBondErrors(bond({ issueDate: '2026-12-16' }), tender, today).issueDate).toMatch(/tương lai/);
    expect(bidBondErrors(bond({ expiryDate: '2026-12-19' }), tender, today).expiryDate).toMatch(/đóng thầu/);
    expect(bidBondErrors(bond({ expiryDate: '2026-12-01' }), tender, today).expiryDate).toMatch(/phát hành/);
    expect(bidBondErrors(bond({ amount: '40000000' }), tender, today).amount).toMatch(/bảo đảm dự thầu/);
    expect(bidBondErrors(bond({ amount: '1,5' }), tender, today).amount).toBeDefined();
    expect(bidBondErrors(bond(), { bidSecurityAmount: 0, submissionDeadline: null }, today).amount).toMatch(/Nhập giá trị/);
  });

  it('links a bid bond to its package and a contract guarantee to its contract', () => {
    expect(guaranteeOwner({ contractId: null, contractNo: null, tenderPackageId: 7, tenderPackageCode: 'GT-01' })).toEqual({ kind: 'tender', label: 'Gói thầu GT-01', to: '/tenders/7' });
    expect(guaranteeOwner({ contractId: 3, contractNo: 'HĐ-3', tenderPackageId: null, tenderPackageCode: null })).toEqual({ kind: 'contract', label: 'HĐ-3', to: '/contracts/3?tab=guarantees' });
    expect(CLOSED_TENDER).toEqual(['WON', 'LOST', 'CANCELLED']);
  });

  it('shows the register to tender staff as well as contract staff', () => {
    const item = navGroups.flatMap(g => g.items).find(i => i.to === '/guarantees');
    expect(item?.perms).toEqual(['ctr.contract.view', 'tnd.package.view']);
  });
});
