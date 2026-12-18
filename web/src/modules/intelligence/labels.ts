import type { Tone } from '../../design-system/Badge';
import type { FieldIssueDetail, FieldIssueInput, IssueSeverity, IssueType } from '../../types/intelligence';

type L = Record<string, { label: string; tone: Tone }>;

export const issueTypes: Record<IssueType, string> = {
  DELAY: 'Chậm tiến độ', MATERIAL_SHORTAGE: 'Thiếu vật tư', QUALITY: 'Chất lượng', DESIGN_ERROR: 'Lỗi thiết kế', CLASH: 'Xung đột kỹ thuật', SAFETY: 'An toàn',
  EQUIPMENT_DAMAGE: 'Hư hỏng thiết bị', EXTRA_QUANTITY: 'Phát sinh khối lượng', SUBCONTRACTOR: 'Nhà thầu phụ', OTHER: 'Khác',
};
export const severities: IssueSeverity[] = ['LOW', 'MEDIUM', 'HIGH', 'CRITICAL'];
export const issueSeverity: L = {
  LOW: { label: 'Thấp', tone: 'neutral' }, MEDIUM: { label: 'Trung bình', tone: 'info' }, HIGH: { label: 'Cao', tone: 'warning' }, CRITICAL: { label: 'Nghiêm trọng', tone: 'danger' },
};
export const issueStatus: L = {
  OPEN: { label: 'Mới', tone: 'info' }, IN_PROGRESS: { label: 'Đang xử lý', tone: 'primary' }, RESOLVED: { label: 'Chờ xác nhận', tone: 'warning' },
  VERIFIED: { label: 'Đã xác nhận', tone: 'success' }, CANCELLED: { label: 'Đã hủy', tone: 'neutral' },
};
export const photoStage: Record<string, string> = { BEFORE: 'Trước xử lý', AFTER: 'Sau xử lý', GENERAL: 'Chung' };

export const anomalyRules: Record<string, string> = {
  PRICE_ABOVE_HISTORY: 'Giá cao hơn lịch sử', DUPLICATE_INVOICE: 'Nghi trùng hóa đơn', OVER_BUDGET: 'Vượt ngân sách', UNALLOCATED_COST: 'Chi phí chưa gắn mã',
  MATERIAL_OVER_NORM: 'Vượt định mức vật tư', COST_AHEAD_OF_PROGRESS: 'Chi phí đi trước tiến độ', PAYABLE_EXCEEDS_CONTRACT: 'Công nợ vượt hợp đồng',
};
export const anomalySeverity: L = { LOW: { label: 'Thấp', tone: 'neutral' }, MEDIUM: { label: 'Trung bình', tone: 'warning' }, HIGH: { label: 'Cao', tone: 'danger' } };
export const anomalyStatus: L = {
  OPEN: { label: 'Mới', tone: 'danger' }, ACKNOWLEDGED: { label: 'Đã ghi nhận', tone: 'warning' }, RESOLVED: { label: 'Đã xử lý', tone: 'success' },
  DISMISSED: { label: 'Bỏ qua (có lý do)', tone: 'neutral' }, CLEARED: { label: 'Không còn phát hiện', tone: 'neutral' },
};
export const revenueSource: Record<string, string> = {
  CONTRACT: 'Theo hợp đồng chủ đầu tư hiệu lực', PROJECT: 'Theo giá trị hợp đồng khai báo trên dự án', NONE: 'Chưa có doanh thu',
};

/** Field validation of a new report (the API validates again). Returns field → message. */
export function issueProblems(i: { title: string; description: string; observedAt?: string | null }, now = new Date()): Record<string, string> {
  const e: Record<string, string> = {};
  if (!i.title.trim()) e.title = 'Nhập tiêu đề.';
  else if (i.title.trim().length > 255) e.title = 'Tối đa 255 ký tự.';
  if (!i.description.trim()) e.description = 'Mô tả hiện trạng.';
  if (i.observedAt && new Date(i.observedAt).getTime() > now.getTime() + 5 * 60_000) e.observedAt = 'Không được ở tương lai.';
  return e;
}

/** Severe issues need a root cause and an AFTER photo before they can be marked resolved (mirrors the server rule). */
export function resolveProblem(severity: IssueSeverity, rootCause: string, afterPhotos: number): string | null {
  if (severity !== 'HIGH' && severity !== 'CRITICAL') return null;
  if (!rootCause.trim()) return 'Vấn đề mức cao/nghiêm trọng phải ghi nguyên nhân.';
  if (afterPhotos === 0) return 'Cần ít nhất một ảnh SAU khi xử lý làm bằng chứng.';
  return null;
}

/** Builds the full edit payload from the loaded issue, changing only the assignee (the PUT replaces every editable field). */
export function assignInput(d: FieldIssueDetail, assigneeUserId: number | null): FieldIssueInput {
  return {
    issueType: d.issueType, title: d.title, description: d.description, severity: d.severity, location: d.location,
    wbsItemId: d.wbsItemId, observedAt: d.observedAt, assigneeUserId, responsiblePartnerId: d.responsiblePartnerId, dueDate: d.dueDate,
    latitude: d.latitude, longitude: d.longitude, siteDiaryId: d.siteDiaryId, ncrId: d.ncrId, incidentId: d.incidentId, clientRequestId: null,
    rowVersion: d.rowVersion,
  };
}
