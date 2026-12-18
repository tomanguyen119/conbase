import type { AnalysisComponentDto, AnalysisComponentInput, AnalysisDraftComponent } from '../../types/estimation';
import { parseSheetNumber } from './sheetModel';

/**
 * Unit price analysis in the browser (docs/19 §5.6) – pure functions, unit-tested. Numbers stay text while typing; the preview here is for display only:
 * the server resolves price-book prices itself and recomputes the unit price exactly when saving.
 */
export interface AnalysisLine {
  k: number; resourceId: number; componentType: string; resourceCode: string; resourceName: string; uomText: string;
  normConsumption: number | null; consumption: string; priceMode: 'PRICESET' | 'MANUAL';
  /** PRICESET: the price found in the BOQ's price books (null = none has it); MANUAL: the typed price. */
  unitPrice: string; priceSetCode: string | null; priceMissing: boolean; manualReason: string; adjustReason: string;
}
export interface Coefs { material: string; labor: string; equipment: string }
export interface UnitCostPreview { material: number; labor: number; equipment: number; unitPrice: number }

let lk = 0;
/** Typed-number text in the Vietnamese format (decimal comma), so "1.025" is never read back as one thousand and twenty-five. */
export const txt = (v: number | null | undefined) => (v == null ? '' : String(v).replace('.', ','));

export function fromSaved(c: AnalysisComponentDto): AnalysisLine {
  return {
    k: ++lk, resourceId: c.resourceId, componentType: c.componentType, resourceCode: c.resourceCode, resourceName: c.resourceName, uomText: c.uomText,
    normConsumption: c.normConsumption, consumption: txt(c.consumption), priceMode: c.priceMode === 'MANUAL' ? 'MANUAL' : 'PRICESET', unitPrice: txt(c.unitPrice),
    priceSetCode: c.priceSetCode, priceMissing: false, manualReason: c.manualReason ?? '', adjustReason: c.adjustReason ?? '',
  };
}

/** A component proposed by the server (from a norm or a picked resource). A resource no price book has starts as a typed price, still to be filled. */
export function fromDraft(c: AnalysisDraftComponent): AnalysisLine {
  return {
    k: ++lk, resourceId: c.resourceId, componentType: c.componentType, resourceCode: c.resourceCode, resourceName: c.resourceName, uomText: c.uomText,
    normConsumption: c.normConsumption, consumption: txt(c.consumption), priceMode: c.priceMissing ? 'MANUAL' : 'PRICESET', unitPrice: c.priceMissing ? '' : txt(c.unitPrice),
    priceSetCode: c.priceSetCode, priceMissing: c.priceMissing, manualReason: '', adjustReason: '',
  };
}

const num = (s: string): number | null => { const v = parseSheetNumber(s); return v === null || v === '' ? null : Number(v); };
/** Half away from zero at 4 decimals, as the server rounds unit costs (display only). */
export const round4 = (v: number) => Math.sign(v) * Math.round(Math.abs(v) * 10_000 + 1e-9) / 10_000;

export function preview(lines: AnalysisLine[], coefs: Coefs): UnitCostPreview {
  let vl = 0, nc = 0, m = 0;
  for (const l of lines) {
    const v = (num(l.consumption) ?? 0) * (num(l.unitPrice) ?? 0);
    if (l.componentType === 'MATERIAL') vl += v; else if (l.componentType === 'LABOR') nc += v; else if (l.componentType === 'EQUIPMENT') m += v;
  }
  const c = (s: string) => num(s) ?? 1;
  const material = round4(vl * c(coefs.material)), labor = round4(nc * c(coefs.labor)), equipment = round4(m * c(coefs.equipment));
  return { material, labor, equipment, unitPrice: material + labor + equipment };
}

/** True when the consumption was changed from the norm's (a reason is then required). */
export const adjusted = (l: AnalysisLine) => l.normConsumption != null && num(l.consumption) !== l.normConsumption;

/** Checks the lines as the server will (same messages, keyed like the server's field errors) and builds the request body. */
export function toInput(lines: AnalysisLine[]): { components: AnalysisComponentInput[]; errors: Record<string, string> } {
  const errors: Record<string, string> = {};
  const seen = new Set<number>();
  const components = lines.map((l, i) => {
    const e = (f: string, m: string) => { errors[`components[${i}].${f}`] ??= `Hao phí ${i + 1}: ${m}`; };
    if (seen.has(l.resourceId)) errors.components = 'Một tài nguyên chỉ xuất hiện một lần trong phân tích.';
    seen.add(l.resourceId);
    const cons = parseSheetNumber(l.consumption);
    if (cons === null || cons === '' || cons.startsWith('-')) e('consumption', 'hao phí không hợp lệ.');
    else if (cons.includes('.') && cons.length - cons.indexOf('.') - 1 > 6) e('consumption', 'hao phí tối đa 6 chữ số thập phân.');
    if (adjusted(l) && !l.adjustReason.trim()) e('adjustReason', `${l.resourceName}: hao phí khác định mức – ghi lý do điều chỉnh.`);
    let price: number | null = null;
    if (l.priceMode === 'MANUAL') {
      const p = parseSheetNumber(l.unitPrice);
      if (p === null || p === '' || p.startsWith('-')) e('unitPrice', `${l.resourceName}: nhập đơn giá.`);
      else price = Number(p);
      if (l.manualReason.trim().length < 5) e('manualReason', `${l.resourceName}: giá nhập tay cần lý do (ít nhất 5 ký tự).`);
    } else if (l.priceMissing) e('priceMode', `${l.resourceName}: không có giá trong các bộ giá áp dụng cho BOQ – nhập giá tay kèm lý do hoặc thêm bộ giá.`);
    return {
      resourceId: l.resourceId, componentType: l.componentType, consumption: num(l.consumption) ?? 0, priceMode: l.priceMode, unitPrice: price,
      normConsumption: l.normConsumption, manualReason: l.priceMode === 'MANUAL' ? l.manualReason.trim() || null : null, adjustReason: l.adjustReason.trim() || null,
    };
  });
  return { components, errors };
}
