import { describe, expect, it } from 'vitest';
import { liquidationParties } from '../modules/finance/liquidation';
import { gapText, historyTitle, lastTwelveMonths } from '../modules/tenders/tenderResults';

describe('contract liquidation minutes (V046)', () => {
  it('puts the ordering party as A: the company on a cost contract, the investor on a revenue contract', () => {
    expect(liquidationParties({ contractType: 'SUBCONTRACT', companyIsPartyA: true })).toEqual({
      partyALabel: 'Nhà thầu chính', partyBLabel: 'Nhà thầu phụ', companySide: 'Bên A – Nhà thầu chính', partnerSide: 'Bên B – Nhà thầu phụ',
    });
    const inv = liquidationParties({ contractType: 'INVESTOR', companyIsPartyA: false });
    expect([inv.companySide, inv.partnerSide]).toEqual(['Bên B – Nhà thầu', 'Bên A – Chủ đầu tư']);
    expect(liquidationParties({ contractType: 'OTHER', companyIsPartyA: true }).partyALabel).toBe('Bên giao');
  });
});

describe('tender results history (V046)', () => {
  it('names each status change', () => {
    expect(historyTitle({ fromStatus: null, toStatus: 'PREPARING', isBackfill: false })).toBe('Tạo gói thầu');
    expect(historyTitle({ fromStatus: 'PREPARING', toStatus: 'PRICE_APPROVAL', isBackfill: false })).toBe('Đang chuẩn bị → Chờ duyệt giá');
    expect(historyTitle({ fromStatus: 'PRICE_APPROVAL', toStatus: 'PREPARING', isBackfill: false })).toBe('Kết thúc trình giá');
    expect(historyTitle({ fromStatus: null, toStatus: 'WON', isBackfill: true })).toBe('Trúng thầu (ghi nhận lại khi nâng cấp)');
  });

  it('describes our price against the winner and defaults to the last 12 months', () => {
    expect(gapText(null)).toBeNull();
    expect(gapText(0)).toBe('Bằng giá đơn vị trúng');
    expect(gapText(10)).toBe('Cao hơn 10% so với đơn vị trúng');
    expect(gapText(-3.5)).toBe('Thấp hơn 3,5% so với đơn vị trúng');
    expect(lastTwelveMonths('2026-12-15')).toEqual({ from: '2025-12-15', to: '2026-12-15' });
  });
});
