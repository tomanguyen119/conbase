// Pure helpers of the Gantt view (V085). Dates are ISO yyyy-MM-dd strings handled as whole UTC days, so no time zone can shift a bar.
import type { DependencyType, GanttTask } from '../../types/work';

export type Zoom = 'day' | 'week' | 'month' | 'quarter' | 'year';
export const zooms: { key: Zoom; label: string; px: number }[] = [
  { key: 'day', label: 'Ngày', px: 32 }, { key: 'week', label: 'Tuần', px: 14 }, { key: 'month', label: 'Tháng', px: 4 },
  { key: 'quarter', label: 'Quý', px: 1.6 }, { key: 'year', label: 'Năm', px: 0.5 },
];
export const pxPerDay = (z: Zoom) => zooms.find(x => x.key === z)!.px;

export const dependencyTypes: { key: DependencyType; label: string }[] = [
  { key: 'FS', label: 'Kết thúc → Bắt đầu (FS)' }, { key: 'SS', label: 'Bắt đầu → Bắt đầu (SS)' },
  { key: 'FF', label: 'Kết thúc → Kết thúc (FF)' }, { key: 'SF', label: 'Bắt đầu → Kết thúc (SF)' },
];

const MS = 86_400_000;
export const dayOf = (iso: string) => Math.round(Date.UTC(+iso.slice(0, 4), +iso.slice(5, 7) - 1, +iso.slice(8, 10)) / MS);
export const isoOf = (day: number) => new Date(day * MS).toISOString().slice(0, 10);
export const addDays = (iso: string, n: number) => isoOf(dayOf(iso) + n);

/** First and last day shown: every date of every task (plan, baseline, forecast, actual) plus a margin; null when nothing is dated. */
export function range(tasks: GanttTask[], extra: (string | null)[] = []): { from: number; to: number } | null {
  const days = [...tasks.flatMap(t => [t.startDate, t.dueDate, t.baselineStart, t.baselineDue, t.forecastStart, t.forecastDue, t.actualStart, t.completedDate]), ...extra]
    .filter((d): d is string => !!d).map(dayOf);
  if (days.length === 0) return null;
  return { from: Math.min(...days) - 3, to: Math.max(...days) + 7 };
}

/** Header ticks for the zoom: each label starts at the tick's day. */
export function ticks(from: number, to: number, z: Zoom): { day: number; label: string }[] {
  const out: { day: number; label: string }[] = [];
  for (let d = from; d <= to; d++) {
    const dt = new Date(d * MS); const dd = dt.getUTCDate(); const m = dt.getUTCMonth(); const y = dt.getUTCFullYear();
    const pad = (n: number) => String(n).padStart(2, '0');
    if (z === 'day') out.push({ day: d, label: String(dd) });
    else if (z === 'week' && dt.getUTCDay() === 1) out.push({ day: d, label: `${pad(dd)}/${pad(m + 1)}` });
    else if (z === 'month' && dd === 1) out.push({ day: d, label: `${pad(m + 1)}/${y}` });
    else if (z === 'quarter' && dd === 1 && m % 3 === 0) out.push({ day: d, label: `Q${m / 3 + 1}/${y}` });
    else if (z === 'year' && dd === 1 && m === 0) out.push({ day: d, label: String(y) });
  }
  return out;
}

/** The bar of a task: [start, due + 1) – a milestone is the single point of its day. */
export function span(start: string | null, due: string | null, milestone: boolean): { s: number; e: number } | null {
  if (!due) return null;
  if (milestone) return { s: dayOf(due), e: dayOf(due) };
  if (!start) return null;
  return { s: dayOf(start), e: dayOf(due) + 1 };
}

export type DragMode = 'move' | 'start' | 'end';
/** Dates after dragging a bar by `delta` days; never shorter than one day; a milestone only moves. */
export function dragged(t: Pick<GanttTask, 'startDate' | 'dueDate' | 'isMilestone'>, mode: DragMode, delta: number): { startDate: string; dueDate: string } | null {
  if (!t.dueDate || (!t.isMilestone && !t.startDate)) return null;
  const start = t.isMilestone ? t.dueDate : t.startDate!;
  if (t.isMilestone || mode === 'move') return { startDate: addDays(start, delta), dueDate: addDays(t.dueDate, delta) };
  if (mode === 'start') {
    const s = Math.min(dayOf(start) + delta, dayOf(t.dueDate));
    return { startDate: isoOf(s), dueDate: t.dueDate };
  }
  const e = Math.max(dayOf(t.dueDate) + delta, dayOf(start));
  return { startDate: start, dueDate: isoOf(e) };
}

/** Where a link leaves the predecessor and enters the successor (day positions on the axis). */
export function anchors(type: DependencyType, p: { s: number; e: number }, s: { s: number; e: number }): { from: number; to: number } {
  return {
    from: type === 'SS' || type === 'SF' ? p.s : p.e,
    to: type === 'FF' || type === 'SF' ? s.e : s.s,
  };
}

export const lagText = (lag: number) => (lag === 0 ? '' : lag > 0 ? ` +${lag} ngày` : ` ${lag} ngày`);
