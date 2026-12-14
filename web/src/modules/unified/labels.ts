import type { Tone } from '../../design-system';
import type { CommandOutcome, DataKind, ExecutionLevel, RiskBand, RiskDomain, RiskLevel } from '../../types/unified';

export const levelInfo: Record<RiskLevel, { label: string; tone: Tone }> = {
  LOW: { label: 'Thấp', tone: 'success' },
  WATCH: { label: 'Theo dõi', tone: 'warning' },
  HIGH: { label: 'Cao', tone: 'danger' },
  CRITICAL: { label: 'Nghiêm trọng', tone: 'danger' },
  UNKNOWN: { label: 'Chưa đánh giá', tone: 'neutral' },
};

export const bandInfo: Record<RiskBand, { label: string; tone: Tone }> = {
  OK: { label: 'Ổn', tone: 'success' },
  WATCH: { label: 'Theo dõi', tone: 'warning' },
  HIGH: { label: 'Cao', tone: 'danger' },
  CRITICAL: { label: 'Nghiêm trọng', tone: 'danger' },
  INSUFFICIENT: { label: 'Thiếu dữ liệu', tone: 'neutral' },
};

/** XIII: a forecast is never shown as an actual – the kind is always printed next to the number. */
export const kindInfo: Record<DataKind, { label: string; tone: Tone; hint: string }> = {
  ACTUAL: { label: 'Thực tế', tone: 'neutral', hint: 'Số liệu đã ghi nhận trong hệ thống.' },
  CONFIRMED: { label: 'Đã xác nhận', tone: 'success', hint: 'Số liệu đã được người có trách nhiệm xác nhận.' },
  PLAN: { label: 'Kế hoạch', tone: 'info', hint: 'Giá trị theo kế hoạch / ngân sách.' },
  FORECAST: { label: 'Dự báo', tone: 'primary', hint: 'Giá trị dự báo – không phải số thực tế.' },
  INFERRED: { label: 'Suy luận', tone: 'warning', hint: 'Do quy tắc hoặc AI suy ra – cần người kiểm tra.' },
};

export const domainLabel: Record<RiskDomain | string, string> = {
  SCHEDULE: 'Tiến độ', COST: 'Chi phí & lợi nhuận', CASH: 'Dòng tiền', CONTRACT: 'Hợp đồng', FIELD: 'Hiện trường', CLIENT: 'Chủ đầu tư',
  BIM: 'BIM / Digital Twin', BENCHMARK: 'So sánh chuẩn',
};

export const severityInfo: Record<string, { label: string; tone: Tone }> = {
  HIGH: { label: 'Ưu tiên cao', tone: 'danger' }, MEDIUM: { label: 'Trung bình', tone: 'warning' }, LOW: { label: 'Thấp', tone: 'neutral' },
};

export const recStatusInfo: Record<string, { label: string; tone: Tone }> = {
  OPEN: { label: 'Mới', tone: 'primary' }, ACKNOWLEDGED: { label: 'Đang xử lý', tone: 'info' }, DISMISSED: { label: 'Đã bỏ qua', tone: 'neutral' },
  RESOLVED: { label: 'Đã hết (dữ liệu đã thay đổi)', tone: 'success' },
};

export const outcomeLabel: Record<CommandOutcome, string> = {
  ANSWERED: 'Đã trả lời', NAVIGATED: 'Mở màn hình', NEEDS_PROJECT: 'Cần chọn dự án', AMBIGUOUS: 'Cần chọn dự án', FORBIDDEN: 'Không có quyền', UNKNOWN: 'Chưa hiểu',
};

export const sourceLabel: Record<string, string> = { SCHEDULED: 'Định kỳ hằng ngày', EVENT: 'Theo sự kiện', MANUAL: 'Tính lại thủ công', LIVE: 'Vừa tính' };

/** Allowed human transitions of a recommendation (RESOLVED is the system's, from the data). */
export function nextStatuses(status: string): ('OPEN' | 'ACKNOWLEDGED' | 'DISMISSED')[] {
  switch (status) {
    case 'OPEN': return ['ACKNOWLEDGED', 'DISMISSED'];
    case 'ACKNOWLEDGED': return ['DISMISSED', 'OPEN'];
    case 'DISMISSED': return ['OPEN'];
    default: return [];
  }
}

export const decisionLabel: Record<string, string> = { ACKNOWLEDGED: 'Nhận xử lý', DISMISSED: 'Bỏ qua', OPEN: 'Mở lại' };

/** A dismissal needs a reason so the next reader knows why the system's suggestion was not followed. */
export function decisionProblem(to: string, note: string): string | null {
  if (to === 'DISMISSED' && !note.trim()) return 'Nhập lý do bỏ qua khuyến nghị.';
  if (note.length > 1000) return 'Ghi chú tối đa 1000 ký tự.';
  return null;
}

/** Only internal routes are followed from server data. */
export const safeRoute = (r: string | null | undefined): string | null => (r && r.startsWith('/') && !r.startsWith('//') ? r : null);

/** Spec levels L1–L5 mapped onto the engine's execution levels. */
export const specLevel: Record<ExecutionLevel, string> = {
  OBSERVE: 'L1–L2 Hỗ trợ / Gợi ý', RECOMMEND: 'L2 Gợi ý', PROPOSE: 'L3–L4 Soạn nháp / Thực hiện khi được duyệt', EXECUTE: 'L5 Tự chủ có kiểm soát',
};

export function ruleProblem(agentId: string, domain: string, tool: string): string | null {
  return !agentId && !domain && !tool.trim() ? 'Chọn ít nhất một trong: agent, lĩnh vực, công cụ.' : null;
}

