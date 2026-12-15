import { parseNumber } from '../../utils/format';
import { csvCell } from './bankBook';

/** Common Vietnamese VAT rates offered as a shortcut; the user can always type the VAT printed on the invoice. */
export const VAT_RATES = [0, 5, 8, 10] as const;
/** Rate codes of an invoice line (server: VatRateCode.All), in the order of the output VAT register. */
export const VAT_CODES = ['KCT', 'KKKNT', '0', '5', '8', '10', 'KHAC'] as const;
export const MAX_LINES = 200;

export const invoiceLabel = (series: string | null | undefined, no: string) => (series ? `${series}/${no}` : no);

/** VAT for a rate, rounded to whole dong half away from zero (as the server: a decrease gives a negative VAT). */
export const vatOf = (amount: number, rate: number) => Math.sign(amount) * Math.round((Math.abs(amount) * rate) / 100) || 0;

const percentOf = (code: string) => (code === '5' || code === '8' || code === '10' ? Number(code) : null);
export const noVat = (code: string) => code === '0' || code === 'KCT' || code === 'KKKNT';

export type ArKind = 'CONTRACT' | 'OTHER';
/** ORIGINAL: a new invoice; ADJUSTMENT / REPLACEMENT: made from a posted invoice. */
export type ArDocKind = 'ORIGINAL' | 'ADJUSTMENT' | 'REPLACEMENT';

export interface ArLineForm { desc: string; uom: string; qty: string; price: string; amount: string; rate: string; vat: string }
export const emptyLine = (rate = '10'): ArLineForm => ({ desc: '', uom: '', qty: '', price: '', amount: '', rate, vat: '' });

/** Rate code of an amount pair (for prefilling from a contract rate): 10 / 8 / 5 % when it matches, 0 without VAT, else KHAC. */
export function rateCodeOf(amount: number, vat: number): string {
  if (vat === 0) return '0';
  for (const p of [10, 8, 5]) if (amount !== 0 && vatOf(amount, p) === vat) return String(p);
  return 'KHAC';
}

/** Amount of a line: quantity × unit price rounded to whole dong when both are typed, else the typed amount. Null when not a number. */
export function lineAmount(l: ArLineForm): number | null {
  const q = l.qty.trim() ? parseNumber(l.qty) : null;
  const p = l.price.trim() ? parseNumber(l.price) : null;
  if (q != null && p != null) return Math.sign(q * p) * Math.round(Math.abs(q * p)) || 0;
  return l.amount.trim() ? parseNumber(l.amount) : null;
}

/** VAT of a line: computed for 5 / 8 / 10 %, 0 for 0 / KCT / KKKNT, typed for KHAC. */
export function lineVat(l: ArLineForm): number | null {
  const a = lineAmount(l);
  const pct = percentOf(l.rate);
  if (pct != null) return a == null ? null : vatOf(a, pct);
  if (noVat(l.rate)) return 0;
  return l.vat.trim() ? parseNumber(l.vat) : 0;
}

export function lineTotals(lines: ArLineForm[]) {
  let subtotal = 0, vat = 0;
  for (const l of lines) { subtotal += lineAmount(l) ?? 0; vat += lineVat(l) ?? 0; }
  return { subtotal, vat, total: subtotal + vat };
}

export interface ArInvoiceForm {
  kind: ArKind; docKind: ArDocKind; projectId: number | null; partnerId: number | null; contractId: number | null; claimId: number | null;
  series: string; no: string; date: string; due: string; desc: string; lines: ArLineForm[]; reason: string; agreement: string;
}

const isInt = (n: number) => Number.isInteger(n);

/** Client check mirroring the server (ArInvoiceService.ValidateAsync / NormalizeLines); the server stays the authority for caps and duplicates. */
export function arInvoiceFormErrors(f: ArInvoiceForm, today: string, originalDate?: string | null): Record<string, string> {
  const e: Record<string, string> = {};
  const derived = f.docKind !== 'ORIGINAL';
  const adjustment = f.docKind === 'ADJUSTMENT';
  if (!derived) {
    if (!f.projectId) e.projectId = 'Chọn dự án.';
    if (f.kind === 'CONTRACT' && !f.contractId) e.contractId = 'Chọn hợp đồng chủ đầu tư.';
    if (!f.partnerId) e.partnerId = f.kind === 'CONTRACT' ? 'Chọn hợp đồng để xác định khách hàng.' : 'Chọn khách hàng.';
  }
  if (!f.no.trim()) e.invoiceNo = 'Nhập số hóa đơn.';
  else if (f.no.trim().length > 50) e.invoiceNo = 'Tối đa 50 ký tự.';
  if (f.series.trim().length > 20) e.invoiceSeries = 'Tối đa 20 ký tự.';
  if (!f.date) e.invoiceDate = 'Nhập ngày hóa đơn.';
  else if (f.date > today) e.invoiceDate = 'Ngày hóa đơn không được ở tương lai.';
  else if (originalDate && f.date < originalDate) e.invoiceDate = 'Ngày hóa đơn phải từ ngày của hóa đơn gốc.';
  if (f.due && f.date && f.due < f.date) e.dueDate = 'Hạn thanh toán phải từ ngày hóa đơn.';
  if (f.desc.length > 1000) e.description = 'Tối đa 1000 ký tự.';
  if (derived && !f.reason.trim()) e.adjustmentReason = adjustment ? 'Nhập lý do điều chỉnh.' : 'Nhập lý do thay thế.';
  if (f.reason.length > 1000) e.adjustmentReason = 'Tối đa 1000 ký tự.';
  if (f.agreement.length > 200) e.agreementRef = 'Tối đa 200 ký tự.';

  if (f.lines.length === 0) e.lines = 'Thêm ít nhất một dòng hàng.';
  if (f.lines.length > MAX_LINES) e.lines = `Tối đa ${MAX_LINES} dòng hàng.`;
  f.lines.forEach((l, i) => {
    const k = (x: string) => `lines.${i}.${x}`;
    if (!l.desc.trim()) e[k('description')] = 'Nhập tên hàng hóa, dịch vụ.';
    else if (l.desc.length > 500) e[k('description')] = 'Tối đa 500 ký tự.';
    if (l.uom.length > 50) e[k('uomName')] = 'Tối đa 50 ký tự.';
    const q = l.qty.trim() ? parseNumber(l.qty) : null;
    if (l.qty.trim() && (q == null || (!adjustment && q < 0))) e[k('quantity')] = 'Số lượng không hợp lệ.';
    const p = l.price.trim() ? parseNumber(l.price) : null;
    if (l.price.trim() && (p == null || p < 0)) e[k('unitPrice')] = 'Đơn giá không hợp lệ.';
    const a = lineAmount(l);
    const v = lineVat(l);
    if (a == null || !isInt(a)) e[k('amount')] = 'Thành tiền phải là số đồng nguyên.';
    else if (a === 0 && !adjustment) e[k('amount')] = 'Thành tiền phải khác 0.';
    else if (a === 0 && (v ?? 0) === 0) e[k('amount')] = 'Dòng hàng chưa có số tiền.';
    if (l.rate === 'KHAC') {
      if (v == null || !isInt(v)) e[k('vatAmount')] = 'Tiền thuế phải là số đồng nguyên.';
      else if (!adjustment && v < 0) e[k('vatAmount')] = 'Tiền thuế phải ≥ 0.';
      else if (a != null && a !== 0 && Math.abs(v) > Math.abs(a)) e[k('vatAmount')] = 'Tiền thuế không được lớn hơn thành tiền.';
    }
  });
  const t = lineTotals(f.lines);
  if (!Object.keys(e).some(x => x.startsWith('lines'))) {
    if (adjustment) {
      if (t.subtotal === 0 && t.vat === 0) e.lines = 'Hóa đơn điều chỉnh phải có số tiền tăng hoặc giảm.';
    } else if (t.subtotal <= 0) e.lines = 'Tổng tiền hàng phải > 0.';
    else if (t.vat > t.subtotal) e.lines = 'Tổng tiền thuế không được lớn hơn tiền hàng.';
  }
  return e;
}

/** Lines as the API takes them (VAT sent only for KHAC; the server computes the others). */
export function linesBody(lines: ArLineForm[]) {
  return lines.map(l => ({
    description: l.desc.trim(), uomName: l.uom.trim() || null, quantity: l.qty.trim() ? parseNumber(l.qty) : null,
    unitPrice: l.price.trim() ? parseNumber(l.price) : null, amount: lineAmount(l) ?? 0, vatRateCode: l.rate, vatAmount: l.rate === 'KHAC' ? lineVat(l) : null,
  }));
}

/** What is still invoiceable (before VAT) on the claim / contract shown in the detail, this invoice excluded. Null when not applicable. */
export function headroom(d: { contractValue: number | null; contractInvoiced: number | null; claimGross: number | null; claimInvoiced: number | null }) {
  return {
    contract: d.contractValue != null && d.contractValue > 0 ? d.contractValue - (d.contractInvoiced ?? 0) : null,
    claim: d.claimGross != null ? d.claimGross - (d.claimInvoiced ?? 0) : null,
  };
}

/** The invoice's net amounts: its own plus its posted adjustments. */
export function netOf(d: { subtotalAmount: number; vatAmount: number; related: { invoiceKind: string; status: string; subtotalAmount: number; vatAmount: number }[] }) {
  const adj = d.related.filter(r => r.invoiceKind === 'ADJUSTMENT' && r.status === 'POSTED');
  const subtotal = d.subtotalAmount + adj.reduce((s, r) => s + r.subtotalAmount, 0);
  const vat = d.vatAmount + adj.reduce((s, r) => s + r.vatAmount, 0);
  return { subtotal, vat, total: subtotal + vat, adjustments: adj.length };
}

/** First and last day of the month of a date (yyyy-mm-dd), for the default period of the VAT register. */
export function monthOf(date: string) {
  const [y, m] = date.split('-').map(Number);
  const last = new Date(Date.UTC(y, m, 0)).getUTCDate();
  const mm = String(m).padStart(2, '0');
  return { from: `${y}-${mm}-01`, to: `${y}-${mm}-${String(last).padStart(2, '0')}` };
}

/** Section titles of the output VAT register (bảng kê hóa đơn, chứng từ hàng hóa, dịch vụ bán ra), by rate code. */
export const REGISTER_GROUP_TITLE: Record<string, string> = {
  KCT: 'Hàng hóa, dịch vụ không chịu thuế GTGT',
  KKKNT: 'Hàng hóa, dịch vụ không phải kê khai, tính nộp thuế GTGT',
  '0': 'Hàng hóa, dịch vụ chịu thuế suất thuế GTGT 0%',
  '5': 'Hàng hóa, dịch vụ chịu thuế suất thuế GTGT 5%',
  '8': 'Hàng hóa, dịch vụ chịu thuế suất thuế GTGT 8%',
  '10': 'Hàng hóa, dịch vụ chịu thuế suất thuế GTGT 10%',
  KHAC: 'Hàng hóa, dịch vụ tính thuế theo mức khác',
};

/** Note of a register row: what an adjustment / replacement invoice relates to. */
export function registerNote(r: { invoiceKind: string; originalSeries: string | null; originalNo: string | null }) {
  if (r.invoiceKind === 'ORIGINAL' || !r.originalNo) return '';
  return `${r.invoiceKind === 'ADJUSTMENT' ? 'Điều chỉnh' : 'Thay thế'} HĐ ${invoiceLabel(r.originalSeries, r.originalNo)}`;
}

/** The output VAT register as CSV (UTF-8 with BOM for Excel): one row per invoice and rate with its group, subtotals per group and the total; amounts as plain numbers. */
export function registerCsv(r: {
  from: string; to: string; amount: number; vatAmount: number; companyName: string; companyTaxCode: string | null;
  groups: { vatRateCode: string; amount: number; vatAmount: number; rows: { invoiceSeries: string | null; invoiceNo: string; invoiceDate: string; invoiceKind: string;
    originalSeries: string | null; originalNo: string | null; partnerName: string; partnerTaxCode: string | null; projectCode: string; amount: number; vatAmount: number }[] }[];
}): string {
  const rows: (string | number | null)[][] = [
    ['Bảng kê hóa đơn, chứng từ hàng hóa, dịch vụ bán ra', r.companyName, r.companyTaxCode ? `MST ${r.companyTaxCode}` : ''],
    ['Từ ngày', r.from, 'Đến ngày', r.to],
    [],
    ['STT', 'Nhóm thuế suất', 'Ký hiệu – số hóa đơn', 'Ngày', 'Tên người mua', 'MST người mua', 'Doanh thu chưa thuế', 'Thuế GTGT', 'Ghi chú', 'Dự án'],
  ];
  let stt = 0;
  for (const g of r.groups) {
    const title = REGISTER_GROUP_TITLE[g.vatRateCode] ?? g.vatRateCode;
    for (const x of g.rows) {
      stt += 1;
      rows.push([stt, title, invoiceLabel(x.invoiceSeries, x.invoiceNo), x.invoiceDate, x.partnerName, x.partnerTaxCode, x.amount, x.vatAmount, registerNote(x), x.projectCode]);
    }
    rows.push(['', `Tổng: ${title}`, '', '', '', '', g.amount, g.vatAmount, '', '']);
  }
  rows.push(['', 'Tổng doanh thu hàng hóa, dịch vụ bán ra', '', '', '', '', r.amount, r.vatAmount, '', '']);
  return '\uFEFF' + rows.map(x => x.map(csvCell).join(',')).join('\r\n') + '\r\n';
}
