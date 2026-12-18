// Pure helpers of recurring tasks and templates (V087). Same date rules as the server (RecurrenceMath); the server recomputes everything –
// the screen only previews. Dates are ISO yyyy-MM-dd strings handled as whole UTC days.
import type { HolidayPolicy, RecurrenceFrequency, RecurrenceStatus, TaskRecurrenceDto, TaskTemplateItemDto, TaskTemplateItemInput } from '../../types/workTemplates';
import { addDays, dayOf, isoOf } from './ganttModel';

/** Monday = 1, Tuesday = 2, Wednesday = 4 … Sunday = 64 (same bits as the server). */
export const weekDays: { bit: number; short: string; label: string }[] = [
  { bit: 1, short: 'T2', label: 'Thứ Hai' }, { bit: 2, short: 'T3', label: 'Thứ Ba' }, { bit: 4, short: 'T4', label: 'Thứ Tư' },
  { bit: 8, short: 'T5', label: 'Thứ Năm' }, { bit: 16, short: 'T6', label: 'Thứ Sáu' }, { bit: 32, short: 'T7', label: 'Thứ Bảy' },
  { bit: 64, short: 'CN', label: 'Chủ nhật' },
];
export const frequencyLabel: Record<RecurrenceFrequency, string> = { DAILY: 'Theo ngày', WEEKLY: 'Theo tuần', MONTHLY: 'Theo tháng' };
export const statusLabel: Record<RecurrenceStatus, { label: string; tone: 'success' | 'warning' | 'neutral' }> = {
  ACTIVE: { label: 'Đang chạy', tone: 'success' }, PAUSED: { label: 'Tạm dừng', tone: 'warning' }, ENDED: { label: 'Đã kết thúc', tone: 'neutral' },
};

export interface RuleShape { frequency: RecurrenceFrequency; intervalCount: number; weekDays: number | null; monthDay: number | null; startDate: string; endDate: string | null }

/** ISO weekday index 0 = Monday … 6 = Sunday. */
const isoDow = (iso: string) => (new Date(`${iso}T00:00:00Z`).getUTCDay() + 6) % 7;
const daysInMonth = (y: number, m0: number) => new Date(Date.UTC(y, m0 + 1, 0)).getUTCDate();

/** The rule's dates in [from, to] (inclusive), in order. */
export function between(r: RuleShape, from: string, to: string): string[] {
  const n = Math.max(1, Math.floor(r.intervalCount || 1));
  const last = r.endDate && r.endDate < to ? r.endDate : to;
  const first = from > r.startDate ? from : r.startDate;
  const out: string[] = [];
  if (first > last) return out;
  if (r.frequency === 'DAILY') {
    const gap = dayOf(first) - dayOf(r.startDate);
    for (let d = dayOf(r.startDate) + Math.ceil(gap / n) * n; d <= dayOf(last); d += n) out.push(isoOf(d));
  } else if (r.frequency === 'WEEKLY') {
    const mask = r.weekDays ?? 0;
    if (mask < 1 || mask > 127) return out;
    const monday0 = dayOf(r.startDate) - isoDow(r.startDate);
    const weeks = Math.floor((dayOf(first) - monday0) / 7);
    for (let monday = monday0 + 7 * Math.floor(weeks / n) * n; monday <= dayOf(last); monday += 7 * n)
      for (let i = 0; i < 7; i++) {
        const d = monday + i;
        if (d < dayOf(first) || d > dayOf(last)) continue;
        if (mask & (1 << i)) out.push(isoOf(d));
      }
  } else {
    const day = r.monthDay ?? 0;
    if (day < 1 || day > 31) return out;
    const sy = +r.startDate.slice(0, 4), sm = +r.startDate.slice(5, 7) - 1;
    const months = (+first.slice(0, 4) - sy) * 12 + (+first.slice(5, 7) - 1) - sm;
    for (let k = Math.max(0, Math.floor(months / n) * n); ; k += n) {
      const y = sy + Math.floor((sm + k) / 12), m0 = (sm + k) % 12;
      const d = isoOf(Math.round(Date.UTC(y, m0, Math.min(day, daysInMonth(y, m0))) / 86_400_000));
      if (d > last) break;
      if (d >= first) out.push(d);
    }
  }
  return out;
}

/** The next `count` dates on or after `from` (at most three years ahead). */
export const upcoming = (r: RuleShape, from: string, count: number) => between(r, from, addDays(from, 3 * 366)).slice(0, count);

/** "Mỗi 2 tuần vào T2, T4" – the schedule in words (text, never colour only). */
export function describe(r: Pick<TaskRecurrenceDto, 'frequency' | 'intervalCount' | 'weekDays' | 'monthDay'>): string {
  const n = r.intervalCount;
  if (r.frequency === 'DAILY') return n === 1 ? 'Hằng ngày' : `Mỗi ${n} ngày`;
  if (r.frequency === 'WEEKLY') {
    const days = weekDays.filter(w => (r.weekDays ?? 0) & w.bit).map(w => w.short).join(', ');
    return `${n === 1 ? 'Hằng tuần' : `Mỗi ${n} tuần`} vào ${days || '—'}`;
  }
  const d = r.monthDay ?? 1;
  return `Ngày ${d} ${n === 1 ? 'hằng tháng' : `mỗi ${n} tháng`}${d > 28 ? ' (tháng không có ngày này: ngày cuối tháng)' : ''}`;
}

/** Template items as the editor's rows (keys = item ids). */
export const itemsToInput = (items: TaskTemplateItemDto[]): TaskTemplateItemInput[] => items.map(i => ({
  key: `i${i.id}`, parentKey: i.parentItemId ? `i${i.parentItemId}` : null, title: i.title, description: i.description, priority: i.priority,
  estimatedHours: i.estimatedHours, startOffsetDays: i.startOffsetDays, dueOffsetDays: i.dueOffsetDays, requiresApproval: i.requiresApproval,
  checklist: i.checklist,
}));

/** Depth of each editor row (0 = top level); rows are kept parent-first. */
export function depths(items: TaskTemplateItemInput[]): number[] {
  const at = new Map<string, number>();
  return items.map(i => { const d = i.parentKey ? (at.get(i.parentKey) ?? 0) + 1 : 0; at.set(i.key, d); return d; });
}

/** Index after the last descendant of row `index` (where a new child or the row's subtree ends). */
export function subtreeEnd(items: TaskTemplateItemInput[], index: number): number {
  const d = depths(items);
  let j = index + 1;
  while (j < items.length && d[j] > d[index]) j++;
  return j;
}

/** Problems the server would refuse, shown before sending (the server checks again). */
export function itemProblems(items: TaskTemplateItemInput[]): string | null {
  if (items.length === 0) return 'Mẫu cần ít nhất một công việc.';
  if (items.length > 200) return 'Tối đa 200 công việc trong một mẫu.';
  const d = depths(items);
  for (let k = 0; k < items.length; k++) {
    const i = items[k];
    if (!i.title.trim()) return `Công việc thứ ${k + 1} chưa có tên.`;
    if (d[k] >= 5) return 'Tối đa 5 cấp công việc con.';
    for (const o of [i.startOffsetDays, i.dueOffsetDays]) if (o != null && (!Number.isInteger(o) || o < 0 || o > 3650)) return `“${i.title}”: số ngày phải từ 0 đến 3650.`;
    if (i.startOffsetDays != null && i.dueOffsetDays != null && i.startOffsetDays > i.dueOffsetDays) return `“${i.title}”: ngày hạn phải sau ngày bắt đầu.`;
    if (i.estimatedHours != null && (!Number.isFinite(i.estimatedHours) || i.estimatedHours < 0)) return `“${i.title}”: giờ ước tính không hợp lệ.`;
  }
  return null;
}

/** The dates a template item gets when applied on `start` (null = no date). */
export const appliedDate = (start: string, offset: number | null) => (offset == null || !start ? null : addDays(start, offset));

/** Today's business date in Vietnam (the server's IClock.Today), whatever the browser's time zone. */
export const vnToday = (now = new Date()) => new Date(now.getTime() + 7 * 3_600_000).toISOString().slice(0, 10);

/** V092 – what an occurrence on a day off (holiday or weekly day off of the Lịch làm việc) does; KEEP = the behaviour before V092. */
export const holidayPolicyLabel: Record<HolidayPolicy, string> = {
  KEEP: 'Giữ nguyên ngày', SHIFT: 'Dời sang ngày làm việc kế tiếp', SKIP: 'Bỏ qua lần đó',
};
