import type { PagedResult } from '../../types/api';
import type { ExportFormat, ExportStatus, RunStatus, ScheduleDto, ScheduleInput } from '../../types/studio';

export const FORMATS: { value: ExportFormat; label: string; hint: string }[] = [
  { value: 'XLSX', label: 'Excel (.xlsx)', hint: 'Mỗi phần một bảng, số liệu giữ dạng số; kèm trang định nghĩa chỉ tiêu.' },
  { value: 'PDF', label: 'PDF', hint: 'Khổ A4 ngang, đánh số trang; biểu đồ được xuất dưới dạng bảng số liệu.' },
  { value: 'CSV', label: 'CSV (UTF-8)', hint: 'Dữ liệu thô để xử lý tiếp; ô bắt đầu bằng = + - @ được vô hiệu hóa.' },
  { value: 'XLSX_TEMPLATE', label: 'Excel theo mẫu của tôi', hint: 'Điền số liệu vào mẫu Excel bạn đã tải lên (giữ định dạng, công thức, biểu đồ của mẫu).' },
];
export const formatLabel = (f: ExportFormat) => FORMATS.find(x => x.value === f)?.label ?? f;

export const DAYS_OF_WEEK = ['Thứ Hai', 'Thứ Ba', 'Thứ Tư', 'Thứ Năm', 'Thứ Sáu', 'Thứ Bảy', 'Chủ nhật'];

export const STATUS: Record<ExportStatus | RunStatus, { label: string; tone: 'neutral' | 'info' | 'success' | 'warning' | 'danger' }> = {
  QUEUED: { label: 'Đang chờ', tone: 'neutral' },
  RUNNING: { label: 'Đang lập', tone: 'info' },
  DONE: { label: 'Hoàn tất', tone: 'success' },
  PARTIAL: { label: 'Một phần', tone: 'warning' },
  DENIED: { label: 'Không đủ quyền', tone: 'warning' },
  FAILED: { label: 'Lỗi', tone: 'danger' },
};

export const isFinished = (s: ExportStatus) => s === 'DONE' || s === 'DENIED' || s === 'FAILED';

/** “Thứ Hai hằng tuần lúc 07:30” – the schedule in words (Vietnam time). */
export function frequencyText(s: Pick<ScheduleDto, 'frequency' | 'timeOfDay' | 'dayOfWeek' | 'dayOfMonth'>): string {
  const at = `lúc ${s.timeOfDay}`;
  if (s.frequency === 'WEEKLY') return `${DAYS_OF_WEEK[(s.dayOfWeek ?? 1) - 1]} hằng tuần ${at}`;
  if (s.frequency === 'MONTHLY') return `Ngày ${s.dayOfMonth ?? 1} hằng tháng ${at}`;
  return `Hằng ngày ${at}`;
}

export function emptySchedule(reportId = 0): ScheduleInput {
  return {
    reportId, scheduleName: '', format: 'XLSX', templateId: null, parameters: null, frequency: 'WEEKLY', timeOfDay: '07:30', dayOfWeek: 1, dayOfMonth: null,
    recipientUserIds: [], deliverEmail: false, isActive: true,
  };
}

export function toInput(s: ScheduleDto): ScheduleInput {
  return {
    reportId: s.reportId, scheduleName: s.scheduleName, format: s.format, templateId: s.templateId, parameters: s.parameters, frequency: s.frequency,
    timeOfDay: s.timeOfDay, dayOfWeek: s.dayOfWeek, dayOfMonth: s.dayOfMonth, recipientUserIds: s.recipients.map(r => r.userId), deliverEmail: s.deliverEmail,
    isActive: s.isActive, rowVersion: s.rowVersion,
  };
}

/** Client-side checks mirroring the API (the API checks again): what is missing, by field. */
export function scheduleErrors(i: ScheduleInput): Partial<Record<keyof ScheduleInput, string>> {
  const e: Partial<Record<keyof ScheduleInput, string>> = {};
  if (!i.scheduleName.trim()) e.scheduleName = 'Nhập tên lịch gửi.';
  if (!i.reportId) e.reportId = 'Chọn báo cáo.';
  if (!/^([01]?\d|2[0-3]):[0-5]\d$/.test(i.timeOfDay)) e.timeOfDay = 'Giờ gửi theo dạng HH:mm.';
  if (i.frequency === 'WEEKLY' && !(i.dayOfWeek && i.dayOfWeek >= 1 && i.dayOfWeek <= 7)) e.dayOfWeek = 'Chọn thứ trong tuần.';
  if (i.frequency === 'MONTHLY' && !(i.dayOfMonth && i.dayOfMonth >= 1 && i.dayOfMonth <= 28)) e.dayOfMonth = 'Chọn ngày từ 1 đến 28.';
  if (i.format === 'XLSX_TEMPLATE' && !i.templateId) e.templateId = 'Chọn mẫu Excel.';
  if (i.recipientUserIds.length === 0) e.recipientUserIds = 'Chọn ít nhất một người nhận.';
  return e;
}

export const asPage = <T,>(items: T[] | undefined): PagedResult<T> | undefined =>
  items ? { items, page: 1, pageSize: Math.max(items.length, 1), total: items.length } : undefined;
