import { describe, expect, it } from 'vitest';
import { adjusted, fromDraft, fromSaved, preview, round4, toInput } from '../modules/estimation/analysisModel';
import { COMPAT_DEFAULTS, usesRate } from '../modules/estimation/EstimateCalcDialogs';
import { parseNumber } from '../utils/format';
import { cellEditable, fromServer, pasteTsv, setCell, setType } from '../modules/estimation/sheetModel';
import { navGroups } from '../layouts/navigation';
import type { AnalysisDraftComponent, BoqSheetRow } from '../types/estimation';

const draft = (id: number, type: string, cons: number, price: number | null, extra: Partial<AnalysisDraftComponent> = {}): AnalysisDraftComponent => ({
  resourceId: id, componentType: type, resourceCode: `R${id}`, resourceName: `Tài nguyên ${id}`, uomText: 'kg', normConsumption: cons, consumption: cons,
  priceMode: 'PRICESET', unitPrice: price, priceSetId: price == null ? null : 7, priceSetCode: price == null ? null : 'BG1', priceMissing: price == null, ...extra,
});

describe('unit price analysis model', () => {
  it('previews the unit price by element with coefficients, rounded half away from zero at 4 decimals', () => {
    const lines = [draft(1, 'MATERIAL', 1.025, 100), draft(2, 'MATERIAL', 0.5, 10), draft(3, 'LABOR', 0.3333, 3), draft(4, 'EQUIPMENT', 0.01, 1234.5)].map(fromDraft);
    const p = preview(lines, { material: '1', labor: '1,1', equipment: '1' });
    expect(p.material).toBe(107.5);
    expect(p.labor).toBe(round4(0.9999 * 1.1));
    expect(p.equipment).toBe(12.345);
    expect(p.unitPrice).toBeCloseTo(107.5 + 1.0999 + 12.345, 10);
    expect(round4(0.00005)).toBe(0.0001);
    expect(round4(-0.00005)).toBe(-0.0001);
  });

  it('a resource with no price in the price books starts as a typed price that must be filled with a reason', () => {
    const l = fromDraft(draft(9, 'MATERIAL', 2, null));
    expect(l.priceMode).toBe('MANUAL');
    const r = toInput([l]);
    expect(r.errors['components[0].unitPrice']).toMatch(/nhập đơn giá/);
    expect(r.errors['components[0].manualReason']).toMatch(/lý do/);
    const ok = toInput([{ ...l, unitPrice: '1.250,5', manualReason: 'Báo giá NCC tháng 12' }]);
    expect(ok.errors).toEqual({});
    expect(ok.components[0]).toMatchObject({ priceMode: 'MANUAL', unitPrice: 1250.5, manualReason: 'Báo giá NCC tháng 12', consumption: 2 });
  });

  it('a consumption changed from the norm needs an adjustment reason; price-book prices are not sent (the server resolves them)', () => {
    const l = { ...fromDraft(draft(1, 'MATERIAL', 1.025, 100)), consumption: '1,1' };
    expect(adjusted(l)).toBe(true);
    expect(toInput([l]).errors['components[0].adjustReason']).toBeDefined();
    const ok = toInput([{ ...l, adjustReason: 'Hao hụt thực tế' }]);
    expect(ok.errors).toEqual({});
    expect(ok.components[0]).toMatchObject({ priceMode: 'PRICESET', unitPrice: null, normConsumption: 1.025, consumption: 1.1, manualReason: null });
  });

  it('rejects duplicates, negative or over-precise consumption', () => {
    const a = fromDraft(draft(1, 'MATERIAL', 1, 5));
    expect(toInput([a, { ...a, k: 99 }]).errors.components).toMatch(/một lần/);
    expect(toInput([{ ...a, normConsumption: null, consumption: '-1' }]).errors['components[0].consumption']).toBeDefined();
    expect(toInput([{ ...a, normConsumption: null, consumption: '0,1234567' }]).errors['components[0].consumption']).toMatch(/6 chữ số/);
  });

  it('a price-book component with no price is refused before sending', () => {
    const l = { ...fromDraft(draft(3, 'LABOR', 1, null)), priceMode: 'PRICESET' as const };
    expect(toInput([l]).errors['components[0].priceMode']).toMatch(/bộ giá/);
  });

  it('keeps the saved values when loading a saved analysis', () => {
    const l = fromSaved({ id: 1, resourceId: 4, componentType: 'LABOR', resourceCode: 'NC35', resourceName: 'Nhân công 3,5/7', uomText: 'công', normConsumption: 1.2,
      consumption: 1.5, unitPrice: 250000, amount: 375000, priceMode: 'MANUAL', priceSetId: null, priceSetCode: null, manualReason: 'Giá thỏa thuận', adjustReason: 'Địa hình dốc', sortOrder: 1 });
    expect(l).toMatchObject({ consumption: '1,5', unitPrice: '250000', priceMode: 'MANUAL', manualReason: 'Giá thỏa thuận', adjustReason: 'Địa hình dốc' });
    expect(toInput([l]).errors).toEqual({});
  });
});

describe('estimate sheet with analysed lines', () => {
  const row = (extra: Partial<BoqSheetRow>): BoqSheetRow => ({
    id: 1, parentItemId: null, itemNo: '1', itemType: 'WORK', workCode: null, description: 'Bê tông', specification: null, uomId: 1, uomCode: 'M3', quantity: 10,
    unitPrice: 1000, amount: 10000, quantitySource: 'MANUAL', materialId: null, materialCode: null, costCodeId: null, costCode: null, wbsItemId: null, wbsCode: null,
    sortOrder: 1, note: null, takeoffLines: 0, priceSource: 'ANALYSIS', analysisComponents: 3, ...extra,
  });
  it('the unit price of an analysed line is not editable in the sheet (typing, paste or fill)', () => {
    const rows = fromServer([row({})]);
    expect(rows[0].priceSource).toBe('ANALYSIS');
    expect(cellEditable(rows[0], 'unitPrice')).toBe(false);
    expect(cellEditable(rows[0], 'quantity')).toBe(true);
    expect(setCell(rows, 0, 'unitPrice', '5000', []).rows[0].unitPrice).toBe('1000');
    expect(pasteTsv(rows, 0, 5, '9999', []).rows[0].unitPrice).toBe('1000');
    expect(setType(rows, 0, 'SECTION').error).toMatch(/phân tích/);
    const manual = fromServer([row({ priceSource: 'MANUAL', analysisComponents: 0 })]);
    expect(cellEditable(manual[0], 'unitPrice')).toBe(true);
  });
  it('an older server row without the field is a typed price', () => {
    const r = row({}) as Partial<BoqSheetRow>;
    delete r.priceSource; delete r.analysisComponents;
    expect(fromServer([r as BoqSheetRow])[0]).toMatchObject({ priceSource: 'MANUAL', analysisComponents: 0 });
  });
});

describe('cost summary templates', () => {
  it('only lines whose formula reads RATE ask for a rate', () => {
    expect(usesRate('TT * RATE / 100')).toBe(true);
    expect(usesRate('G * (1 + rate / 100)')).toBe(true);
    expect(usesRate('TT + C + TL')).toBe(false);
    expect(usesRate('RATED + 1')).toBe(false);
  });
  it('the estimating library menu has the template page and stays within 10 items', () => {
    const g = navGroups.find(x => x.key === 'estimation')!;
    expect(g.items.map(i => i.to)).toContain('/est-calc-templates');
    expect(g.items.length).toBeLessThanOrEqual(10);
  });
});

describe('estimate dialog defaults', () => {
  it('default rates are typed with the Vietnamese decimal comma (a dot is a thousands separator)', () => {
    expect([COMPAT_DEFAULTS.oh, COMPAT_DEFAULTS.profit, COMPAT_DEFAULTS.vat].map(v => parseNumber(v))).toEqual([6.5, 5.5, 8]);
    expect(parseNumber('6.5')).toBe(65); // why the defaults must not use a dot
  });
});
