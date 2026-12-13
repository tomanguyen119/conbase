// Display labels for system enums (values are fixed by the backend; labels are UI-only).
import type { Tone } from '../design-system/Badge';

export const projectStatus: Record<string, { label: string; tone: Tone }> = {
  PLANNING: { label: 'Lập kế hoạch', tone: 'neutral' },
  ACTIVE: { label: 'Đang thi công', tone: 'info' },
  ON_HOLD: { label: 'Tạm dừng', tone: 'warning' },
  COMPLETED: { label: 'Hoàn thành', tone: 'success' },
  CLOSED: { label: 'Đã đóng', tone: 'neutral' },
  CANCELLED: { label: 'Đã hủy', tone: 'danger' },
};
/** Mirrors ProjectStatus.CanTransition (server re-validates). PLANNING → ACTIVE only via approval workflow. */
export const projectTransitions: Record<string, string[]> = {
  PLANNING: ['CANCELLED'], ACTIVE: ['ON_HOLD', 'COMPLETED'], ON_HOLD: ['ACTIVE', 'CANCELLED'], COMPLETED: ['CLOSED'],
};
export const workflowStatus: Record<string, { label: string; tone: Tone }> = {
  PENDING: { label: 'Chờ duyệt', tone: 'warning' }, APPROVED: { label: 'Đã duyệt', tone: 'success' }, REJECTED: { label: 'Từ chối', tone: 'danger' },
  RETURNED: { label: 'Trả lại', tone: 'warning' }, CANCELLED: { label: 'Đã hủy', tone: 'neutral' }, SKIPPED: { label: 'Bỏ qua', tone: 'neutral' },
  WAITING: { label: 'Chưa tới lượt', tone: 'neutral' }, DELEGATED: { label: 'Đã ủy quyền', tone: 'info' },
};
export const workflowAction: Record<string, string> = {
  SUBMIT: 'Trình duyệt', APPROVE: 'Phê duyệt', REJECT: 'Từ chối', RETURN: 'Trả lại', DELEGATE: 'Ủy quyền', CANCEL: 'Hủy', COMMENT: 'Bình luận', REMIND: 'Nhắc hạn', ESCALATE: 'Chuyển cấp',
};
export const documentType: Record<string, string> = {
  PROJECT_ACTIVATION: 'Kích hoạt dự án', PURCHASE_REQUEST: 'Đề nghị mua hàng', PAYMENT_PLAN: 'Kế hoạch thanh toán', QUOTE_AWARD: 'Chọn nhà cung cấp',
  CONTRACT: 'Hợp đồng', BUDGET: 'Ngân sách', ACCEPTANCE: 'Nghiệm thu', VARIATION: 'Phát sinh', ESTIMATE_ADJUSTMENT: 'Điều chỉnh dự toán', TENDER_PRICE: 'Giá dự thầu',
};
export const projectRoles: Record<string, string> = {
  DIRECTOR: 'Giám đốc dự án', PROJECT_MANAGER: 'Quản lý dự án', SITE_COMMANDER: 'Chỉ huy trưởng', QS: 'QS / Khối lượng', ENGINEER: 'Kỹ sư',
  QA_QC: 'QA/QC', SAFETY: 'An toàn', ACCOUNTANT: 'Kế toán', PROCUREMENT: 'Mua hàng', VIEWER: 'Xem',
};
export const documentCategory: Record<string, string> = {
  PROJECT: 'Dự án', CONTRACT: 'Hợp đồng', LEGAL: 'Pháp lý', DESIGN: 'Thiết kế', TECHNICAL: 'Kỹ thuật', ACCEPTANCE: 'Nghiệm thu', PAYMENT: 'Thanh toán',
  ASBUILT: 'Hoàn công', SUPPLIER: 'Nhà cung cấp', SUBCONTRACTOR: 'Thầu phụ', TENDER: 'Đấu thầu', PHOTO: 'Hình ảnh', OTHER: 'Khác',
};
export const confidentiality: Record<string, { label: string; tone: Tone }> = {
  PUBLIC: { label: 'Công khai', tone: 'success' }, INTERNAL: { label: 'Nội bộ', tone: 'info' }, CONFIDENTIAL: { label: 'Mật', tone: 'warning' }, RESTRICTED: { label: 'Tối mật', tone: 'danger' },
};
export const partnerRoles = [
  { key: 'isInvestor', label: 'Chủ đầu tư', role: 'INVESTOR' }, { key: 'isCustomer', label: 'Khách hàng', role: 'CUSTOMER' },
  { key: 'isSupplier', label: 'Nhà cung cấp', role: 'SUPPLIER' }, { key: 'isSubcontractor', label: 'Thầu phụ', role: 'SUBCONTRACTOR' },
  { key: 'isCompetitor', label: 'Đối thủ', role: 'COMPETITOR' },
] as const;

export const scopeLabels: Record<string, string> = {
  TENANT: 'Toàn doanh nghiệp', COMPANY: 'Công ty', BRANCH: 'Chi nhánh', DEPARTMENT: 'Phòng ban', PROJECT: 'Một dự án', ASSIGNED_PROJECTS: 'Dự án được phân công', OWN: 'Chỉ dữ liệu của mình',
};
/** Route to the source document of a workflow, when its module has a screen. */
export const sourceLink = (type: string, id: number) => (type === 'PROJECT_ACTIVATION' ? `/projects/${id}` : null);
export const partnerStatus: Record<string, string> = { ACTIVE: 'Hoạt động', INACTIVE: 'Ngừng giao dịch', BLACKLISTED: 'Danh sách đen' };
