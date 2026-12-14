import type { Tone } from '../../design-system/Badge';

type L = Record<string, { label: string; tone: Tone }>;

export const accessRoleLabel: Record<string, string> = { VIEWER: 'Xem', REVIEWER: 'Xem + góp ý, gửi tài liệu', APPROVER: 'Xem + góp ý + phê duyệt' };
export const accessRoleShort: Record<string, string> = { VIEWER: 'Người xem', REVIEWER: 'Người góp ý', APPROVER: 'Người phê duyệt' };

export const docCategoryLabel: Record<string, string> = {
  DESIGN: 'Hồ sơ thiết kế', DRAWING: 'Bản vẽ', ACCEPTANCE: 'Hồ sơ nghiệm thu', MINUTES: 'Biên bản', QUALITY: 'Hồ sơ chất lượng',
  PAYMENT: 'Hồ sơ thanh toán', HANDOVER: 'Tài liệu bàn giao', OTHER: 'Khác',
};
export const itemTypeLabel: Record<string, string> = { DOCUMENT: 'Tài liệu', PHOTO: 'Ảnh hiện trường', FIELD_ISSUE: 'Vấn đề hiện trường', BIM_MODEL: 'Mô hình BIM' };

export const requestTypeLabel: Record<string, string> = {
  DESIGN: 'Phê duyệt thiết kế', SUBMITTAL: 'Phê duyệt vật liệu / mẫu', ACCEPTANCE: 'Hồ sơ nghiệm thu', PAYMENT: 'Hồ sơ thanh toán',
  MILESTONE: 'Xác nhận mốc', HANDOVER: 'Hồ sơ bàn giao', OTHER: 'Khác',
};

export const approvalStatus: L = {
  PENDING: { label: 'Chờ phê duyệt', tone: 'warning' }, APPROVED: { label: 'Đã phê duyệt', tone: 'success' }, REJECTED: { label: 'Từ chối', tone: 'danger' },
  NEEDS_INFO: { label: 'Cần bổ sung', tone: 'info' }, CANCELLED: { label: 'Đã hủy', tone: 'neutral' },
};
export const historyActionLabel: Record<string, string> = {
  SUBMIT: 'Trình', RESUBMIT: 'Trình lại', APPROVE: 'Phê duyệt', REJECT: 'Từ chối', REQUEST_INFO: 'Yêu cầu bổ sung', CANCEL: 'Hủy yêu cầu',
};

export const threadKindLabel: Record<string, string> = { COMMENT: 'Bình luận', CLARIFICATION: 'Yêu cầu làm rõ', FEEDBACK: 'Phản hồi' };
export const threadStatus: L = {
  OPEN: { label: 'Chờ nhà thầu trả lời', tone: 'warning' }, ANSWERED: { label: 'Đã trả lời', tone: 'info' }, CLOSED: { label: 'Đã đóng', tone: 'neutral' },
};
export const targetTypeLabel: Record<string, string> = {
  PROJECT: 'Dự án', PUBLICATION: 'Tài liệu / nội dung', REPORT: 'Báo cáo', APPROVAL: 'Yêu cầu phê duyệt', MILESTONE: 'Mốc', WBS: 'Hạng mục',
};

export const reportTypeLabel: Record<string, string> = { WEEKLY: 'Báo cáo tuần', MONTHLY: 'Báo cáo tháng' };
export const reportStatus: L = {
  DRAFT: { label: 'Bản nháp', tone: 'neutral' }, PUBLISHED: { label: 'Đã công bố', tone: 'success' }, WITHDRAWN: { label: 'Đã thu hồi', tone: 'danger' },
};
export const publicationStatus: L = { ACTIVE: { label: 'Đang công bố', tone: 'success' }, WITHDRAWN: { label: 'Đã thu hồi', tone: 'neutral' } };

/** Progress state of a WBS item against its plan – always shown with a text label, never colour alone. */
export const wbsState: L = {
  DONE: { label: 'Hoàn thành', tone: 'success' }, ON_TRACK: { label: 'Đúng kế hoạch', tone: 'info' }, DELAYED: { label: 'Chậm', tone: 'danger' },
  NOT_STARTED: { label: 'Chưa bắt đầu', tone: 'neutral' }, NO_PLAN: { label: 'Chưa có kế hoạch', tone: 'neutral' },
};
export const milestoneStatus: L = {
  PLANNED: { label: 'Theo kế hoạch', tone: 'info' }, ACHIEVED: { label: 'Đã đạt', tone: 'success' }, DELAYED: { label: 'Chậm', tone: 'danger' },
  CANCELLED: { label: 'Đã hủy', tone: 'neutral' },
};
export const milestoneTypeLabel: Record<string, string> = { ACCEPTANCE: 'Nghiệm thu', PAYMENT: 'Thanh toán', HANDOVER: 'Bàn giao', OTHER: 'Khác' };
export const acceptanceStatus: L = {
  DRAFT: { label: 'Đang lập', tone: 'neutral' }, PENDING_APPROVAL: { label: 'Chờ duyệt', tone: 'warning' }, APPROVED: { label: 'Đã nghiệm thu', tone: 'success' },
  REJECTED: { label: 'Từ chối', tone: 'danger' }, CANCELLED: { label: 'Đã hủy', tone: 'neutral' },
};
export const issueSeverity: L = {
  LOW: { label: 'Thấp', tone: 'neutral' }, MEDIUM: { label: 'Trung bình', tone: 'info' }, HIGH: { label: 'Cao', tone: 'warning' }, CRITICAL: { label: 'Nghiêm trọng', tone: 'danger' },
};
export const issueStatus: L = {
  OPEN: { label: 'Mới', tone: 'warning' }, IN_PROGRESS: { label: 'Đang xử lý', tone: 'info' }, RESOLVED: { label: 'Đã xử lý', tone: 'success' },
  VERIFIED: { label: 'Đã kiểm tra', tone: 'success' }, CANCELLED: { label: 'Đã hủy', tone: 'neutral' },
};
export const activityActionLabel: Record<string, string> = {
  VIEW_OVERVIEW: 'Xem tổng quan', VIEW_FINANCE: 'Xem tài chính', VIEW_REPORT: 'Xem báo cáo', DOWNLOAD: 'Tải tài liệu', UPLOAD: 'Gửi tài liệu',
  THREAD_CREATE: 'Tạo trao đổi', THREAD_REPLY: 'Trả lời trao đổi', THREAD_CLOSE: 'Đóng trao đổi', ASK: 'Hỏi trợ lý', REAUTH_FAILED: 'Xác thực lại thất bại',
  APPROVAL_APPROVE: 'Phê duyệt', APPROVAL_REJECT: 'Từ chối', APPROVAL_REQUEST_INFO: 'Yêu cầu bổ sung',
  PUBLISH: 'Công bố', PUBLISH_VERSION: 'Công bố phiên bản mới', WITHDRAW: 'Thu hồi', REPORT_PUBLISH: 'Công bố báo cáo', REPORT_WITHDRAW: 'Thu hồi báo cáo',
  APPROVAL_SUBMIT: 'Trình phê duyệt', APPROVAL_RESUBMIT: 'Trình lại', APPROVAL_CANCEL: 'Hủy yêu cầu phê duyệt',
  REPORT_CREATE: 'Lập báo cáo', CLIENT_USER_CREATE: 'Tạo tài khoản CĐT', CLIENT_USER_DEACTIVATE: 'Khóa tài khoản CĐT', CLIENT_USER_RESET_PASSWORD: 'Đặt lại mật khẩu CĐT',
  ACCESS_GRANT: 'Cấp quyền', ACCESS_UPDATE: 'Sửa quyền', ACCESS_REVOKE: 'Thu hồi quyền', SETTING_UPDATE: 'Cập nhật cấu hình',
};
export const label = (m: Record<string, string>, k: string | null | undefined) => (k ? m[k] ?? k : '—');

/** Error codes the portal API returns, mapped to plain Vietnamese guidance. Unknown codes fall back to the server message. */
export const portalErrorText: Record<string, string> = {
  REAUTH_FAILED: 'Mật khẩu không đúng. Quyết định chưa được ghi nhận.',
  REAUTH_LOCKED: 'Tài khoản đang tạm khóa do nhập sai mật khẩu nhiều lần. Vui lòng thử lại sau.',
  APPROVAL_NOT_PENDING: 'Yêu cầu này không còn ở trạng thái chờ phê duyệt.',
};
