import type { Tone as BadgeTone } from '../../design-system/Badge';

type L = Record<string, { label: string; tone: BadgeTone }>;

export const categories: Record<string, string> = {
  PACKAGE_INFO: 'Thông tin gói thầu', INVESTOR: 'Chủ đầu tư / bên mời thầu', LOCATION: 'Địa điểm', SCOPE: 'Phạm vi công việc', DURATION: 'Thời gian thực hiện',
  QUALIFICATION: 'Điều kiện năng lực, kinh nghiệm', TECHNICAL: 'Yêu cầu kỹ thuật', PERSONNEL: 'Yêu cầu nhân sự', EQUIPMENT: 'Yêu cầu thiết bị',
  BID_SECURITY: 'Bảo đảm dự thầu', PERFORMANCE_BOND: 'Bảo lãnh thực hiện', PAYMENT: 'Điều kiện thanh toán', WARRANTY: 'Bảo hành', PENALTY: 'Phạt vi phạm',
  ACCEPTANCE: 'Nghiệm thu', EVALUATION: 'Tiêu chí chấm thầu', SUBMISSION: 'Nộp hồ sơ', OTHER: 'Khác',
};

export const units: Record<string, string> = { PERCENT: '%', DAYS: 'ngày', MONTHS: 'tháng', YEARS: 'năm', AMOUNT: 'đồng', COUNT: 'số lượng' };

export const reqStatus: L = {
  AI_EXTRACTED: { label: 'Chờ xác nhận', tone: 'warning' },
  USER_CONFIRMED: { label: 'Đã xác nhận', tone: 'success' },
  REJECTED: { label: 'Đã loại', tone: 'neutral' },
};

export const compliance: L = {
  UNASSESSED: { label: 'Chưa đánh giá', tone: 'neutral' },
  MET: { label: 'Đáp ứng', tone: 'success' },
  PARTIAL: { label: 'Đáp ứng một phần', tone: 'warning' },
  NOT_MET: { label: 'Chưa đáp ứng', tone: 'danger' },
  NOT_APPLICABLE: { label: 'Không áp dụng', tone: 'neutral' },
};

export const analysisStatus: L = {
  ANALYZED: { label: 'Đã đọc', tone: 'success' },
  TEXT_ONLY: { label: 'Chỉ lưu văn bản', tone: 'info' },
  NO_TEXT: { label: 'Không có chữ', tone: 'warning' },
  FAILED: { label: 'Lỗi', tone: 'danger' },
};

export const gapSeverity: L = {
  CRITICAL: { label: 'Nghiêm trọng', tone: 'danger' },
  WARNING: { label: 'Cần xử lý', tone: 'warning' },
  INFO: { label: 'Lưu ý', tone: 'info' },
};

export const recommendation: L = {
  BID: { label: 'Nên dự thầu', tone: 'success' },
  CONDITIONAL_BID: { label: 'Dự thầu có điều kiện', tone: 'warning' },
  NO_BID: { label: 'Không nên dự thầu', tone: 'danger' },
  INSUFFICIENT_DATA: { label: 'Chưa đủ dữ liệu', tone: 'neutral' },
};

export const evaluationStatus: L = {
  DRAFT: { label: 'Đang đánh giá', tone: 'info' },
  PENDING_APPROVAL: { label: 'Chờ duyệt quyết định', tone: 'warning' },
  DECIDED: { label: 'Đã quyết định', tone: 'success' },
  SUPERSEDED: { label: 'Đã thay thế', tone: 'neutral' },
};

export const scenarioTypes: Record<string, string> = { COMPETITIVE: 'Giá cạnh tranh', TARGET: 'Giá mục tiêu', SAFE: 'Giá an toàn', RISK: 'Giá theo rủi ro' };

export const components: Record<string, string> = {
  MATERIAL: 'Vật tư', LABOR: 'Nhân công', EQUIPMENT: 'Máy thi công', SUBCONTRACT: 'Thầu phụ', TRANSPORT: 'Vận chuyển', SITE_OVERHEAD: 'Chi phí chung công trường', OTHER: 'Chi phí khác',
};

export const lineBasis: Record<string, string> = { ESTIMATE: 'Từ dự toán', BOQ: 'Từ BOQ', MANUAL: 'Nhập tay' };

export const boqIssue: Record<string, string> = {
  MISSING_UNIT: 'Thiếu đơn vị', MISSING_QUANTITY: 'Thiếu khối lượng', MISSING_PRICE: 'Thiếu đơn giá', DUPLICATE_NO: 'Trùng số hiệu',
  NO_COST_CODE: 'Chưa gắn mã chi phí', PRICE_DEVIATION: 'Lệch giá lịch sử',
};

export const itemTypes: Record<string, string> = { WORK: 'Công việc', MATERIAL: 'Vật tư', LABOR: 'Nhân công', EQUIPMENT: 'Máy', PROVISIONAL: 'Tạm tính', SECTION: 'Hạng mục' };

export const valueText = (v: number | null, u: string | null) =>
  v == null ? '' : u === 'PERCENT' ? `${v.toLocaleString('vi-VN')}%` : u === 'AMOUNT' ? `${v.toLocaleString('vi-VN')} đ` : `${v.toLocaleString('vi-VN')} ${units[u ?? ''] ?? ''}`.trim();
