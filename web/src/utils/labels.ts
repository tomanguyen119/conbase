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

// ---- Phase 2: commercial ----------------------------------------------------------------------------------------
type L = Record<string, { label: string; tone: Tone }>;
export const materialStatus: L = {
  DRAFT: { label: 'Nháp', tone: 'neutral' }, ACTIVE: { label: 'Đang dùng', tone: 'success' }, INACTIVE: { label: 'Ngừng dùng', tone: 'warning' },
};
export const materialCodeType: Record<string, string> = {
  COMPANY: 'Mã công ty', MANUFACTURER: 'Mã nhà sản xuất', SUPPLIER: 'Mã nhà cung cấp', INTERNATIONAL: 'Mã phân loại quốc tế',
};
export const priceSource: Record<string, string> = { QUOTATION: 'Báo giá trúng chọn', PURCHASE_ORDER: 'Đơn mua', MANUAL: 'Nhập tay', MARKET: 'Giá thị trường' };
export const approvalStatus: L = {
  PENDING: { label: 'Chờ duyệt', tone: 'warning' }, APPROVED: { label: 'Đã duyệt', tone: 'success' }, REJECTED: { label: 'Từ chối', tone: 'danger' },
  SUSPENDED: { label: 'Tạm ngưng', tone: 'danger' }, NONE: { label: 'Chưa có hồ sơ', tone: 'neutral' },
};
export const registrationStatus: L = {
  SUBMITTED: { label: 'Chờ xét duyệt', tone: 'warning' }, APPROVED: { label: 'Đã duyệt', tone: 'success' }, REJECTED: { label: 'Từ chối', tone: 'danger' },
};
export const vendorType: Record<string, string> = { SUPPLIER: 'Nhà cung cấp', SUBCONTRACTOR: 'Thầu phụ', BOTH: 'NCC & thầu phụ' };
export const legalDocType: Record<string, string> = {
  BUSINESS_LICENSE: 'Giấy phép kinh doanh', TAX_REGISTRATION: 'Đăng ký thuế', ISO: 'Chứng chỉ ISO', PERMIT: 'Giấy phép chuyên ngành',
  FINANCIAL_STATEMENT: 'Báo cáo tài chính', INSURANCE: 'Bảo hiểm', OTHER: 'Khác',
};
export const rfqStatus: L = {
  DRAFT: { label: 'Nháp', tone: 'neutral' }, OPEN: { label: 'Đang nhận báo giá', tone: 'info' }, CLOSED: { label: 'Đã đóng – niêm phong', tone: 'warning' },
  OPENED: { label: 'Đã mở thầu', tone: 'primary' }, AWARDED: { label: 'Đã chọn NCC', tone: 'success' }, CANCELLED: { label: 'Đã hủy', tone: 'danger' },
};
export const rfqType: Record<string, string> = { MATERIAL: 'Vật tư', SERVICE: 'Dịch vụ' };
export const invitationStatus: L = {
  INVITED: { label: 'Đã mời', tone: 'neutral' }, VIEWED: { label: 'Đã xem', tone: 'info' }, SUBMITTED: { label: 'Đã báo giá', tone: 'success' }, DECLINED: { label: 'Từ chối', tone: 'danger' },
};
export const quotationStatus: L = {
  SUBMITTED: { label: 'Hiệu lực', tone: 'success' }, SUPERSEDED: { label: 'Đã thay thế', tone: 'neutral' }, WITHDRAWN: { label: 'Đã rút', tone: 'neutral' },
};
export const awardStatus: L = {
  PENDING_APPROVAL: { label: 'Chờ phê duyệt', tone: 'warning' }, APPROVED: { label: 'Đã phê duyệt', tone: 'success' }, REJECTED: { label: 'Bị từ chối', tone: 'danger' },
  CANCELLED: { label: 'Đã hủy', tone: 'neutral' },
};
export const portalResult: L = {
  SELECTED: { label: 'Được chọn', tone: 'success' }, NOT_SELECTED: { label: 'Không được chọn', tone: 'neutral' }, CANCELLED: { label: 'Phiên đã hủy', tone: 'danger' },
};
export const opportunityStage: L = {
  LEAD: { label: 'Tiềm năng', tone: 'neutral' }, QUALIFIED: { label: 'Đã xác minh', tone: 'info' }, PROPOSAL: { label: 'Đề xuất', tone: 'info' },
  TENDERING: { label: 'Đang dự thầu', tone: 'primary' }, NEGOTIATION: { label: 'Đàm phán', tone: 'warning' }, WON: { label: 'Thắng', tone: 'success' },
  LOST: { label: 'Thua', tone: 'danger' }, CANCELLED: { label: 'Hủy', tone: 'neutral' },
};
export const openStages = ['LEAD', 'QUALIFIED', 'PROPOSAL', 'TENDERING', 'NEGOTIATION'];
export const activityType: Record<string, string> = { CALL: 'Gọi điện', MEETING: 'Họp', EMAIL: 'Email', VISIT: 'Thăm hiện trường', TASK: 'Công việc', NOTE: 'Ghi chú' };
export const activityStatus: L = { PLANNED: { label: 'Kế hoạch', tone: 'info' }, DONE: { label: 'Hoàn thành', tone: 'success' }, CANCELLED: { label: 'Đã hủy', tone: 'neutral' } };
export const tenderStatus: L = {
  PREPARING: { label: 'Đang chuẩn bị', tone: 'info' }, PRICE_APPROVAL: { label: 'Chờ duyệt giá', tone: 'warning' }, SUBMITTED: { label: 'Đã nộp thầu', tone: 'primary' },
  OPENED: { label: 'Đã mở thầu', tone: 'primary' }, WON: { label: 'Trúng thầu', tone: 'success' }, LOST: { label: 'Trượt thầu', tone: 'danger' }, CANCELLED: { label: 'Đã hủy', tone: 'neutral' },
};
export const contractType: Record<string, string> = { LUMP_SUM: 'Trọn gói', UNIT_PRICE: 'Đơn giá cố định/điều chỉnh', COST_PLUS: 'Chi phí cộng phí', MIXED: 'Hỗn hợp' };
export const taskStatus: L = { TODO: { label: 'Chưa làm', tone: 'neutral' }, IN_PROGRESS: { label: 'Đang làm', tone: 'info' }, DONE: { label: 'Xong', tone: 'success' } };
export const boqStatus: L = {
  DRAFT: { label: 'Nháp', tone: 'neutral' }, APPROVED: { label: 'Đã duyệt', tone: 'success' }, LOCKED: { label: 'Đã khóa', tone: 'primary' }, SUPERSEDED: { label: 'Đã thay thế', tone: 'neutral' },
};
export const boqType: Record<string, string> = { TENDER: 'Dự thầu', CONTRACT: 'Hợp đồng', BASELINE: 'Gốc (baseline)', VARIATION: 'Phát sinh' };
export const boqItemType: Record<string, string> = {
  SECTION: 'Hạng mục', WORK: 'Công tác', MATERIAL: 'Vật tư', LABOR: 'Nhân công', EQUIPMENT: 'Máy thi công', PROVISIONAL: 'Tạm tính',
};
export const estimateStatus: L = { DRAFT: { label: 'Chờ duyệt', tone: 'warning' }, APPROVED: { label: 'Đã duyệt', tone: 'success' }, REJECTED: { label: 'Từ chối', tone: 'danger' } };
export const estimateType: Record<string, string> = { TENDER: 'Dự thầu', BUDGET: 'Ngân sách', REVISED: 'Điều chỉnh' };
