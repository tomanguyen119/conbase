import { parseNumber } from '../../utils/format';

export interface ExpenseForm {
  overhead: boolean; projectId: number | null; projectLabel: string | null; partnerId: number | null; partnerLabel: string | null; category: string; costCodeId: string;
  expenseDate: string; periodFrom: string; periodTo: string; dueDate: string; invoiceSeries: string; invoiceNo: string; invoiceDate: string; description: string;
  subtotal: string; vat: string;
}

/** Client-side checks mirroring the server (which checks again): field → message. Dates are ISO yyyy-mm-dd, compared as strings. */
export function expenseFormErrors(f: ExpenseForm, today: string): Record<string, string> {
  const e: Record<string, string> = {};
  if (!f.overhead && !f.projectId) e.projectId = 'Chọn dự án, hoặc chọn "Chi phí chung của công ty".';
  if (!f.partnerId) e.partnerId = 'Chọn đơn vị nhận tiền.';
  if (!f.category) e.category = 'Chọn loại chi phí.';
  if (!f.description.trim()) e.description = 'Nhập nội dung chi phí.';
  if (!f.expenseDate) e.expenseDate = 'Nhập ngày phát sinh.';
  else if (f.expenseDate > today) e.expenseDate = 'Ngày phát sinh không được ở tương lai.';
  if (f.periodFrom && f.periodTo && f.periodFrom > f.periodTo) e.periodTo = 'Ngày kết thúc phải sau ngày bắt đầu.';
  if (!f.invoiceNo.trim() && (f.invoiceSeries.trim() || f.invoiceDate)) e.invoiceNo = 'Nhập số hóa đơn khi có ký hiệu hoặc ngày hóa đơn.';
  if (f.invoiceDate && f.invoiceDate > today) e.invoiceDate = 'Ngày hóa đơn không được ở tương lai.';
  const sub = parseNumber(f.subtotal);
  const vat = f.vat.trim() ? parseNumber(f.vat) : 0;
  if (!(sub != null && sub > 0)) e.subtotalAmount = 'Số tiền trước thuế phải > 0.';
  else if (!Number.isInteger(sub)) e.subtotalAmount = 'Số tiền tính bằng đồng (không có phần lẻ).';
  if (vat == null || vat < 0 || (sub != null && vat > sub) || !Number.isInteger(vat)) e.vatAmount = 'Tiền thuế GTGT không hợp lệ.';
  return e;
}

/** Form fields whose error is reported under another key (client check and API use the API names). */
const ERROR_KEY: Partial<Record<keyof ExpenseForm, string>> = {
  subtotal: 'subtotalAmount', vat: 'vatAmount', overhead: 'projectId', projectLabel: 'projectId', partnerLabel: 'partnerId',
};

/** Editing a field clears its own message; the general message and other fields' messages stay. Returns the same object when nothing changes. */
export function clearEditedErrors(errs: Record<string, string>, edited: (keyof ExpenseForm)[]): Record<string, string> {
  const keys = edited.map(k => ERROR_KEY[k] ?? k);
  if (!keys.some(k => k in errs)) return errs;
  return Object.fromEntries(Object.entries(errs).filter(([k]) => !keys.includes(k)));
}
