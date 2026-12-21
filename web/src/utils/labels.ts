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
  AUTO_APPROVE: 'Tự duyệt (đã duyệt ở bước trước)', SKIP: 'Bỏ qua bước (không thỏa điều kiện)', NOTIFY: 'Gửi thông báo', RETURN_PREVIOUS: 'Trả về bước trước',
};
export const documentType: Record<string, string> = {
  PROJECT_ACTIVATION: 'Kích hoạt dự án', PURCHASE_REQUEST: 'Đề nghị mua hàng', PURCHASE_ORDER: 'Đơn mua hàng', PAYMENT_PLAN: 'Kế hoạch thanh toán', QUOTE_AWARD: 'Chọn nhà cung cấp',
  CONTRACT: 'Hợp đồng', BUDGET: 'Ngân sách', ACCEPTANCE: 'Nghiệm thu', PAYMENT_CLAIM: 'Hồ sơ thanh toán', FINAL_SETTLEMENT: 'Quyết toán hợp đồng', VARIATION: 'Phát sinh', ESTIMATE_ADJUSTMENT: 'Điều chỉnh dự toán', TENDER_PRICE: 'Giá dự thầu',
  SUPPLIER_PAYMENT: 'Đề nghị tạm ứng / thanh toán NCC', CONTRACT_APPENDIX: 'Phụ lục điều chỉnh giá', EXPENSE_REQUEST: 'Phiếu yêu cầu thanh toán chi phí',
  BOQ_MAPPING: 'Liên kết BOQ thương mại – thi công', COST_SETTLEMENT: 'Quyết toán chi phí WBS / dự án',
  ESTIMATE_VERSION: 'Phiên bản dự toán / BOQ', COST_ESTIMATE: 'Dự toán chi phí', BID_FLOOR: 'Giá sàn / ngoại lệ giá sàn gói thầu', BID_DECISION: 'Quyết định dự thầu',
  TIMESHEET: 'Bảng giờ công tuần', PROJECT_CHANGE_REQUEST: 'Thay đổi phạm vi / tiến độ dự án', WBS_BASELINE: 'Baseline tiến độ dự án',
  EXPORT_REQUEST: 'Yêu cầu xuất tài liệu', STOCK_COUNT: 'Kiểm kê kho có chênh lệch',
  CREW_ATTENDANCE: 'Bảng chấm công hiện trường',
};
export const appendixStatus: Record<string, { label: string; tone: Tone }> = {
  DRAFT: { label: 'Nháp', tone: 'neutral' }, PENDING_APPROVAL: { label: 'Chờ duyệt', tone: 'info' }, APPROVED: { label: 'Đã duyệt', tone: 'success' },
  REJECTED: { label: 'Bị từ chối', tone: 'danger' }, CANCELLED: { label: 'Đã hủy', tone: 'neutral' },
};
export const deliveryStatus: Record<string, { label: string; tone: Tone }> = {
  SCHEDULED: { label: 'Đã lên lịch', tone: 'info' }, DELAYED: { label: 'Giao chậm', tone: 'warning' }, IN_TRANSIT: { label: 'Đang vận chuyển', tone: 'info' },
  DELIVERED: { label: 'Đã nhận', tone: 'success' }, CANCELLED: { label: 'Đã hủy', tone: 'neutral' },
};
/** Three-way match result of a purchase order. */
export const poMatchStatus: Record<string, { label: string; tone: Tone }> = {
  OVER_INVOICED: { label: 'Hóa đơn vượt hàng nhận', tone: 'danger' }, UNINVOICED: { label: 'Hàng về chưa đủ hóa đơn', tone: 'warning' },
  WAITING_GOODS: { label: 'Chờ giao hàng', tone: 'info' }, MATCHED: { label: 'Đã khớp', tone: 'success' },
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
const sourceRoutes: Record<string, string> = {
  PROJECT_ACTIVATION: '/projects', PURCHASE_REQUEST: '/purchase-requests', PURCHASE_ORDER: '/purchase-orders', SUPPLIER_PAYMENT: '/supplier-payments', CONTRACT: '/contracts', VARIATION: '/variations',
  TENDER_PRICE: '/tenders', CONTRACT_APPENDIX: '/contract-appendices', EXPENSE_REQUEST: '/expense-requests', BOQ_MAPPING: '/boq-mappings',
  COST_SETTLEMENT: '/cost-settlements', ESTIMATE_VERSION: '/boqs',
  TIMESHEET: '/timesheets', STOCK_COUNT: '/stock-counts',
};
export const sourceLink = (type: string, id: number) => (sourceRoutes[type] ? `${sourceRoutes[type]}/${id}` : null);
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
export const rfqType: Record<string, string> = { MATERIAL: 'Vật tư', SERVICE: 'Dịch vụ', SUBCONTRACT: 'Thầu phụ' };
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
  DRAFT: { label: 'Nháp', tone: 'neutral' }, PENDING_APPROVAL: { label: 'Chờ duyệt', tone: 'warning' }, APPROVED: { label: 'Đã duyệt', tone: 'success' },
  LOCKED: { label: 'Đã khóa', tone: 'primary' }, SUPERSEDED: { label: 'Đã thay thế', tone: 'neutral' },
};
export const boqType: Record<string, string> = {
  TENDER: 'Dự thầu', CONTRACT: 'Hợp đồng', BASELINE: 'Gốc (baseline)', VARIATION: 'Phát sinh', CONSTRUCTION: 'Thi công',
  DESIGN: 'Thiết kế', INVESTMENT: 'Tổng mức đầu tư', SETTLEMENT: 'Quyết toán',
};
/** Estimate dossier types (V075); the tenant may rename them – the screen shows the configured name from /api/estimate-files/types first. */
export const estimateFileType: Record<string, string> = {
  DESIGN: 'Dự toán thiết kế', INVESTMENT: 'Tổng mức đầu tư', TENDER: 'Dự toán dự thầu', CONTRACT: 'Dự toán hợp đồng', INTERNAL: 'Dự toán thi công nội bộ',
  ADJUSTMENT: 'Dự toán điều chỉnh', SETTLEMENT: 'Dự toán quyết toán',
};
export const estimateFileStatus: L = { ACTIVE: { label: 'Đang dùng', tone: 'success' }, ARCHIVED: { label: 'Lưu trữ', tone: 'neutral' } };
export const compareStatus: L = {
  SAME: { label: 'Giữ nguyên', tone: 'neutral' }, CHANGED: { label: 'Thay đổi', tone: 'warning' }, ADDED: { label: 'Thêm mới', tone: 'success' }, REMOVED: { label: 'Bỏ', tone: 'danger' },
};
/** What changed on a matched line of a comparison (V080). */
export const compareChange: Record<string, string> = {
  QUANTITY: 'Khối lượng', PRICE: 'Đơn giá', DESCRIPTION: 'Nội dung', UOM: 'ĐVT', TYPE: 'Loại dòng', WORK_CODE: 'Mã hiệu', NORM: 'Định mức',
  PRICE_SOURCE: 'Nguồn đơn giá', ANALYSIS: 'Hao phí', TAKEOFF: 'Diễn giải KL',
};
/** QS review findings (V080). */
export const qsFindingCode: Record<string, string> = {
  WORK_CODE_NORM: 'Mã hiệu khác định mức', NORM_OUT_OF_FORCE: 'Định mức hết hiệu lực', ANALYSIS_TOTAL: 'Phân tích không khớp đơn giá',
  ANALYSIS_EMPTY: 'Phân tích không có hao phí', TAKEOFF_QUANTITY: 'Khối lượng khác diễn giải', NORM_ADJUSTED: 'Hao phí điều chỉnh',
  MANUAL_COMPONENT_PRICE: 'Giá hao phí nhập tay', PRICE_SET_OUT_OF_FORCE: 'Bộ giá hết hiệu lực', ZERO_CONSUMPTION: 'Hao phí bằng 0',
  NORM_SUGGESTION: 'Gợi ý định mức',
};
/** CBS attributes (V061). */
export const costElement: Record<string, string> = {
  MATERIAL: 'Vật tư', LABOR: 'Nhân công', EQUIPMENT: 'Máy thi công', SUBCONTRACT: 'Thầu phụ', OVERHEAD: 'Chi phí chung', OTHER: 'Khác',
};
export const costBehavior: Record<string, string> = { DIRECT: 'Trực tiếp', INDIRECT: 'Gián tiếp' };
export const costVariability: Record<string, string> = { FIXED: 'Cố định', VARIABLE: 'Biến đổi' };
export const allocationRule: Record<string, string> = {
  NONE: 'Không phân bổ', VALUE: 'Theo giá trị', RATIO: 'Theo tỷ lệ', QUANTITY: 'Theo khối lượng', TIME: 'Theo thời gian', FACTOR: 'Theo hệ số',
};
export const boqItemType: Record<string, string> = {
  SECTION: 'Hạng mục', WORK: 'Công tác', MATERIAL: 'Vật tư', LABOR: 'Nhân công', EQUIPMENT: 'Máy thi công', PROVISIONAL: 'Tạm tính',
};
export const estimateStatus: L = { DRAFT: { label: 'Nháp', tone: 'neutral' }, PENDING_APPROVAL: { label: 'Chờ duyệt', tone: 'warning' }, APPROVED: { label: 'Đã duyệt', tone: 'success' }, REJECTED: { label: 'Từ chối', tone: 'danger' }, SUPERSEDED: { label: 'Đã thay thế', tone: 'neutral' } };
export const estimateType: Record<string, string> = { TENDER: 'Dự thầu', BUDGET: 'Ngân sách', REVISED: 'Điều chỉnh' };
/** Estimating library (V076). */
export const legalDocKind: Record<string, string> = {
  LAW: 'Luật', DECREE: 'Nghị định', CIRCULAR: 'Thông tư', DECISION: 'Quyết định', LOCAL_PUBLICATION: 'Công bố địa phương', OTHER: 'Khác',
};
export const legalValidity: L = {
  EFFECTIVE: { label: 'Còn hiệu lực', tone: 'success' }, PARTIALLY_AMENDED: { label: 'Còn hiệu lực (đã sửa đổi)', tone: 'info' },
  NOT_YET_EFFECTIVE: { label: 'Chưa có hiệu lực', tone: 'warning' }, EXPIRED: { label: 'Hết hiệu lực', tone: 'danger' }, REPLACED: { label: 'Đã bị thay thế', tone: 'danger' },
  UNKNOWN: { label: 'Chưa rõ ngày hiệu lực', tone: 'neutral' },
};
export const resourceType: Record<string, string> = {
  MATERIAL: 'Vật liệu', LABOR: 'Nhân công', EQUIPMENT: 'Máy thi công', FUEL: 'Nhiên liệu', SUPPLY: 'Vật tư phụ', OTHER: 'Khác',
};
export const calcTemplateStatus: L = { DRAFT: { label: 'Nháp', tone: 'neutral' }, ACTIVE: { label: 'Đang áp dụng', tone: 'success' }, RETIRED: { label: 'Ngừng áp dụng', tone: 'danger' } };
export const componentType: Record<string, string> = { MATERIAL: 'Vật liệu', LABOR: 'Nhân công', EQUIPMENT: 'Máy thi công' };
export const normSource: L = {
  GOVERNMENT: { label: 'Nhà nước', tone: 'primary' }, LOCAL: { label: 'Địa phương', tone: 'info' }, ENTERPRISE: { label: 'Doanh nghiệp', tone: 'success' },
  PROJECT: { label: 'Dự án', tone: 'warning' },
};
export const normSetStatus: L = { DRAFT: { label: 'Nháp', tone: 'neutral' }, PUBLISHED: { label: 'Đã phát hành', tone: 'success' }, RETIRED: { label: 'Ngừng áp dụng', tone: 'danger' } };
export const priceSetSource: L = {
  GOV_PUBLISHED: { label: 'Công bố của Nhà nước', tone: 'primary' }, MARKET_SURVEY: { label: 'Khảo sát thị trường', tone: 'info' },
  SUPPLIER_QUOTE: { label: 'Báo giá nhà cung cấp', tone: 'success' }, ENTERPRISE_PLANNED: { label: 'Giá kế hoạch doanh nghiệp', tone: 'warning' },
  PROJECT_INTERNAL: { label: 'Giá nội bộ dự án', tone: 'neutral' },
};
export const priceSetStatus: L = { DRAFT: { label: 'Nháp', tone: 'neutral' }, PUBLISHED: { label: 'Đã phát hành', tone: 'success' }, ARCHIVED: { label: 'Lưu trữ', tone: 'neutral' } };
export const normMatch: Record<string, string> = { CODE: 'Theo mã', NAME: 'Theo tên', APPROXIMATE: 'Gần đúng' };

// ---------------------------------------------------------------- phase 3: purchasing, ledger, contracts, subcontract packages
export const prStatus: L = {
  DRAFT: { label: 'Nháp', tone: 'neutral' }, PENDING_APPROVAL: { label: 'Chờ duyệt', tone: 'warning' }, APPROVED: { label: 'Đã duyệt', tone: 'info' },
  PARTIALLY_ORDERED: { label: 'Đặt hàng một phần', tone: 'primary' }, ORDERED: { label: 'Đã đặt đủ', tone: 'success' }, REJECTED: { label: 'Từ chối', tone: 'danger' },
  CLOSED: { label: 'Đã đóng', tone: 'neutral' }, CANCELLED: { label: 'Đã hủy', tone: 'neutral' },
};
export const poStatus: L = {
  DRAFT: { label: 'Nháp', tone: 'neutral' }, PENDING_APPROVAL: { label: 'Chờ duyệt', tone: 'warning' }, APPROVED: { label: 'Đã duyệt', tone: 'info' },
  SENT: { label: 'Đã gửi NCC', tone: 'primary' }, PARTIALLY_RECEIVED: { label: 'Nhận một phần', tone: 'primary' }, RECEIVED: { label: 'Đã nhận đủ', tone: 'success' },
  CLOSED: { label: 'Đã đóng', tone: 'neutral' }, CANCELLED: { label: 'Đã hủy', tone: 'neutral' },
};
export const contractStatus: L = {
  DRAFT: { label: 'Nháp', tone: 'neutral' }, PENDING_APPROVAL: { label: 'Chờ duyệt', tone: 'warning' }, ACTIVE: { label: 'Đang hiệu lực', tone: 'success' },
  SUSPENDED: { label: 'Tạm dừng', tone: 'warning' }, COMPLETED: { label: 'Hoàn thành', tone: 'info' }, LIQUIDATED: { label: 'Đã thanh lý', tone: 'neutral' },
  TERMINATED: { label: 'Chấm dứt', tone: 'danger' }, CANCELLED: { label: 'Đã hủy', tone: 'neutral' },
};
/** Mirrors ContractStatus.CanTransition (server re-validates; termination needs ctr.contract.approve). */
export const contractTransitions: Record<string, string[]> = {
  DRAFT: ['CANCELLED'], ACTIVE: ['SUSPENDED', 'COMPLETED', 'TERMINATED'], SUSPENDED: ['ACTIVE', 'TERMINATED'],
};
export const contractKind: Record<string, string> = {
  INVESTOR: 'Với chủ đầu tư', MAIN_CONTRACTOR: 'Với tổng thầu', SUBCONTRACT: 'Thầu phụ', SUPPLY: 'Cung cấp vật tư', SERVICE: 'Dịch vụ', EQUIPMENT_RENTAL: 'Thuê thiết bị',
};
export const contractDirection: Record<string, string> = { REVENUE: 'Doanh thu', COST: 'Chi phí' };
export const pricingType = contractType;
export const termType: Record<string, string> = { ADVANCE: 'Tạm ứng', PROGRESS: 'Theo khối lượng', MILESTONE: 'Theo mốc', FINAL: 'Quyết toán', RETENTION_RELEASE: 'Hoàn giữ lại' };
export const guaranteeType: Record<string, string> = { BID: 'Dự thầu', PERFORMANCE: 'Thực hiện HĐ', ADVANCE: 'Tạm ứng', WARRANTY: 'Bảo hành' };
export const guaranteeStatus: L = { ACTIVE: { label: 'Hiệu lực', tone: 'success' }, RELEASED: { label: 'Đã giải tỏa', tone: 'neutral' }, EXPIRED: { label: 'Hết hạn', tone: 'danger' }, CLAIMED: { label: 'Đã yêu cầu thanh toán', tone: 'danger' } };
export const variationStatus: L = {
  DRAFT: { label: 'Nháp', tone: 'neutral' }, PENDING_APPROVAL: { label: 'Chờ duyệt', tone: 'warning' }, APPROVED: { label: 'Đã duyệt', tone: 'success' },
  REJECTED: { label: 'Từ chối', tone: 'danger' }, CANCELLED: { label: 'Đã hủy', tone: 'neutral' },
};
export const variationType: Record<string, string> = { ADDITION: 'Tăng', OMISSION: 'Giảm', SUBSTITUTION: 'Thay thế' };
export const workPackageStatus: L = {
  DRAFT: { label: 'Nháp', tone: 'neutral' }, BIDDING: { label: 'Đang mời thầu', tone: 'warning' }, AWARDED: { label: 'Đã chọn thầu phụ', tone: 'info' },
  CONTRACTED: { label: 'Đã ký hợp đồng', tone: 'success' }, CANCELLED: { label: 'Đã hủy', tone: 'neutral' },
};
export const ledgerStage: Record<string, string> = { COMMITTED: 'Cam kết', INCURRED: 'Phát sinh', SETTLED: 'Đã thanh toán' };
export const ledgerCategory: Record<string, string> = { COST: 'Chi phí', REVENUE: 'Doanh thu' };
export const ledgerSource: Record<string, string> = {
  PO: 'Đơn mua hàng', CONTRACT: 'Hợp đồng', VARIATION: 'Phát sinh', STOCK: 'Chứng từ kho', EQUIPMENT: 'Thiết bị', ACCEPTANCE: 'Nghiệm thu',
  PAYMENT: 'Lệnh chi', RECEIPT: 'Thu tiền', RECEIPT_VOUCHER: 'Phiếu thu', LABOR: 'Chi phí nhân công', SETTLEMENT: 'Quyết toán',
  AP_INVOICE: 'Hóa đơn mua vào', EXPENSE: 'Phiếu chi phí', AR_INVOICE: 'Hóa đơn bán ra', CASH_VOUCHER: 'Phiếu chi khác',
  EQUIPMENT_DEPRECIATION: 'Khấu hao thiết bị',
  PO_SETTLEMENT: 'Quyết toán đơn hàng',
  PO_DELIVERY: 'Hàng giao thẳng công trường',
};

// ---- V063: cost allocation to WBS / CBS ----
export const allocationBasis: L = {
  OWN: { label: 'Đã phân bổ', tone: 'success' }, LINE: { label: 'Phân bổ theo dòng', tone: 'success' }, DOCUMENT: { label: 'WBS trên chứng từ', tone: 'info' }, CONTRACT: { label: 'Theo hợp đồng', tone: 'info' },
  NONE: { label: 'Chưa phân bổ', tone: 'warning' }, MIXED: { label: 'Một phần', tone: 'warning' },
  PO: { label: 'Theo đơn hàng', tone: 'info' },
};
export const allocationMethod: Record<string, string> = {
  VALUE: 'Theo giá trị', RATIO: 'Theo tỷ lệ %', QUANTITY: 'Theo khối lượng', TIME: 'Theo thời gian', FACTOR: 'Theo hệ số',
};
export const allocationStatus: L = {
  ACTIVE: { label: 'Đang áp dụng', tone: 'success' }, SUPERSEDED: { label: 'Đã thay thế', tone: 'neutral' }, CANCELLED: { label: 'Đã hủy', tone: 'neutral' },
};
export const missingWbsRule: Record<string, string> = {
  ALLOW: 'Cho phép – không cảnh báo', WARN: 'Cảnh báo chi phí chưa phân bổ', BLOCK: 'Chặn ghi chi phí chưa có WBS',
};

// ---- phase 4: warehouse, construction, equipment ----
export const warehouseType: Record<string, string> = { CENTRAL: 'Kho tổng', SITE: 'Kho công trình', BRANCH: 'Kho chi nhánh' };
// V105 (Q3): kho cách ly hàng không đạt kiểm tra chất lượng
Object.assign(warehouseType, { QUARANTINE: 'Kho cách ly' });
export const warehouseStatus: L = { ACTIVE: { label: 'Đang dùng', tone: 'success' }, CLOSED: { label: 'Đã đóng', tone: 'neutral' } };
/** V071: where a serial-numbered unit is. */
export const serialStatus: L = { IN_STOCK: { label: 'Đang tồn kho', tone: 'success' }, ISSUED: { label: 'Đã xuất cho dự án', tone: 'info' }, RETURNED: { label: 'Đã trả NCC', tone: 'neutral' }, DAMAGED: { label: 'Hỏng / hủy', tone: 'danger' } };
export const stockDocType: Record<string, string> = {
  RECEIPT: 'Nhập kho', ISSUE: 'Xuất cho công trình', TRANSFER_OUT: 'Chuyển kho (xuất)', TRANSFER_IN: 'Chuyển kho (nhận)', ADJUSTMENT: 'Điều chỉnh kiểm kê',
  RETURN_TO_SUPPLIER: 'Trả nhà cung cấp', RETURN_FROM_SITE: 'Công trình trả lại', DAMAGE: 'Hao hụt / hỏng',
  REVALUATION: 'Điều chỉnh giá trị tồn (quyết toán)',
};
export const stockDocCreatable = ['RECEIPT', 'ISSUE', 'TRANSFER_OUT', 'RETURN_TO_SUPPLIER', 'RETURN_FROM_SITE', 'DAMAGE'] as const;
export const stockDocStatus: L = { DRAFT: { label: 'Nháp', tone: 'neutral' }, POSTED: { label: 'Đã ghi sổ', tone: 'success' }, CANCELLED: { label: 'Đã hủy', tone: 'neutral' } };
export const qcStatus: L = { NA: { label: '—', tone: 'neutral' }, PENDING: { label: 'Chờ kiểm tra', tone: 'warning' }, PASSED: { label: 'Đạt', tone: 'success' }, FAILED: { label: 'Không đạt', tone: 'danger' } };
// V105 (Q3): đạt có điều kiện – được xuất, điều kiện ghi ở phiếu kiểm tra
Object.assign(qcStatus, { CONDITIONAL: { label: 'Đạt có điều kiện', tone: 'info' } });
export const stockCountStatus: L = {
  COUNTING: { label: 'Đang kiểm kê', tone: 'warning' }, PENDING_APPROVAL: { label: 'Chờ duyệt chênh lệch', tone: 'info' }, COMPLETED: { label: 'Khớp sổ', tone: 'success' }, ADJUSTED: { label: 'Đã điều chỉnh', tone: 'info' },
};
export const diaryStatus: L = { DRAFT: { label: 'Nháp', tone: 'neutral' }, SUBMITTED: { label: 'Chờ xác nhận', tone: 'warning' }, CONFIRMED: { label: 'Đã xác nhận', tone: 'success' } };
export const progressStatus: L = {
  DRAFT: { label: 'Nháp', tone: 'neutral' }, SUBMITTED: { label: 'Chờ xác nhận', tone: 'warning' }, VERIFIED: { label: 'Đã xác nhận', tone: 'success' }, REJECTED: { label: 'Từ chối', tone: 'danger' },
};
export const inspectionType: Record<string, string> = { MATERIAL_INCOMING: 'Vật liệu đầu vào', WORK: 'Công việc', HOLD_POINT: 'Điểm dừng kiểm tra', FINAL: 'Nghiệm thu hoàn thành' };
export const inspectionResult: L = {
  PENDING: { label: 'Chưa có kết quả', tone: 'neutral' }, PASS: { label: 'Đạt', tone: 'success' }, FAIL: { label: 'Không đạt', tone: 'danger' }, CONDITIONAL: { label: 'Đạt có điều kiện', tone: 'warning' },
};
export const ncrSeverity: L = { MINOR: { label: 'Nhẹ', tone: 'neutral' }, MAJOR: { label: 'Nghiêm trọng', tone: 'warning' }, CRITICAL: { label: 'Đặc biệt nghiêm trọng', tone: 'danger' } };
export const ncrStatus: L = { OPEN: { label: 'Mở', tone: 'warning' }, IN_PROGRESS: { label: 'Đang khắc phục', tone: 'info' }, CLOSED: { label: 'Đã đóng', tone: 'success' } };
export const ncrTransitions: Record<string, string[]> = { OPEN: ['IN_PROGRESS', 'CLOSED'], IN_PROGRESS: ['CLOSED'] };
export const safetyType: Record<string, string> = { INSPECTION: 'Kiểm tra an toàn', TOOLBOX_TALK: 'Họp an toàn đầu ca', VIOLATION: 'Vi phạm', TRAINING: 'Huấn luyện', PERMIT: 'Giấy phép làm việc' };
export const safetySeverity: L = { LOW: { label: 'Thấp', tone: 'neutral' }, MEDIUM: { label: 'Trung bình', tone: 'warning' }, HIGH: { label: 'Cao', tone: 'danger' } };
export const openClosed: L = { OPEN: { label: 'Đang mở', tone: 'warning' }, CLOSED: { label: 'Đã đóng', tone: 'success' } };
export const incidentType: Record<string, string> = { ACCIDENT: 'Tai nạn', NEAR_MISS: 'Suýt xảy ra', DAMAGE: 'Hư hỏng tài sản', ENVIRONMENT: 'Môi trường', QUALITY: 'Chất lượng', OTHER: 'Khác' };
export const incidentSeverity: L = {
  LOW: { label: 'Thấp', tone: 'neutral' }, MEDIUM: { label: 'Trung bình', tone: 'warning' }, HIGH: { label: 'Cao', tone: 'danger' }, CRITICAL: { label: 'Nghiêm trọng', tone: 'danger' },
};
export const incidentStatus: L = {
  REPORTED: { label: 'Đã báo cáo', tone: 'warning' }, INVESTIGATING: { label: 'Đang điều tra', tone: 'info' }, RESOLVED: { label: 'Đã xử lý', tone: 'success' }, CLOSED: { label: 'Đã đóng', tone: 'neutral' },
};
/** Mirrors OpsValues.IncidentCanMove (server re-validates). */
export const incidentTransitions: Record<string, string[]> = { REPORTED: ['INVESTIGATING', 'RESOLVED'], INVESTIGATING: ['RESOLVED'], RESOLVED: ['CLOSED', 'INVESTIGATING'] };
export const equipmentType: Record<string, string> = { MACHINE: 'Máy thi công', VEHICLE: 'Phương tiện', TOOL: 'Dụng cụ', OTHER: 'Khác' };
export const ownershipType: Record<string, string> = { OWNED: 'Sở hữu', RENTED: 'Thuê', LEASED: 'Thuê tài chính' };
export const equipmentCondition: L = {
  AVAILABLE: { label: 'Sẵn sàng', tone: 'success' }, IN_USE: { label: 'Đang điều động', tone: 'info' }, MAINTENANCE: { label: 'Bảo dưỡng', tone: 'warning' },
  BROKEN: { label: 'Hỏng', tone: 'danger' }, DISPOSED: { label: 'Đã thanh lý', tone: 'neutral' },
};
export const maintenanceType: Record<string, string> = { PREVENTIVE: 'Bảo dưỡng định kỳ', REPAIR: 'Sửa chữa', INSPECTION: 'Kiểm định' };
export const maintenanceStatus: L = { PLANNED: { label: 'Kế hoạch', tone: 'warning' }, DONE: { label: 'Đã thực hiện', tone: 'success' }, CANCELLED: { label: 'Đã hủy', tone: 'neutral' } };
export const disposalMethod: Record<string, string> = {
  SALE: 'Bán thanh lý', SCRAP: 'Hủy bỏ / bán phế liệu', TRANSFER: 'Chuyển giao cho đơn vị khác', LOSS: 'Mất / tổn thất', RETURN_OWNER: 'Trả lại bên cho thuê',
};
export const transferType: Record<string, string> = { RECEIVE: 'Nhập kho', TRANSFER: 'Chuyển kho', RETURN: 'Thu hồi từ dự án về kho' };
export const depreciationStatus: L = { POSTED: { label: 'Đã trích', tone: 'success' }, CANCELLED: { label: 'Đã hủy', tone: 'neutral' } };
export const assetCountStatus: L = { DRAFT: { label: 'Đang kiểm kê', tone: 'warning' }, COMPLETED: { label: 'Đã hoàn thành', tone: 'success' }, CANCELLED: { label: 'Đã hủy', tone: 'neutral' } };
export const assetCountResult: L = { FOUND: { label: 'Có mặt', tone: 'success' }, MISSING: { label: 'Không tìm thấy', tone: 'danger' }, ELSEWHERE: { label: 'Ở nơi khác', tone: 'warning' } };
export const costType: Record<string, string> = { FUEL: 'Nhiên liệu', RENTAL: 'Thuê máy', REPAIR: 'Sửa chữa', OPERATOR: 'Nhân công vận hành', TRANSPORT: 'Vận chuyển', OTHER: 'Khác' };

// ---- phase 5: acceptance & finance ---------------------------------------------------------------------------------------
const draftFlow: L = {
  DRAFT: { label: 'Nháp', tone: 'neutral' }, PENDING_APPROVAL: { label: 'Chờ duyệt', tone: 'warning' }, APPROVED: { label: 'Đã duyệt', tone: 'success' },
  REJECTED: { label: 'Từ chối', tone: 'danger' }, CANCELLED: { label: 'Đã hủy', tone: 'neutral' },
};
export const acceptanceType: Record<string, string> = { WORK: 'Nghiệm thu công việc (nội bộ)', STAGE: 'Nghiệm thu giai đoạn', SUBCONTRACTOR: 'Nghiệm thu thầu phụ', INVESTOR: 'Nghiệm thu với chủ đầu tư' };
// Đợt 7: own copy – tenant status labels (BAD-014) relabel acceptances without touching the other draft flows
export const acceptanceStatus: L = { ...draftFlow };
export const claimStatus: L = {
  ...draftFlow, SUBMITTED: { label: 'Đã gửi CĐT', tone: 'info' }, CERTIFIED: { label: 'Đã xác nhận', tone: 'success' },
};
export const payableStatus: L = {
  OPEN: { label: 'Chưa trả', tone: 'warning' }, PARTIALLY_PAID: { label: 'Trả một phần', tone: 'info' }, PAID: { label: 'Đã trả đủ', tone: 'success' }, CANCELLED: { label: 'Đã hủy', tone: 'neutral' },
};
export const receivableStatus: L = {
  OPEN: { label: 'Chưa thu', tone: 'warning' }, PARTIALLY_RECEIVED: { label: 'Thu một phần', tone: 'info' }, RECEIVED: { label: 'Đã thu đủ', tone: 'success' }, CANCELLED: { label: 'Đã hủy', tone: 'neutral' },
};
export const debtSource: Record<string, string> = {
  ADVANCE: 'Tạm ứng', PAYMENT_CLAIM: 'Hồ sơ thanh toán', AP_INVOICE: 'Hóa đơn mua vào', AR_INVOICE: 'Hóa đơn bán ra', RETENTION_RELEASE: 'Hoàn trả giữ lại', EXPENSE: 'Chi phí', OTHER: 'Khác',
};
/** Sales invoice: for an investor contract (receivable already exists) or another sale (creates its receivable). */
export const arInvoiceKind: Record<string, string> = { CONTRACT: 'Theo hợp đồng chủ đầu tư', OTHER: 'Bán hàng, dịch vụ khác' };
export const invoiceStatus: L = { DRAFT: { label: 'Nháp', tone: 'neutral' }, POSTED: { label: 'Đã ghi sổ', tone: 'success' }, CANCELLED: { label: 'Đã hủy', tone: 'neutral' } };
/** Sales invoice status: the purchase invoice statuses plus REPLACED (V048). */
export const arInvoiceStatus: L = { ...invoiceStatus, REPLACED: { label: 'Đã bị thay thế', tone: 'warning' } };
/** Sales invoice document kind (V048). */
export const arInvoiceDocKind: Record<string, string> = { ORIGINAL: 'Hóa đơn gốc', ADJUSTMENT: 'Hóa đơn điều chỉnh', REPLACEMENT: 'Hóa đơn thay thế' };
/** VAT rate codes of a sales invoice line, in the order of the output VAT register. */
export const vatRateCode: Record<string, string> = {
  KCT: 'Không chịu thuế (KCT)', KKKNT: 'Không kê khai, tính nộp thuế (KKKNT)', '0': '0%', '5': '5%', '8': '8%', '10': '10%', KHAC: 'Khác (nhập tiền thuế)',
};
export const receiptVoucherStatus: L = { POSTED: { label: 'Đã ghi sổ', tone: 'success' }, CANCELLED: { label: 'Đã hủy', tone: 'neutral' } };
export const bankStatus: L = { ACTIVE: { label: 'Đang dùng', tone: 'success' }, CLOSED: { label: 'Đã đóng', tone: 'neutral' } };
export const txnDirection: L = { IN: { label: 'Thu', tone: 'success' }, OUT: { label: 'Chi', tone: 'danger' } };
export const txnSource: Record<string, string> = { MANUAL: 'Ghi nhận thủ công', STATEMENT_IMPORT: 'Sao kê', BANK_API: 'Ngân hàng' };
export const cashVoucherStatus: L = { POSTED: { label: 'Đã ghi sổ', tone: 'success' }, CANCELLED: { label: 'Đã hủy', tone: 'neutral' } };
/** Other receipt / payment voucher categories (V042), in the order shown in the form. */
export const cashVoucherCategoryIn: Record<string, string> = {
  INTEREST: 'Lãi tiền gửi', LOAN_IN: 'Nhận tiền vay', CAPITAL: 'Góp vốn, nhận vốn', DEPOSIT_RETURN: 'Nhận lại tiền ký quỹ, đặt cọc', TAX_REFUND: 'Hoàn thuế',
  ASSET_SALE: 'Thu thanh lý tài sản', OTHER_IN: 'Thu khác',
};
export const cashVoucherCategoryOut: Record<string, string> = {
  BANK_FEE: 'Phí ngân hàng', LOAN_REPAY: 'Trả nợ gốc vay', LOAN_INTEREST: 'Trả lãi vay', TAX: 'Nộp thuế, phí, lệ phí', SALARY: 'Lương, bảo hiểm',
  DEPOSIT: 'Ký quỹ, đặt cọc', OTHER_OUT: 'Chi khác', TRANSFER: 'Chuyển tiền nội bộ',
};
export const cashVoucherCategory: Record<string, string> = { ...cashVoucherCategoryIn, ...cashVoucherCategoryOut };
/** Other payments whose cost can be charged to projects (V044) – same list as the server. Never loan principal nor taxes (Q4, M-05). */
export const allocatableCategories = ['BANK_FEE', 'LOAN_INTEREST', 'SALARY', 'OTHER_OUT'];
export const cashCountStatus: L = { RECORDED: { label: 'Đã lập', tone: 'success' }, CANCELLED: { label: 'Đã hủy', tone: 'neutral' } };
export const statementLineStatus: L = { UNMATCHED: { label: 'Chưa ghép', tone: 'warning' }, MATCHED: { label: 'Đã ghép', tone: 'success' }, IGNORED: { label: 'Bỏ qua', tone: 'neutral' } };
export const statementMatchMethod: Record<string, string> = { REF: 'tự ghép theo số tham chiếu', DATE_AMT: 'tự ghép theo ngày và số tiền', MANUAL: 'ghép tay', CREATED: 'ghi từ dòng sao kê' };
export const planStatus: L = {
  ...draftFlow, EXECUTING: { label: 'Đang chi', tone: 'info' }, CLOSED: { label: 'Đã đóng', tone: 'neutral' },
};
export const planLineStatus: L = {
  PROPOSED: { label: 'Đề xuất', tone: 'neutral' }, APPROVED: { label: 'Được duyệt', tone: 'info' }, DEFERRED: { label: 'Hoãn', tone: 'warning' }, REJECTED: { label: 'Không duyệt', tone: 'danger' },
  PAID: { label: 'Đã chi', tone: 'success' }, CANCELLED: { label: 'Đã hủy', tone: 'neutral' },
};
export const priority: Record<string, string> = { CRITICAL: 'Khẩn cấp', HIGH: 'Cao', NORMAL: 'Bình thường', LOW: 'Thấp' };
export const orderStatus: L = {
  CREATED: { label: 'Mới lập', tone: 'neutral' }, SENT_TO_BANK: { label: 'Đã gửi ngân hàng', tone: 'info' }, CONFIRMED: { label: 'Đã chi (xác nhận)', tone: 'success' },
  FAILED: { label: 'Thất bại', tone: 'danger' }, CANCELLED: { label: 'Đã hủy', tone: 'neutral' },
};
export const budgetStatus: L = { ...draftFlow, SUPERSEDED: { label: 'Đã thay thế', tone: 'neutral' } };
export const budgetType: Record<string, string> = { ORIGINAL: 'Ngân sách gốc', REVISED: 'Điều chỉnh' };
export const settlementStatus: L = draftFlow;

// ------------------------------------------------------------------ AI
export const proposalStatus: L = {
  PROPOSED: { label: 'Chờ xác nhận', tone: 'warning' }, CONFIRMED: { label: 'Đã xác nhận', tone: 'info' }, EXECUTED: { label: 'Đã thực hiện', tone: 'success' },
  REJECTED: { label: 'Đã từ chối', tone: 'neutral' }, EXPIRED: { label: 'Hết hạn', tone: 'neutral' },
};
export const proposalAction: Record<string, string> = {
  CREATE_PURCHASE_REQUEST_DRAFT: 'Đề nghị mua hàng (nháp)', CREATE_PAYMENT_PLAN_DRAFT: 'Kế hoạch chi tuần (nháp)',
  AGENT_TOOL: 'Thao tác của agent', WORKFLOW_GATE: 'Cổng phê duyệt quy trình',
};
export const aiAgentType: Record<string, string> = {
  ASSISTANT: 'Trợ lý chung', PROJECT: 'Dự án', PROCUREMENT: 'Mua sắm', FINANCE: 'Tài chính', DOCUMENT: 'Hồ sơ – hợp đồng',
};
export const aiTool: Record<string, string> = {
  search_projects: 'danh sách dự án', get_project: 'chi tiết dự án', list_data_sources: 'danh mục dữ liệu', run_report_query: 'truy vấn báo cáo',
  list_my_approvals: 'việc chờ duyệt', propose_action: 'lập đề xuất',
};
export const aiProvider: Record<string, string> = { OPENAI: 'OpenAI', ANTHROPIC: 'Anthropic (Claude)', AZURE_OPENAI: 'Azure OpenAI', COMPATIBLE: 'Máy chủ tương thích OpenAI' };

// ---- Phase 7: platform administration & HrOnline
export const orgStatus: Record<string, { label: string; tone: Tone }> = {
  ACTIVE: { label: 'Hoạt động', tone: 'success' }, INACTIVE: { label: 'Ngừng hoạt động', tone: 'neutral' },
};
export const approverType: Record<string, string> = {
  ROLE: 'Theo vai trò', USER: 'Người cụ thể', PROJECT_MANAGER: 'Quản lý dự án', DEPARTMENT_HEAD: 'Trưởng phòng người trình', REQUESTER_MANAGER: 'Quản lý trực tiếp người trình',
  PARENT_DEPARTMENT_HEAD: 'Trưởng đơn vị cấp trên (khối / ban)', LINE_MANAGER: 'Quản lý trực tiếp (theo cấp)',
};
export const approvalMode: Record<string, string> = { ANY: 'Một người duyệt là đủ', ALL: 'Tất cả phải duyệt', QUORUM: 'Đủ n người duyệt' };
/** V093 condition operators (shown as symbols with a readable name for screen readers). */
export const conditionOperator: Record<string, { symbol: string; label: string }> = {
  eq: { symbol: '=', label: 'bằng' }, ne: { symbol: '≠', label: 'khác' }, gt: { symbol: '>', label: 'lớn hơn' }, ge: { symbol: '≥', label: 'lớn hơn hoặc bằng' },
  lt: { symbol: '<', label: 'nhỏ hơn' }, le: { symbol: '≤', label: 'nhỏ hơn hoặc bằng' }, in: { symbol: 'thuộc', label: 'thuộc một trong' },
};
export const simulationStatus: Record<string, { label: string; tone: Tone }> = {
  ACTIVE: { label: 'Sẽ duyệt', tone: 'info' }, SKIPPED_AMOUNT: { label: 'Bỏ qua – dưới ngưỡng giá trị', tone: 'neutral' },
  SKIPPED_CONDITION: { label: 'Bỏ qua – không thỏa điều kiện', tone: 'neutral' }, MAY_AUTO_APPROVE: { label: 'Có thể tự duyệt', tone: 'success' },
  NO_APPROVER: { label: 'Không có người duyệt', tone: 'danger' }, QUORUM_UNREACHABLE: { label: 'Không đủ người duyệt', tone: 'danger' },
};
export const syncStatus: Record<string, { label: string; tone: Tone }> = {
  RUNNING: { label: 'Đang chạy', tone: 'info' }, SUCCESS: { label: 'Thành công', tone: 'success' },
  PARTIAL: { label: 'Có lỗi một phần', tone: 'warning' }, FAILED: { label: 'Thất bại', tone: 'danger' },
};
export const syncKind: Record<string, string> = { DIRECTORY: 'Phòng ban & nhân viên', LABOR_COST: 'Chi phí nhân công', TEST: 'Kiểm tra kết nối' };
export const syncTrigger: Record<string, string> = { MANUAL: 'Thủ công', SCHEDULE: 'Theo lịch' };
export const hrEmployeeStatus: Record<string, { label: string; tone: Tone }> = {
  ACTIVE: { label: 'Đang làm việc', tone: 'success' }, ON_LEAVE: { label: 'Tạm nghỉ', tone: 'warning' }, TERMINATED: { label: 'Đã nghỉ việc', tone: 'danger' },
};
export const purchasePlanStatus: L = {
  DRAFT: { label: 'Nháp', tone: 'neutral' }, APPROVED: { label: 'Đã ban hành', tone: 'info' }, CLOSED: { label: 'Đã đóng', tone: 'success' }, CANCELLED: { label: 'Đã hủy', tone: 'neutral' },
};
export const planMethod: Record<string, string> = { RFQ: 'Mời báo giá', FRAMEWORK: 'Theo HĐ nguyên tắc', DIRECT: 'Mua trực tiếp' };
export const planProgress: L = {
  NOT_STARTED: { label: 'Chưa thực hiện', tone: 'neutral' }, IN_PROGRESS: { label: 'Đang mua', tone: 'warning' }, DONE: { label: 'Đã đặt hàng', tone: 'success' },
};

export const discrepancyStatus: L = {
  DRAFT: { label: 'Nháp', tone: 'neutral' }, CONFIRMED: { label: 'Chờ xử lý', tone: 'warning' }, RESOLVED: { label: 'Đã xử lý', tone: 'success' }, CANCELLED: { label: 'Đã hủy', tone: 'neutral' },
};
export const discrepancyIssue: Record<string, string> = { SHORT: 'Thiếu hàng', OVER: 'Thừa hàng', DEFECT: 'Hỏng / không đạt', WRONG_ITEM: 'Sai chủng loại' };
export const discrepancyResolution: Record<string, string> = { RETURN: 'Trả lại / không giao bù', REDELIVER: 'NCC giao bù', DISCOUNT: 'Giảm giá', ACCEPT: 'Chấp nhận' };
/** Resolutions allowed per issue type (same rule as the server). */
export const discrepancyResolutionsFor = (issue: string): string[] =>
  issue === 'SHORT' ? ['RETURN', 'REDELIVER'] : issue === 'OVER' ? ['RETURN', 'ACCEPT'] : ['RETURN', 'REDELIVER', 'DISCOUNT', 'ACCEPT'];
export const supplierRequestType: Record<string, string> = { ADVANCE: 'Tạm ứng', PAYMENT: 'Thanh toán', SETTLEMENT: 'Quyết toán' };
export const supplierRequestStatus: L = {
  DRAFT: { label: 'Nháp', tone: 'neutral' }, PENDING_APPROVAL: { label: 'Chờ duyệt', tone: 'warning' }, APPROVED: { label: 'Đã duyệt', tone: 'success' },
  REJECTED: { label: 'Từ chối', tone: 'danger' }, CANCELLED: { label: 'Đã hủy', tone: 'neutral' },
};
export const expenseCategory: Record<string, string> = {
  ELECTRICITY: 'Tiền điện', WATER: 'Tiền nước', TELECOM: 'Điện thoại – internet', RENT: 'Thuê mặt bằng – nhà ở', FUEL: 'Nhiên liệu', TRANSPORT: 'Vận chuyển – đi lại',
  OFFICE: 'Văn phòng phẩm', REPAIR: 'Sửa chữa nhỏ', FEE: 'Phí – lệ phí', OTHER: 'Chi phí khác',
};
export const expenseStatus = supplierRequestStatus;

// ---- V064 / V065: budget phasing, forecast, EAC, cost control ----
export const eacMethod: Record<string, string> = {
  COMMITTED: 'Theo cam kết (lớn hơn giữa cam kết và thực hiện)', BUDGET_REMAINING: 'Ít nhất bằng ngân sách (còn lại sẽ chi hết)',
  CPI: 'Theo chỉ số hiệu quả chi phí (CPI) từ tiến độ WBS',
};
export const eacBasis: L = {
  FORECAST: { label: 'Dự báo', tone: 'info' }, COMMITTED: { label: 'Cam kết', tone: 'neutral' }, BUDGET_REMAINING: { label: 'Ngân sách', tone: 'neutral' },
  CPI: { label: 'CPI', tone: 'info' },
};
export const budgetOverrunRule: Record<string, string> = {
  NONE: 'Không theo dõi', WARN: 'Cảnh báo dòng vượt ngân sách', BLOCK: 'Chặn duyệt cam kết vượt ngân sách',
};
export const forecastMethod: Record<string, string> = { MANUAL: 'Nhập số tiền còn lại', REMAINING_QTY: 'Khối lượng còn lại × đơn giá' };

/** V098: adjustment lines carried from the awarded quotation onto a contract / purchase order. */
export const adjustmentType: Record<string, string> = { DISCOUNT: 'Chiết khấu', SHIPPING: 'Vận chuyển', OTHER: 'Chi phí khác' };
