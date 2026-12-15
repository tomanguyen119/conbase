import type { PackageableBoqItem, WorkPackageDetail, WorkPackageInput } from '../../types/procurement';
import { fmtNumber, parseNumber } from '../../utils/format';

/** A package line in the form: a work item taken from the estimate, or a new item typed in. */
export type FormRow =
  | { key: number; kind: 'boq'; boqItemId: number; itemNo: string; description: string; uomCode: string | null; unitPrice: number; boqNo: string | null; quantity: string; note: string }
  | { key: number; kind: 'new'; itemNo: string; description: string; uomId: string; unitPrice: string; quantity: string; note: string };

let seq = 0;
const nextKey = () => ++seq;

export function rowsFromPackage(wp: WorkPackageDetail): FormRow[] {
  return wp.items.map(i => i.isCustom || i.boqItemId == null
    ? { key: nextKey(), kind: 'new', itemNo: i.itemNo, description: i.description, uomId: i.uomId?.toString() ?? '', unitPrice: String(i.unitPrice), quantity: String(i.quantity), note: i.note ?? '' }
    : { key: nextKey(), kind: 'boq', boqItemId: i.boqItemId, itemNo: i.itemNo, description: i.description, uomCode: i.uomCode, unitPrice: i.unitPrice, boqNo: null, quantity: String(i.quantity), note: i.note ?? '' });
}

export function rowFromEstimate(b: PackageableBoqItem): FormRow {
  return { key: nextKey(), kind: 'boq', boqItemId: b.id, itemNo: b.itemNo, description: b.description, uomCode: b.uomCode, unitPrice: b.unitPrice, boqNo: b.boqNo,
    quantity: b.remaining > 0 ? String(b.remaining) : '', note: '' };
}

export const newRow = (): FormRow => ({ key: nextKey(), kind: 'new', itemNo: '', description: '', uomId: '', unitPrice: '', quantity: '', note: '' });

/** Request body for the rows (order kept, so server errors items[n].x map back to row n). */
export function itemsBody(rows: FormRow[]): WorkPackageInput['items'] {
  return rows.map(r => r.kind === 'boq'
    ? { boqItemId: r.boqItemId, quantity: parseNumber(r.quantity)!, note: r.note.trim() || null }
    : { boqItemId: null, itemNo: r.itemNo.trim() || null, description: r.description.trim(), uomId: Number(r.uomId), unitPrice: parseNumber(r.unitPrice)!,
        quantity: parseNumber(r.quantity)!, note: r.note.trim() || null });
}

/** Client-side checks mirroring the API (the API checks again, with the estimate quantity still free). */
export function validateRows(rows: FormRow[], remaining: (boqItemId: number) => number | undefined): Record<string, string> {
  const fe: Record<string, string> = {};
  if (rows.length === 0) fe.items = 'Lấy ít nhất một hạng mục từ dự toán hoặc thêm hạng mục mới.';
  rows.forEach((r, n) => {
    const q = parseNumber(r.quantity);
    if (!(q! > 0)) fe[`items[${n}].quantity`] = 'Khối lượng > 0';
    if (r.kind === 'boq') {
      const left = remaining(r.boqItemId);
      if (q != null && left != null && q > left) fe[`items[${n}].quantity`] = `Vượt khối lượng dự toán còn lại (${fmtNumber(left)})`;
    } else {
      if (!r.description.trim()) fe[`items[${n}].description`] = 'Nhập mô tả công việc';
      if (!r.uomId) fe[`items[${n}].uomId`] = 'Chọn ĐVT';
      const p = parseNumber(r.unitPrice);
      if (p == null || p < 0) fe[`items[${n}].unitPrice`] = 'Đơn giá ≥ 0';
    }
  });
  const nos = rows.filter(r => r.kind === 'new' && r.itemNo.trim()).map(r => r.itemNo.trim().toLowerCase());
  rows.forEach((r, n) => { if (r.kind === 'new' && r.itemNo.trim() && nos.filter(x => x === r.itemNo.trim().toLowerCase()).length > 1) fe[`items[${n}].itemNo`] = 'Số hiệu bị trùng'; });
  return fe;
}

export function rowsTotal(rows: FormRow[]) {
  return rows.reduce((s, r) => s + (parseNumber(r.quantity) ?? 0) * (r.kind === 'boq' ? r.unitPrice : parseNumber(r.unitPrice) ?? 0), 0);
}
