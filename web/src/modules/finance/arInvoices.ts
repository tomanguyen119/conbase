import { parseNumber } from '../../utils/format';

/** Common Vietnamese VAT rates offered as a shortcut; the user can always type the VAT printed on the invoice. */
export const VAT_RATES = [0, 5, 8, 10] as const;

export const invoiceLabel = (series: string | null | undefined, no: string) => (series ? `${series}/${no}` : no);

/** VAT for a rate, rounded to whole dong (as printed on an e-invoice). */
export const vatOf = (subtotal: number, rate: number) => Math.round((subtotal * rate) / 100);

export type ArKind = 'CONTRACT' | 'OTHER';

export interface ArInvoiceForm {
  kind: ArKind; projectId: number | null; partnerId: number | null; contractId: number | null; claimId: number | null;
  series: string; no: string; date: string; due: string; subtotal: string; vat: string; desc: string;
}

/** Client check mirroring the server (ArInvoiceService.ValidateAsync); the server stays the authority for caps and duplicates. */
export function arInvoiceFormErrors(f: ArInvoiceForm, today: string): Record<string, string> {
  const e: Record<string, string> = {};
  if (!f.projectId) e.projectId = 'Chọn dự án.';
  if (f.kind === 'CONTRACT' && !f.contractId) e.contractId = 'Chọn hợp đồng chủ đầu tư.';
  if (!f.partnerId) e.partnerId = f.kind === 'CONTRACT' ? 'Chọn hợp đồng để xác định khách hàng.' : 'Chọn khách hàng.';
  if (!f.no.trim()) e.invoiceNo = 'Nhập số hóa đơn.';
  else if (f.no.trim().length > 50) e.invoiceNo = 'Tối đa 50 ký tự.';
  if (f.series.trim().length > 20) e.invoiceSeries = 'Tối đa 20 ký tự.';
  if (!f.date) e.invoiceDate = 'Nhập ngày hóa đơn.';
  else if (f.date > today) e.invoiceDate = 'Ngày hóa đơn không được ở tương lai.';
  if (f.due && f.date && f.due < f.date) e.dueDate = 'Hạn thanh toán phải từ ngày hóa đơn.';
  const sub = parseNumber(f.subtotal);
  if (sub == null || sub <= 0 || !Number.isInteger(sub)) e.subtotalAmount = 'Tiền hàng phải > 0 và tính bằng đồng.';
  const vat = f.vat.trim() ? parseNumber(f.vat) : 0;
  if (vat == null || vat < 0 || !Number.isInteger(vat)) e.vatAmount = 'Tiền thuế phải ≥ 0 và tính bằng đồng.';
  else if (sub != null && sub > 0 && vat > sub) e.vatAmount = 'Tiền thuế không được lớn hơn tiền hàng.';
  if (f.desc.length > 1000) e.description = 'Tối đa 1000 ký tự.';
  return e;
}

/** What is still invoiceable (before VAT) on the claim / contract shown in the detail, this invoice excluded. Null when not applicable. */
export function headroom(d: { contractValue: number | null; contractInvoiced: number | null; claimGross: number | null; claimInvoiced: number | null }) {
  return {
    contract: d.contractValue != null && d.contractValue > 0 ? d.contractValue - (d.contractInvoiced ?? 0) : null,
    claim: d.claimGross != null ? d.claimGross - (d.claimInvoiced ?? 0) : null,
  };
}
