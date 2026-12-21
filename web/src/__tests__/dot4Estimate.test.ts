import { describe, expect, it } from 'vitest';
import { adjusted, fromDraft, gross, preview, toInput } from '../modules/estimation/analysisModel';
import { estimateBody } from '../modules/estimation/EstimateCalcDialogs';
import { buildUpAllowed, emptyBuildUp, newCrew, toBuildUpInput } from '../modules/estimation/library/priceBuildUpModel';
import { overheadLine } from '../modules/finance/CostControlCards';
import { toVariableInput } from '../pages/estimation/CalcTemplatePages';
import type { AnalysisDraftComponent, CalcVariableKind } from '../types/estimation';

const draft = (id: number, type: string, cons: number, price: number, wastagePct: number | null = null): AnalysisDraftComponent => ({
  resourceId: id, componentType: type, resourceCode: `R${id}`, resourceName: `Tài nguyên ${id}`, uomText: 'kg', normConsumption: cons, consumption: cons,
  priceMode: 'PRICESET', unitPrice: price, priceSetId: 7, priceSetCode: 'BG1', priceMissing: false, wastagePct,
});

describe('D4-01 tổng mức đầu tư – template inputs entered by the enterprise', () => {
  const vars = [
    { variableCode: 'GTB', variableName: 'Chi phí thiết bị', valueKind: 'AMOUNT' as CalcVariableKind, isRequired: true },
    { variableCode: 'GK', variableName: 'Chi phí khác', valueKind: 'AMOUNT' as CalcVariableKind, isRequired: false },
    { variableCode: 'IXD', variableName: 'Chỉ số giá xây dựng', valueKind: 'INDEX' as CalcVariableKind, isRequired: true },
  ];
  it('nothing is prefilled: required inputs and the price index must be entered', () => {
    const r = estimateBody(9, 'BUDGET', 2, [], {}, vars, {});
    expect(r.body).toBeNull();
    expect(r.errors['values.GTB']).toBe('Nhập chi phí thiết bị.');
    expect(r.errors['values.IXD']).toBe('Nhập chỉ số giá xây dựng.');
    expect(r.errors['values.GK']).toBeUndefined();
  });
  it('sends the typed values (Vietnamese number format); an optional input left empty is not sent', () => {
    const r = estimateBody(9, 'BUDGET', 2, [], {}, vars, { GTB: '1.500.000', IXD: '1,05' });
    expect(r.body?.values).toEqual({ GTB: 1_500_000, IXD: 1.05 });
  });
  it('refuses a price index of 0 and a negative amount', () => {
    const r = estimateBody(9, 'BUDGET', 2, [], {}, vars, { GTB: '-1', IXD: '0' });
    expect(r.errors['values.GTB']).toBe('Giá trị không được âm.');
    expect(r.errors['values.IXD']).toBe('Chỉ số giá phải lớn hơn 0.');
  });
  it('a template without inputs sends the same body as before (no values)', () => {
    expect(estimateBody(9, 'BUDGET', 2, [], {}).body).toEqual({ boqId: 9, estimateType: 'BUDGET', overheadPct: 0, profitPct: 0, vatPct: 0, calcTemplateId: 2, rates: null });
  });
  it('a price index variable is always required when saved', () => {
    expect(toVariableInput([{ k: 1, variableCode: ' ixd ', variableName: ' Chỉ số ', valueKind: 'INDEX' as CalcVariableKind, isRequired: false, note: '' }]))
      .toEqual([{ variableCode: 'IXD', variableName: 'Chỉ số', valueKind: 'INDEX' as CalcVariableKind, isRequired: true, note: null }]);
  });
});

describe('D4-01 material wastage in the unit price analysis', () => {
  it('applies the norm wastage to materials only and sends the rate shown', () => {
    const lines = [fromDraft(draft(1, 'MATERIAL', 1, 600_000, 2)), fromDraft(draft(2, 'LABOR', 0.5, 4_000))];
    expect(gross(lines[0])).toBeCloseTo(1.02, 10);
    expect(preview(lines, { material: '1', labor: '1', equipment: '1' }).material).toBe(612_000);
    const r = toInput(lines);
    expect(r.errors).toEqual({});
    expect(r.components.map(c => c.wastagePct)).toEqual([2, null]);
  });
  it('a rate other than the norm\'s needs an adjust reason; an empty rate is sent as none (0)', () => {
    const l = { ...fromDraft(draft(1, 'MATERIAL', 1, 100, 2)), wastagePct: '' };
    expect(adjusted(l)).toBe(true);
    expect(toInput([l]).errors['components[0].adjustReason']).toMatch(/hao hụt khác định mức/);
    expect(toInput([{ ...l, adjustReason: 'Thi công trong nhà' }]).components[0].wastagePct).toBe(0);
  });
  it('rejects a rate above 100 %', () => {
    const l = { ...fromDraft(draft(1, 'MATERIAL', 1, 100)), wastagePct: '150', adjustReason: 'x' };
    expect(toInput([l]).errors['components[0].wastagePct']).toMatch(/0 đến 100%/);
  });
});

describe('D4-01 machine shift / labour price build-up form', () => {
  it('requires the resource and the crew, and keeps empty figures empty (the server says which is required)', () => {
    const f = { ...emptyBuildUp('MACHINE'), crew: [newCrew()] };
    const r = toBuildUpInput(f);
    expect(r.input).toBeNull();
    expect(Object.keys(r.errors).sort()).toEqual(['crew[0].laborResourceId', 'crew[0].quantity', 'resourceId']);
    const ok = toBuildUpInput({ ...emptyBuildUp('MACHINE'), resourceId: 5, originalPrice: '1.200.000.000', depreciationPct: '12,5', shiftsPerYear: 'abc' });
    expect(ok.errors).toEqual({ shiftsPerYear: 'Không phải là số.' });
  });
  it('a labour build-up sends only labour figures', () => {
    const r = toBuildUpInput({ ...emptyBuildUp('LABOR'), resourceId: 3, baseWage: '5.000.000', gradeCoef: '2', allowancePct: '10', workingDays: '25', originalPrice: '9' });
    expect(r.input).toMatchObject({ kind: 'LABOR', baseWage: 5_000_000, gradeCoef: 2, allowancePct: 10, allowanceAmount: null, workingDays: 25, originalPrice: null, crew: null });
  });
  it('only a draft company book with an effective date takes a build-up', () => {
    expect(buildUpAllowed({ sourceType: 'ENTERPRISE_PLANNED', status: 'DRAFT', periodFrom: '2026-01-01' })).toBe(true);
    expect(buildUpAllowed({ sourceType: 'GOV_PUBLISHED', status: 'DRAFT', periodFrom: '2026-01-01' })).toBe(false);
    expect(buildUpAllowed({ sourceType: 'PROJECT_INTERNAL', status: 'DRAFT', periodFrom: null })).toBe(false);
    expect(buildUpAllowed({ sourceType: 'ENTERPRISE_PLANNED', status: 'PUBLISHED', periodFrom: '2026-01-01' })).toBe(false);
  });
});

describe('D4-01 overhead of the estimate into the budget', () => {
  it('defaults to the project as a whole, or a WBS item, or allocation by direct cost', () => {
    expect(overheadLine(' C ', 4, '')).toEqual({ lineCode: 'C', costCodeId: 4 });
    expect(overheadLine('C', 4, '12')).toEqual({ lineCode: 'C', costCodeId: 4, wbsItemId: 12 });
    expect(overheadLine('C', 4, 'DIRECT_COST')).toEqual({ lineCode: 'C', costCodeId: 4, allocation: 'DIRECT_COST' });
  });
});
