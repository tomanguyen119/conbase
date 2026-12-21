import { describe, expect, it } from 'vitest';
import { assetLocation, contractTypeFor, countLineError, depreciation, disposalErrors, disposalMethods, disposalPreview, operatingCostBody, operatingCostOrigin, resolutionActions, resolutionErrors } from '../modules/equipment/assets';

describe('asset depreciation (same rule as the server)', () => {
  it('is straight-line by full months, rounded, capped at cost − residual', () => {
    expect(depreciation(120_000_000, 0, 60, '2024-01-15', '2025-01-15')).toBe(24_000_000);
    expect(depreciation(120_000_000, 0, 60, '2024-01-15', '2025-01-14')).toBe(22_000_000); // 11 full months
    expect(depreciation(100_000_000, 10_000_000, 36, '2024-01-01', '2024-02-01')).toBe(2_500_000);
    expect(depreciation(100, 0, 3, '2024-01-01', '2024-02-01')).toBe(33);
    expect(depreciation(100, 0, 6, '2024-01-01', '2024-04-01')).toBe(50);
    expect(depreciation(120_000_000, 20_000_000, 12, '2020-01-01', '2026-01-01')).toBe(100_000_000);
  });
  it('is 0 without data, before the purchase date, or when cost ≤ residual', () => {
    expect(depreciation(100, 0, null, '2024-01-01', '2025-01-01')).toBe(0);
    expect(depreciation(100, 0, 12, null, '2025-01-01')).toBe(0);
    expect(depreciation(100, 0, 12, '2025-01-01', '2024-01-01')).toBe(0);
    expect(depreciation(100, 100, 12, '2024-01-01', '2025-01-01')).toBe(0);
    expect(depreciation(100, 0, 12, '2024-01-31', '2024-02-29')).toBe(0);
  });
});

describe('disposal', () => {
  const owned = { ownershipType: 'OWNED', purchaseCost: 120_000_000, residualValue: 0, usefulLifeMonths: 60, purchaseDate: '2024-01-15' };
  const rented = { ...owned, ownershipType: 'RENTED', purchaseCost: 0 };
  it('offers sale / scrap / transfer / loss for owned assets and only return for rented ones', () => {
    expect(disposalMethods('OWNED')).toEqual(['SALE', 'SCRAP', 'TRANSFER', 'LOSS']);
    expect(disposalMethods('RENTED')).toEqual(['RETURN_OWNER']);
    expect(disposalMethods('LEASED')).toEqual(['RETURN_OWNER']);
  });
  it('previews book value and gain / loss', () => {
    expect(disposalPreview(owned, '2025-01-15', 100_000_000, 2_000_000)).toEqual({ originalCost: 120_000_000, accumulated: 24_000_000, bookValue: 96_000_000, gainLoss: 2_000_000 });
    expect(disposalPreview(rented, '2025-01-15', 0, 500_000)).toEqual({ originalCost: 0, accumulated: 0, bookValue: 0, gainLoss: -500_000 });
    // E19: declining-balance / units schedules come from the server (accumulated as of today)
    expect(disposalPreview({ ...owned, depreciationMethod: 'DECLINING', accumulatedDepreciation: 48_000_000 }, '2025-01-15', 100_000_000, 0).accumulated).toBe(48_000_000);
  });
  it('validates like the server', () => {
    const ok = { method: 'SCRAP', date: '2025-01-15', buyerId: null, proceeds: null, cost: null, reason: 'Hỏng' };
    expect(disposalErrors(ok, owned, '2026-01-01')).toEqual({});
    expect(disposalErrors({ ...ok, reason: ' ' }, owned, '2026-01-01').reason).toBeTruthy();
    expect(disposalErrors({ ...ok, method: 'SALE' }, owned, '2026-01-01').buyerPartnerId).toBeTruthy();
    expect(disposalErrors({ ...ok, date: '2026-02-01' }, owned, '2026-01-01').disposalDate).toMatch(/tương lai/);
    expect(disposalErrors({ ...ok, date: '2023-12-31' }, owned, '2026-01-01').disposalDate).toMatch(/trước ngày mua/);
    expect(disposalErrors({ ...ok, proceeds: -1 }, owned, '2026-01-01').proceeds).toBeTruthy();
    expect(disposalErrors({ ...ok, cost: -1 }, owned, '2026-01-01').disposalCost).toBeTruthy();
    expect(disposalErrors({ ...ok, method: 'RETURN_OWNER', proceeds: 5 }, rented, '2026-01-01').proceeds).toMatch(/thuê/);
    expect(disposalErrors(ok, rented, '2026-01-01').method).toBeTruthy();
  });
});

describe('asset helpers', () => {
  it('links owned assets to supply contracts and rented ones to rental contracts', () => {
    expect(contractTypeFor('OWNED')).toBe('SUPPLY');
    expect(contractTypeFor('RENTED')).toBe('EQUIPMENT_RENTAL');
  });
  it('describes the location', () => {
    expect(assetLocation({ condition: 'IN_USE', currentProjectCode: 'DA01', currentWarehouseName: null })).toBe('Dự án DA01');
    expect(assetLocation({ condition: 'AVAILABLE', currentProjectCode: null, currentWarehouseName: 'Kho tổng' })).toBe('Kho Kho tổng');
    expect(assetLocation({ condition: 'DISPOSED', currentProjectCode: null, currentWarehouseName: null })).toBe('Đã thanh lý');
    expect(assetLocation({ condition: 'AVAILABLE', currentProjectCode: null, currentWarehouseName: null })).toBe('Chưa xác định');
  });
  it('checks a count line', () => {
    expect(countLineError(null, null, '')).toBeUndefined();
    expect(countLineError(null, 'BROKEN', '')).toBeTruthy();
    expect(countLineError('MISSING', 'BROKEN', '')).toBeTruthy();
    expect(countLineError('ELSEWHERE', null, ' ')).toBeTruthy();
    expect(countLineError('ELSEWHERE', null, 'Kho B')).toBeUndefined();
    expect(countLineError('FOUND', 'BROKEN', '')).toBeUndefined();
  });
  it('offers the resolutions the server accepts', () => {
    const base = { result: 'FOUND', conditionChanged: false, actualCondition: 'AVAILABLE', ownershipType: 'OWNED', equipmentStatus: 'ACTIVE' };
    expect(resolutionActions({ ...base, result: 'ELSEWHERE', conditionChanged: true, actualCondition: 'BROKEN' })).toEqual(['TRANSFER', 'CONDITION', 'NO_ACTION']);
    expect(resolutionActions({ ...base, conditionChanged: true, actualCondition: 'IN_USE' })).toEqual(['NO_ACTION']);
    expect(resolutionActions({ ...base, result: 'MISSING', actualCondition: null })).toEqual(['DISPOSE', 'NO_ACTION']);
    expect(resolutionActions({ ...base, result: 'MISSING', actualCondition: null, ownershipType: 'RENTED' })).toEqual(['NO_ACTION']);
    expect(resolutionActions({ ...base, result: 'MISSING', equipmentStatus: 'DISPOSED' })).toEqual(['NO_ACTION']);
  });
  it('checks a resolution', () => {
    expect(resolutionErrors({ action: '', warehouseId: '', note: '' }).action).toBeTruthy();
    expect(resolutionErrors({ action: 'TRANSFER', warehouseId: '', note: '' }).warehouseId).toBeTruthy();
    expect(resolutionErrors({ action: 'TRANSFER', warehouseId: '3', note: '' })).toEqual({});
    expect(resolutionErrors({ action: 'CONDITION', warehouseId: '', note: '' })).toEqual({});
    expect(resolutionErrors({ action: 'DISPOSE', warehouseId: '', note: ' ' }).note).toBeTruthy();
    expect(resolutionErrors({ action: 'NO_ACTION', warehouseId: '', note: 'Đã báo bên thuê' })).toEqual({});
  });
});

describe('W2-01 operating cost form', () => {
  const form = { projectId: '7', date: '2026-12-01', type: 'OPERATOR', amount: '900000', desc: '  Ca máy  ', wbsItemId: '', costCodeId: '' };
  it('sends the optional WBS item and cost code, null when not chosen', () => {
    expect(operatingCostBody(form, 900000)).toEqual({ projectId: 7, costDate: '2026-12-01', costType: 'OPERATOR', amount: 900000, description: 'Ca máy', wbsItemId: null, costCodeId: null });
    expect(operatingCostBody({ ...form, wbsItemId: '12', costCodeId: '3' }, 900000)).toMatchObject({ wbsItemId: 12, costCodeId: 3 });
  });
  it('refuses an incomplete form', () => {
    expect(operatingCostBody({ ...form, projectId: '' }, 1)).toBe('Chọn dự án.');
    expect(operatingCostBody(form, 0)).toBe('Số tiền phải lớn hơn 0.');
  });
  it('labels where a cost came from', () => {
    expect(operatingCostOrigin({ maintenanceId: 5, wbsCode: 'M1', costCode: 'CM01' })).toBe('Phiếu bảo dưỡng #5 · WBS M1 · Mã CP CM01');
    expect(operatingCostOrigin({})).toBe('');
  });
});
