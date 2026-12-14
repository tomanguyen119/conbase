import { HttpError } from '../../services/http';
import type { WbsProgressDto } from '../../types/clientportal';
import { portalErrorText } from './labels';

/** Server error → message for the user (known portal codes get plain guidance). */
export const errText = (e: unknown) =>
  e instanceof HttpError ? portalErrorText[e.error.code] ?? e.error.message : e instanceof Error ? e.message : String(e);

export const DAY = 86_400_000;
export const day = (s: string) => { const [y, m, d] = s.split('-').map(Number); return Date.UTC(y, m - 1, d) / DAY; };

/** Time span covering every planned and actual date of the items (null when nothing is scheduled). */
export function ganttRange(items: WbsProgressDto[], asOf?: string): { start: number; end: number } | null {
  const ds: number[] = [];
  for (const i of items) for (const v of [i.plannedStart, i.plannedEnd, i.actualStart, i.actualEnd]) if (v) ds.push(day(v));
  if (!ds.length) return null;
  if (asOf) ds.push(day(asOf));
  const start = Math.min(...ds), end = Math.max(...ds);
  return { start, end: end === start ? start + 1 : end + 1 };
}

