import { describe, expect, it } from 'vitest';
import { daysBetween, fmtFx, fxCsv, fxTotals, ratesInUse } from '../modules/accounting/fx';
import type { GlFxBalance, GlRateDto } from '../types/accounting';

const rate = (id: number, code: string, d: string, r: number): GlRateDto =>
  ({ id, currencyId: code === 'USD' ? 2 : 3, currencyCode: code, rateDate: d, rate: r, note: null, updatedAt: '2026-01-01T00:00:00Z', updatedByName: null });
const bal = (difference: number | null, p: Partial<GlFxBalance> = {}): GlFxBalance => ({
  accountCode: '1122', partnerName: null, bankAccountCode: 'VCB-USD', currencyCode: 'USD', fxBalance: 1000, vndBalance: 25_000_000,
  rate: difference == null ? null : 26_000, rateDate: difference == null ? null : '2026-12-31', revalued: difference == null ? null : 26_000_000, difference, ...p,
});

describe('fx helpers', () => {
  it('formats original-currency amounts', () => {
    expect(fmtFx(null)).toBe('—');
    expect(fmtFx(1234.5)).toBe('1.234,50');
    expect(fmtFx(0.1235)).toBe('0,1235');
  });
  it('counts days between dates', () => {
    expect(daysBetween('2026-12-01', '2026-12-31')).toBe(30);
    expect(daysBetween('2026-03-01', '2026-03-29')).toBe(28);
  });
  it('picks the latest rate on or before the date and flags stale ones', () => {
    const rates = [rate(1, 'USD', '2026-11-01', 25_000), rate(2, 'USD', '2026-12-20', 25_400), rate(3, 'USD', '2027-01-02', 25_600), rate(4, 'EUR', '2026-10-01', 27_000)];
    const r = ratesInUse(rates, '2026-12-31', 31);
    expect(r.map(x => x.currencyCode)).toEqual(['EUR', 'USD']);
    expect(r[1].rate?.id).toBe(2); expect(r[1].stale).toBe(false);
    expect(r[0].rate?.id).toBe(4); expect(r[0].stale).toBe(true);
    expect(ratesInUse(rates, '2026-10-15', 31).find(x => x.currencyCode === 'USD')).toMatchObject({ rate: null, stale: true });
  });
  it('sums gains, losses and missing rates', () => {
    expect(fxTotals([bal(1_000_000), bal(-300_000), bal(null), bal(0)])).toEqual({ difference: 700_000, gain: 1_000_000, loss: 300_000, missing: 1 });
    expect(fxTotals([])).toEqual({ difference: 0, gain: 0, loss: 0, missing: 0 });
  });
  it('exports a CSV with BOM and quoted cells', () => {
    const csv = fxCsv({ asOf: '2026-12-31', baseCurrency: 'VND', maxRateAgeDays: 31, currencies: [], rates: [], canManage: false,
      balances: [bal(1_000_000, { partnerName: 'Công ty A, B' })] });
    expect(csv.startsWith('﻿Tài khoản,')).toBe(true);
    const lines = csv.split('\r\n');
    expect(lines).toHaveLength(2);
    expect(lines[0]).toContain('Số dư VND');
    expect(lines[1]).toContain('"Công ty A, B"');
    expect(lines[1]).toContain('1000000');
  });
});
