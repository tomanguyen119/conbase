import type { ApInvoiceLineDto, ApInvoiceLineInput, ApInvoiceMatchInput } from '../../types/finance';
import { parseNumber } from '../../utils/format';

/** Helpers for supplier invoice lines (typed as printed on the invoice; optional; negative = discount). */
const qtyFmt = new Intl.NumberFormat('vi-VN', { maximumFractionDigits: 3 });
export const fmtQty = (v: number | null | undefined) => (v == null ? '—' : qtyFmt.format(v));
/** Rounds to the đồng, half away from zero (as the server does). */
export const roundDong = (v: number) => Math.sign(v) * Math.round(Math.abs(v));

export interface LineDraft {
  key: string; description: string; uom: string; quantity: string; unitPrice: string; vatRate: string; amount: string;
  /** Kept as is when the draft invoice is saved again (cleared when the order changes). */
  matches: ApInvoiceMatchInput[];
}

let seq = 0;
export const newKey = () => `l${++seq}`;
export const numText = (v: number | null | undefined) => (v == null ? '' : String(v).replace('.', ','));

export const blankLine = (vatRate = '10'): LineDraft => ({ key: newKey(), description: '', uom: '', quantity: '', unitPrice: '', vatRate, amount: '', matches: [] });

export const toDrafts = (lines: ApInvoiceLineDto[]): LineDraft[] => lines.map(l => ({
  key: newKey(), description: l.description, uom: l.uomText ?? '', quantity: numText(l.quantity), unitPrice: numText(l.unitPrice), vatRate: numText(l.vatRate),
  amount: numText(l.amount), matches: l.matches.map(m => ({ poLineId: m.poLineId, quantity: m.quantity, amount: m.amount })),
}));

const lineVat = (d: LineDraft) => {
  const amount = parseNumber(d.amount), rate = parseNumber(d.vatRate);
  return amount == null || rate == null ? 0 : roundDong(amount * rate / 100);
};

export function lineTotals(lines: LineDraft[]) {
  return { amount: lines.reduce((s, l) => s + (parseNumber(l.amount) ?? 0), 0), vat: lines.reduce((s, l) => s + lineVat(l), 0) };
}

/** Validates the drafts; returns the request lines or an error message. */
export function buildLines(lines: LineDraft[]): ApInvoiceLineInput[] | string {
  const out: ApInvoiceLineInput[] = [];
  for (const [n, l] of lines.entries()) {
    const amount = parseNumber(l.amount), qty = parseNumber(l.quantity), price = parseNumber(l.unitPrice), rate = parseNumber(l.vatRate);
    if (!l.description.trim()) return `Dòng ${n + 1}: nhập tên hàng hóa, dịch vụ như trên hóa đơn.`;
    if (amount == null || amount === 0) return `Dòng ${n + 1}: thành tiền phải khác 0 (dòng chiết khấu ghi số âm).`;
    if (qty != null && qty <= 0) return `Dòng ${n + 1}: số lượng phải > 0 (bỏ trống nếu hóa đơn không ghi).`;
    if (price != null && price < 0) return `Dòng ${n + 1}: đơn giá không được âm.`;
    if (rate != null && (rate < 0 || rate > 100)) return `Dòng ${n + 1}: thuế suất không hợp lệ.`;
    out.push({ description: l.description.trim(), uomText: l.uom.trim() || null, quantity: qty, unitPrice: price, vatRate: rate, amount, vatAmount: null,
      matches: amount > 0 ? l.matches : [] });
  }
  return out;
}

