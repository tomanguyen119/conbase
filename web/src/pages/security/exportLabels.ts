import type { Tone } from '../../design-system';
import type { Classification, ExportResultCode, PolicyAction } from '../../types/exportSecurity';

/** Labels of the Export Security Pipeline (V091) shared by "Lịch sử xuất tài liệu" and "Chính sách xuất tài liệu". */
export const CLASSIFICATION: Record<Classification, { label: string; tone: Tone }> = {
  PUBLIC: { label: 'Công khai', tone: 'neutral' }, INTERNAL: { label: 'Nội bộ', tone: 'info' },
  CONFIDENTIAL: { label: 'Mật', tone: 'warning' }, HIGHLY_CONFIDENTIAL: { label: 'Tuyệt mật', tone: 'danger' },
};
export const RESULT: Record<ExportResultCode, { label: string; tone: Tone }> = {
  SUCCESS: { label: 'Thành công', tone: 'success' }, DENIED: { label: 'Bị từ chối', tone: 'danger' },
  FAILED: { label: 'Lỗi', tone: 'warning' }, PENDING_APPROVAL: { label: 'Chờ phê duyệt', tone: 'info' },
};
export const ACTION: Record<PolicyAction, { label: string; tone: Tone; hint: string }> = {
  ALLOW: { label: 'Cho phép', tone: 'success', hint: 'Cho phép xuất (ghi đè quy tắc chặn kém cụ thể hơn).' },
  DENY: { label: 'Chặn xuất', tone: 'danger', hint: 'Từ chối xuất (403).' },
  REQUIRE_MFA: { label: 'Yêu cầu xác thực 2 lớp', tone: 'warning', hint: 'Cần mã ứng dụng xác thực trong 5 phút gần nhất.' },
  REQUIRE_APPROVAL: { label: 'Yêu cầu phê duyệt', tone: 'warning', hint: 'Tạo yêu cầu qua quy trình duyệt; được duyệt thì xuất đúng tài liệu đó một lần.' },
  MAX_ROWS: { label: 'Giới hạn số dòng', tone: 'info', hint: 'Số dòng tối đa của một lần xuất.' },
  MAX_FILE_SIZE: { label: 'Giới hạn dung lượng', tone: 'info', hint: 'Dung lượng tối đa của tệp (byte).' },
};
/** Module codes of the shared export inventory (src/Conbase.Application/Security/ExportCatalog.cs). */
export const MODULE: Record<string, string> = {
  PARTNER: 'Đối tác', PROJECT: 'Dự án', DOCUMENT: 'Tài liệu', REPORT: 'Báo cáo tự lập', REPORT_STUDIO: 'Report Studio', BIM: 'BIM',
  CLIENT_PORTAL: 'Cổng chủ đầu tư', SUPPLIER_PORTAL: 'Cổng nhà cung cấp', CONSTRUCTION: 'Thi công', ESTIMATE: 'Dự toán',
  ESTIMATE_LIBRARY: 'Thư viện dự toán', FINANCE: 'Tài chính – kế toán', WORK: 'Công việc', SECURITY: 'Bảo mật',
};
/** "Name (CODE)" of a document type from the export inventory, the bare code when it is not inventoried. */
export const docTypeLabel = (points: { module: string; documentType: string; name: string }[] | undefined, module: string, documentType: string) => {
  const p = points?.find(x => x.module === module && x.documentType === documentType);
  return p ? `${p.name} (${documentType})` : documentType;
};
export const PURPOSE: Record<string, string> = { EXPORT: 'Xuất tệp', PRINT: 'In', DOWNLOAD: 'Tải xuống', PREVIEW: 'Xem trước' };
export const REASON: Record<string, string> = {
  EXPORT_DENIED: 'Chính sách chặn xuất', EXPORT_MFA_REQUIRED: 'Chưa xác thực 2 lớp', EXPORT_APPROVAL_REQUIRED: 'Cần phê duyệt',
  EXPORT_TOO_MANY_ROWS: 'Vượt số dòng cho phép', EXPORT_TOO_LARGE: 'Vượt dung lượng cho phép', STEP_UP_REQUIRED: 'Chưa xác nhận lại danh tính',
  PRODUCE_FAILED: 'Lỗi tạo tệp', WATERMARK_FAILED: 'Lỗi gắn watermark', SYSTEM_CANNOT_CONFIRM: 'Tác vụ hệ thống không thể xác nhận', APPROVAL_GRANT: 'Theo yêu cầu đã duyệt',
  NO_WORKFLOW: 'Chưa cấu hình quy trình duyệt', NO_APPROVER: 'Không có người duyệt',
};
export const APPROVAL_STATUS: Record<string, { label: string; tone: Tone }> = {
  PENDING: { label: 'Chờ duyệt', tone: 'info' }, APPROVED: { label: 'Đã duyệt', tone: 'success' }, REJECTED: { label: 'Từ chối', tone: 'danger' },
  RETURNED: { label: 'Trả lại', tone: 'warning' }, CANCELLED: { label: 'Đã hủy', tone: 'neutral' },
};
export const lbl = (m: Record<string, string>, k: string | null | undefined) => (k ? m[k] ?? k : '—');
