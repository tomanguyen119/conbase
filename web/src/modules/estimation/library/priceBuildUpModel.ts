import type { BuildUpKind, PriceBuildUpDto, PriceBuildUpInput } from '../../../types/estLibrary';
import { parseSheetNumber } from '../sheetModel';

/**
 * Giá ca máy / đơn giá nhân công (D4-01) in the browser – the form as typed text and its conversion to the request body. Every figure is the
 * enterprise's own: nothing is prefilled. The server checks the ranges again and computes the price; this only catches text that is not a number.
 */
export interface CrewForm { k: number; laborResourceId: number | null; label: string | null; quantity: string }
export interface BuildUpForm {
  kind: BuildUpKind; resourceId: number | null; resourceLabel: string | null;
  originalPrice: string; salvageValue: string; depreciationPct: string; repairPct: string; otherPct: string; shiftsPerYear: string; fuelAuxCoef: string;
  crew: CrewForm[];
  baseWage: string; gradeCoef: string; allowancePct: string; allowanceAmount: string; workingDays: string;
  legalDocumentId: number | null; note: string;
}

let ck = 0;
const t = (v: number | null | undefined) => (v == null ? '' : String(v).replace('.', ','));

export const emptyBuildUp = (kind: BuildUpKind): BuildUpForm => ({
  kind, resourceId: null, resourceLabel: null, originalPrice: '', salvageValue: '', depreciationPct: '', repairPct: '', otherPct: '', shiftsPerYear: '',
  fuelAuxCoef: '', crew: [], baseWage: '', gradeCoef: '', allowancePct: '', allowanceAmount: '', workingDays: '', legalDocumentId: null, note: '',
});

export const fromBuildUp = (b: PriceBuildUpDto): BuildUpForm => ({
  kind: b.kind, resourceId: b.resourceId, resourceLabel: `${b.resourceCode} – ${b.resourceName} (${b.uomText})`,
  originalPrice: t(b.originalPrice), salvageValue: t(b.salvageValue), depreciationPct: t(b.depreciationPct), repairPct: t(b.repairPct), otherPct: t(b.otherPct),
  shiftsPerYear: t(b.shiftsPerYear), fuelAuxCoef: t(b.fuelAuxCoef),
  crew: b.crew.map(c => ({ k: ++ck, laborResourceId: c.laborResourceId, label: `${c.resourceCode} – ${c.resourceName}`, quantity: t(c.quantity) })),
  baseWage: t(b.baseWage), gradeCoef: t(b.gradeCoef), allowancePct: t(b.allowancePct), allowanceAmount: t(b.allowanceAmount), workingDays: t(b.workingDays),
  legalDocumentId: b.legalDocumentId, note: b.note ?? '',
});

export const newCrew = (): CrewForm => ({ k: ++ck, laborResourceId: null, label: null, quantity: '' });

/** The request body, or the field errors (keyed like the server's). Empty stays null – the server says which figure is required. */
export function toBuildUpInput(f: BuildUpForm): { input: PriceBuildUpInput | null; errors: Record<string, string> } {
  const errors: Record<string, string> = {};
  if (f.resourceId == null) errors.resourceId = f.kind === 'MACHINE' ? 'Chọn máy thi công.' : 'Chọn loại nhân công.';
  const n = (field: string, s: string): number | null => {
    const v = parseSheetNumber(s);
    if (v === '') return null;
    if (v === null) { errors[field] = 'Không phải là số.'; return null; }
    return Number(v);
  };
  const machine = f.kind === 'MACHINE';
  const crew = machine ? f.crew.map((c, i) => {
    if (c.laborResourceId == null) errors[`crew[${i}].laborResourceId`] = `Thợ điều khiển ${i + 1}: chọn loại nhân công.`;
    const q = n(`crew[${i}].quantity`, c.quantity);
    if (q == null && !errors[`crew[${i}].quantity`]) errors[`crew[${i}].quantity`] = `Thợ điều khiển ${i + 1}: nhập số người/ca.`;
    return { laborResourceId: c.laborResourceId ?? 0, quantity: q ?? 0 };
  }) : null;
  const input: PriceBuildUpInput = {
    kind: f.kind,
    originalPrice: machine ? n('originalPrice', f.originalPrice) : null, salvageValue: machine ? n('salvageValue', f.salvageValue) : null,
    depreciationPct: machine ? n('depreciationPct', f.depreciationPct) : null, repairPct: machine ? n('repairPct', f.repairPct) : null,
    otherPct: machine ? n('otherPct', f.otherPct) : null, shiftsPerYear: machine ? n('shiftsPerYear', f.shiftsPerYear) : null,
    fuelAuxCoef: machine ? n('fuelAuxCoef', f.fuelAuxCoef) : null, crew,
    baseWage: machine ? null : n('baseWage', f.baseWage), gradeCoef: machine ? null : n('gradeCoef', f.gradeCoef),
    allowancePct: machine ? null : n('allowancePct', f.allowancePct), allowanceAmount: machine ? null : n('allowanceAmount', f.allowanceAmount),
    workingDays: machine ? null : n('workingDays', f.workingDays),
    legalDocumentId: f.legalDocumentId, note: f.note.trim() || null,
  };
  return Object.keys(errors).length ? { input: null, errors } : { input, errors };
}

/** Only company books in draft with an effective date take a build-up (the server says the same). */
export const buildUpAllowed = (set: { sourceType: string; status: string; periodFrom: string | null }) =>
  (set.sourceType === 'ENTERPRISE_PLANNED' || set.sourceType === 'PROJECT_INTERNAL') && set.status === 'DRAFT' && !!set.periodFrom;
