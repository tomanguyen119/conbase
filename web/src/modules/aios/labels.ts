import type { Tone } from '../../design-system/Badge';
import type { ExecutionLevel } from '../../types/aios';

type L = Record<string, { label: string; tone: Tone }>;

export const agentStatus: L = {
  DRAFT: { label: 'Nháp', tone: 'neutral' }, ACTIVE: { label: 'Đang chạy', tone: 'success' },
  PAUSED: { label: 'Tạm dừng', tone: 'warning' }, RETIRED: { label: 'Ngừng sử dụng', tone: 'neutral' },
};

export const runStatus: L = {
  QUEUED: { label: 'Đang chờ', tone: 'info' }, RUNNING: { label: 'Đang chạy', tone: 'primary' },
  WAITING_APPROVAL: { label: 'Chờ người duyệt', tone: 'warning' }, SUCCEEDED: { label: 'Hoàn thành', tone: 'success' },
  FAILED: { label: 'Lỗi', tone: 'danger' }, CANCELLED: { label: 'Đã hủy', tone: 'neutral' },
  TIMED_OUT: { label: 'Quá hạn', tone: 'danger' }, ESCALATED: { label: 'Chuyển người xử lý', tone: 'danger' },
};

export const stepStatus: L = {
  RUNNING: { label: 'Đang chạy', tone: 'primary' }, SUCCEEDED: { label: 'Xong', tone: 'success' }, FAILED: { label: 'Lỗi', tone: 'danger' },
  SKIPPED: { label: 'Bỏ qua', tone: 'neutral' }, WAITING_APPROVAL: { label: 'Chờ duyệt', tone: 'warning' },
};

export const toolStatus: L = {
  SUCCEEDED: { label: 'Thành công', tone: 'success' }, FAILED: { label: 'Lỗi', tone: 'danger' }, DENIED: { label: 'Bị chặn', tone: 'danger' },
  PENDING_APPROVAL: { label: 'Chờ duyệt', tone: 'warning' }, SIMULATED: { label: 'Mô phỏng', tone: 'info' },
};

export const eventStatus: L = {
  PENDING: { label: 'Chờ xử lý', tone: 'info' }, DISPATCHED: { label: 'Đã kích hoạt', tone: 'success' }, NO_SUBSCRIBER: { label: 'Không ai đăng ký', tone: 'neutral' },
  SUPPRESSED: { label: 'Bị chặn (dừng khẩn cấp)', tone: 'warning' }, FAILED: { label: 'Lỗi', tone: 'danger' },
  DEAD_LETTER: { label: 'Lỗi – cần xử lý tay', tone: 'danger' },
};

export const levels: ExecutionLevel[] = ['OBSERVE', 'RECOMMEND', 'PROPOSE', 'EXECUTE'];
export const levelInfo: Record<ExecutionLevel, { label: string; hint: string; tone: Tone }> = {
  OBSERVE: { label: 'Quan sát', hint: 'Chỉ đọc dữ liệu và báo cáo.', tone: 'neutral' },
  RECOMMEND: { label: 'Khuyến nghị', hint: 'Được gửi thông báo, khuyến nghị; không lập chứng từ.', tone: 'info' },
  PROPOSE: { label: 'Đề xuất', hint: 'Lập chứng từ NHÁP; mọi thao tác ghi đều chờ người xác nhận.', tone: 'primary' },
  EXECUTE: { label: 'Tự thực hiện', hint: 'Thao tác rủi ro thấp được tự thực hiện – chỉ mở khi đánh giá của phiên bản hiện tại đạt ngưỡng.', tone: 'warning' },
};

export const domains: Record<string, string> = {
  PROCUREMENT: 'Mua hàng', MATERIAL: 'Vật tư', FINANCE: 'Tài chính', SUPPLIER: 'Nhà cung cấp', DATA: 'Dữ liệu', WORKFLOW: 'Quy trình',
  DOCUMENT: 'Tài liệu', PROJECT: 'Dự án', CONTRACT: 'Hợp đồng', TENDER: 'Đấu thầu', BIM: 'BIM', BENCHMARK: 'Benchmark', GENERAL: 'Chung',
};

export const triggers: Record<string, string> = { EVENT: 'Sự kiện', SCHEDULE: 'Định kỳ', MANUAL: 'Thủ công', EVAL: 'Đánh giá', DELEGATION: 'Giao việc' };

export const stepTypes: Record<string, string> = { AGENT: 'Agent', TOOL: 'Công cụ', CONDITION: 'Điều kiện', APPROVAL: 'Phê duyệt', NOTIFY: 'Thông báo' };

/** 0–1 rate → "87,5%" (null stays "—"). */
export const rate = (v: number | null | undefined) => (v == null ? '—' : `${(Math.round(v * 1000) / 10).toLocaleString('vi-VN')}%`);
/** Model cost in USD with enough precision for small amounts. */
export const usd = (v: number | null | undefined) => (v == null ? '—' : `$${(Math.round(v * 10000) / 10000).toLocaleString('en-US', { maximumFractionDigits: 4 })}`);

/** Raising autonomy needs a reason; EXECUTE additionally needs an open evaluation gate (the server enforces both). */
export function levelChangeProblem(from: ExecutionLevel, to: ExecutionLevel, reason: string, gateOpen: boolean): string | null {
  if (from === to) return 'Chọn mức khác mức hiện tại.';
  const raising = levels.indexOf(to) > levels.indexOf(from);
  if (raising && !reason.trim()) return 'Nhập lý do nâng mức thực thi.';
  if (to === 'EXECUTE' && !gateOpen) return 'Phiên bản hiện tại chưa có lần đánh giá đạt ngưỡng – chưa thể bật tự thực hiện.';
  return null;
}
