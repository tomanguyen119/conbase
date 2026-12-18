/** V093 – SLA state of an approval task as text (never colour alone). */
export interface SlaState { overdue: boolean; text: string; soon: boolean }

const human = (ms: number) => {
  const minutes = Math.max(1, Math.round(ms / 60_000));
  if (minutes < 60) return `${minutes} phút`;
  const hours = Math.round(minutes / 60);
  if (hours < 48) return `${hours} giờ`;
  return `${Math.round(hours / 24)} ngày`;
};

/** Server timestamps are UTC; a value without an offset is read as UTC. */
export const asUtc = (v: string) => (v.endsWith('Z') || /[+-]\d\d:\d\d$/.test(v) ? v : `${v}Z`);

/** "Còn 5 giờ" / "Quá hạn 2 ngày"; null without a due date. "soon" = less than 4 hours left. */
export function slaState(dueAt: string | null | undefined, now: number = Date.now()): SlaState | null {
  if (!dueAt) return null;
  const due = new Date(asUtc(dueAt)).getTime();
  if (Number.isNaN(due)) return null;
  const diff = due - now;
  if (diff < 0) return { overdue: true, soon: false, text: `Quá hạn ${human(-diff)}` };
  return { overdue: false, soon: diff < 4 * 3_600_000, text: `Còn ${human(diff)}` };
}
