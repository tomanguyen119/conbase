/**
 * Pure date helpers of the work calendar, workload and timesheet (V086). Dates are ISO "yyyy-MM-dd" strings handled in UTC
 * arithmetic so the browser's own time zone never shifts a day; "today" always comes from the server (Asia/Ho_Chi_Minh).
 */
export type CalendarMode = 'month' | 'week' | 'agenda';

const parse = (iso: string) => { const [y, m, d] = iso.split('-').map(Number); return Date.UTC(y!, m! - 1, d!); };
const fmt = (ms: number) => new Date(ms).toISOString().slice(0, 10);
const DAY = 86_400_000;

export const addDays = (iso: string, n: number) => fmt(parse(iso) + n * DAY);
export const diffDays = (a: string, b: string) => Math.round((parse(b) - parse(a)) / DAY);
/** ISO weekday: 1 = Monday … 7 = Sunday. */
export const isoDay = (iso: string) => { const d = new Date(parse(iso)).getUTCDay(); return d === 0 ? 7 : d; };
export const monday = (iso: string) => addDays(iso, 1 - isoDay(iso));
export const monthStart = (iso: string) => `${iso.slice(0, 7)}-01`;
export const addMonths = (iso: string, n: number) => {
  const [y, m] = iso.split('-').map(Number);
  const t = new Date(Date.UTC(y!, m! - 1 + n, 1));
  return fmt(t.getTime());
};
export const monthEnd = (iso: string) => addDays(addMonths(monthStart(iso), 1), -1);

/** The visible range of a mode around an anchor date. Month = whole Monday-weeks covering the month; agenda = 4 weeks. */
export function rangeOf(mode: CalendarMode, anchor: string): { from: string; to: string } {
  if (mode === 'week') { const f = monday(anchor); return { from: f, to: addDays(f, 6) }; }
  if (mode === 'agenda') { const f = monday(anchor); return { from: f, to: addDays(f, 27) }; }
  const f = monday(monthStart(anchor));
  return { from: f, to: addDays(monday(monthEnd(anchor)), 6) };
}

/** Next/previous anchor for the navigation buttons. */
export const step = (mode: CalendarMode, anchor: string, dir: 1 | -1) =>
  mode === 'month' ? addMonths(monthStart(anchor), dir) : addDays(anchor, dir * (mode === 'week' ? 7 : 28));

/** Calendar grid rows (weeks of 7 ISO dates) of a range that starts on a Monday. */
export function weeks(from: string, to: string): string[][] {
  const out: string[][] = [];
  for (let d = from; d <= to; d = addDays(d, 7)) out.push(Array.from({ length: 7 }, (_, i) => addDays(d, i)));
  return out;
}

export const days = (from: string, to: string) => { const out: string[] = []; for (let d = from; d <= to; d = addDays(d, 1)) out.push(d); return out; };

/** A task shows on the day it starts and on the day it is due (a one-day task only once); with no start date only on the due date. */
export function marks(t: { startDate: string | null; dueDate: string | null }): { date: string; kind: 'start' | 'due' | 'single' }[] {
  const s = t.startDate ?? t.dueDate; const d = t.dueDate ?? t.startDate;
  if (!s || !d) return [];
  return s === d ? [{ date: d, kind: 'single' }] : [{ date: s, kind: 'start' }, { date: d, kind: 'due' }];
}

/** Moves a task by whole days keeping its duration (the "Dời lịch" shortcuts); the server's preview decides cascades. */
export function shifted(t: { startDate: string | null; dueDate: string | null }, n: number): { start: string; due: string } | null {
  const d = t.dueDate ?? t.startDate; const s = t.startDate ?? d;
  if (!s || !d) return null;
  return { start: addDays(s, n), due: addDays(d, n) };
}

/** Arrow-key navigation inside the month/week grid: returns the date to focus. */
export function moveFocus(date: string, key: string): string | null {
  switch (key) {
    case 'ArrowLeft': return addDays(date, -1);
    case 'ArrowRight': return addDays(date, 1);
    case 'ArrowUp': return addDays(date, -7);
    case 'ArrowDown': return addDays(date, 7);
    case 'Home': return monday(date);
    case 'End': return addDays(monday(date), 6);
    default: return null;
  }
}

const weekdayNames = ['Thứ Hai', 'Thứ Ba', 'Thứ Tư', 'Thứ Năm', 'Thứ Sáu', 'Thứ Bảy', 'Chủ Nhật'];
const weekdayShort = ['T2', 'T3', 'T4', 'T5', 'T6', 'T7', 'CN'];
export const weekdayName = (isoDayNo: number) => weekdayNames[isoDayNo - 1] ?? '';
export const weekdayShortName = (isoDayNo: number) => weekdayShort[isoDayNo - 1] ?? '';
export const dm = (iso: string) => `${iso.slice(8, 10)}/${iso.slice(5, 7)}`;
export const monthTitle = (iso: string) => `Tháng ${Number(iso.slice(5, 7))}/${iso.slice(0, 4)}`;

/** Load/capacity label: overload is said in words, never by colour alone. */
export function loadState(load: number, capacity: number): { label: string; tone: 'danger' | 'warning' | 'success' | 'neutral' } {
  if (capacity <= 0) return load > 0 ? { label: 'Ngoài giờ làm', tone: 'danger' } : { label: 'Nghỉ', tone: 'neutral' };
  if (load > capacity) return { label: 'Quá tải', tone: 'danger' };
  if (load >= capacity * 0.8) return { label: 'Gần đủ', tone: 'warning' };
  return load > 0 ? { label: 'Còn trống', tone: 'success' } : { label: 'Trống', tone: 'neutral' };
}

/** Hours typed in a timesheet cell: "", "0" → delete; otherwise 0.25–24 in quarter hours; accepts "1,5". */
export function parseHours(s: string): { ok: true; hours: number | null } | { ok: false; error: string } {
  const t = s.trim().replace(',', '.');
  if (t === '' || Number(t) === 0) return { ok: true, hours: null };
  const n = Number(t);
  if (!Number.isFinite(n)) return { ok: false, error: 'Nhập số giờ.' };
  if (n < 0.25 || n > 24) return { ok: false, error: 'Số giờ từ 0,25 đến 24.' };
  if (Math.round(n * 4) !== n * 4) return { ok: false, error: 'Số giờ theo bước 0,25 (15 phút).' };
  return { ok: true, hours: n };
}

export const hoursText = (h: number) => (Math.round(h * 100) / 100).toLocaleString('vi-VN', { maximumFractionDigits: 2 });

/** V092 – short text of a working-calendar day: "Nghỉ: name", "Nghỉ một phần (4 giờ làm): name", "Làm bù: name". */
export function calendarDayText(d: { dayType: 'HOLIDAY' | 'WORKDAY'; dayName: string; hours: number }): string {
  if (d.dayType === 'WORKDAY') return `Làm bù: ${d.dayName}`;
  return d.hours > 0 ? `Nghỉ một phần (${hoursText(d.hours)} giờ làm): ${d.dayName}` : `Nghỉ: ${d.dayName}`;
}

/** V092 – the badge text of a calendar day in a grid header. */
export const calendarDayShort = (d: { dayType: 'HOLIDAY' | 'WORKDAY'; hours: number }) =>
  d.dayType === 'WORKDAY' ? 'Làm bù' : d.hours > 0 ? 'Nghỉ một phần' : 'Nghỉ';
