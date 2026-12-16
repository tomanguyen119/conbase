import type { Tone } from '../../design-system/Badge';

type L = Record<string, { label: string; tone: Tone }>;

export const glKind: L = {
  AUTO: { label: 'Tự động', tone: 'info' }, REVERSAL: { label: 'Đảo', tone: 'warning' }, OPENING: { label: 'Số dư đầu kỳ', tone: 'primary' },
  MANUAL: { label: 'Thủ công', tone: 'neutral' }, CLOSING: { label: 'Kết chuyển', tone: 'success' },
};
export const glRunStatus: L = { RUNNING: { label: 'Đang chạy', tone: 'info' }, DONE: { label: 'Hoàn thành', tone: 'success' }, FAILED: { label: 'Lỗi', tone: 'danger' } };
export const glRunMode: Record<string, string> = { HISTORY: 'Định khoản lịch sử', AUTO: 'Tự động định kỳ', MANUAL: 'Chạy tay' };
export const glNature: Record<string, string> = { DEBIT: 'Dư Nợ', CREDIT: 'Dư Có', BOTH: 'Lưỡng tính' };
export const glIssueCode: Record<string, string> = {
  ROLE_MISSING: 'Thiếu tài khoản', UNBALANCED: 'Không cân', PERIOD_CLOSED: 'Kỳ đã khóa', FX_NOT_SUPPORTED: 'Ngoại tệ', FX_RATE_MISSING: 'Thiếu tỷ giá',
};
export const glSource: Record<string, string> = {
  AR_INVOICE: 'Hóa đơn bán ra', AP_INVOICE: 'Hóa đơn mua vào', PAYMENT_CLAIM: 'Hồ sơ thanh toán', EXPENSE: 'Phiếu chi phí', PAYMENT_VOUCHER: 'Phiếu chi',
  RECEIPT_VOUCHER: 'Phiếu thu', CASH_VOUCHER: 'Phiếu thu / chi khác', BANK_TXN: 'Giao dịch ngân hàng', STOCK_DOC: 'Phiếu kho',
  DEPRECIATION_RUN: 'Trích khấu hao', PROJECT_LEDGER: 'Sổ chi phí dự án', GL_CLOSING: 'Kết chuyển cuối kỳ',
};

/** Screen of the document an automatic entry was posted from (none for sources without their own page). */
export function glSourcePath(sourceType: string | null, sourceId: number | null): string | null {
  if (!sourceType || !sourceId) return null;
  if (sourceType === 'GL_CLOSING') return '/gl/closing';
  const base: Record<string, string> = {
    AR_INVOICE: 'ar-invoices', AP_INVOICE: 'ap-invoices', PAYMENT_CLAIM: 'payment-claims', EXPENSE: 'expense-requests', RECEIPT_VOUCHER: 'receipt-vouchers',
    CASH_VOUCHER: 'cash-vouchers', STOCK_DOC: 'stock-documents', DEPRECIATION_RUN: 'equipment-depreciation',
  };
  return base[sourceType] ? `/${base[sourceType]}/${sourceId}` : null;
}

export const glClosingStep: Record<string, string> = {
  FX: 'Đánh giá lại số dư ngoại tệ', PROD: 'Kết chuyển chi phí sản xuất (sang 154 / 631)', WIPEND: 'Chi phí dở dang cuối kỳ (631 → 154)', COGS: 'Giá vốn công trình', VAT: 'Khấu trừ thuế GTGT', CIT: 'Thuế TNDN', PL: 'Kết chuyển doanh thu, chi phí', RESULT: 'Kết chuyển lãi / lỗ',
  CARRY: 'Chuyển lợi nhuận sang lũy kế',
};
export const glClosingStatus: L = { POSTED: { label: 'Đã ghi sổ', tone: 'success' }, CANCELLED: { label: 'Đã hủy', tone: 'neutral' } };

/** E20: is the date the last day of a fiscal year starting in month `startMonth` (1 = calendar year)? */
export const isFiscalYearEnd = (d: string, startMonth = 1) => {
  const end = startMonth === 1 ? 12 : startMonth - 1;
  const [y, m, day] = d.split('-').map(Number);
  return m === end && day === new Date(Date.UTC(y, m, 0)).getUTCDate();
};

/** Today in Vietnam (yyyy-mm-dd), the business date the server uses. */
export const vnToday = () => new Date(Date.now() + 7 * 3600_000).toISOString().slice(0, 10);
